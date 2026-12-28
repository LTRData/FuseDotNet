# Live FUSE tests on Linux and FreeBSD

Each run mounts a test-only MirrorFs subclass in the foreground with a disposable backing
directory. A client worker thread creates a directory with umask `0027`.
The server saves the `MkDir` caller snapshot in the backing directory. The
client verifies its effective user and group, Linux thread ID or FreeBSD
process ID, and umask. The server checks for context leaks during the mount
lifecycle and after unmount.

On Linux the client checks that an unsupported file option fails with
`EOPNOTSUPP` and that an ordinary open and read still succeed. Linux omits
credentials on release. After unmount, the script verifies that `ReleaseDir`,
`Release` of the open-but-unlinked file and libfuse's subsequent hidden-file
`Unlink` each ran without reporting a caller.
The C client replaces an open file from outside the mount and unlinks another
through the mount. It verifies the size with `fstat` after each `ftruncate`, reads through
the unlinked handle and tests a shared mapping with `direct_io` set. On Linux the append
test interleaves writes through the mount with a write directly to the backing file.
The client also writes at EOF and appends through a separate handle. After unmount,
the script checks that releasing both handles preserved both writes. Linux mounts
exercise allocation within an existing file and beyond EOF, with an unsupported mode
between the two requests. All platforms check exact backing and mounted permissions
after `chmod` and `fchmod`.

The 64-bit client creates files dated one second beyond the time32 limit and in
2100. A fresh open and lookup must report `EOVERFLOW` on time32. On time64 the
client opens the files, verifies exact modification times and contents, then writes,
reads and truncates beyond 4 GiB. It also calls `utimensat` and `futimens` through
the mount and checks access and modification times down to nanoseconds directly
on the backing file. The client avoids these updates on time32 mounts because
[libfuse can wrap the requested seconds](../../docs/migrating-to-3.0.md#timestamps-and-arm32-file-sizes).
The [open flags suite](../OpenFlagsTests/README.md)
checks handle-based metadata separately because a mounted client can trigger
path-based queries even for an open file.

The script unmounts and removes its test data on exit. A failed unmount leaves the directory
in place. Choose a writable, executable `TMPDIR` where the account can mount and unmount.

## Linux

Run as a regular user with a working `fusermount3`, a username the helper can resolve, access to
`/dev/fuse` and permission to mount and unmount. Install the .NET 11 SDK, both runtimes,
a C compiler, libfuse 3, util-linux and coreutils.

The script uses `/run/user/$(id -u)` for the disposable test directory when it is writable
and accessible, falling back to `/var/tmp`. A nonempty `TMPDIR` overrides both.

```sh
TEST_TARGET_FRAMEWORK=net10.0 sh Tests/LiveTests/run.sh
TEST_TARGET_FRAMEWORK=net11.0 sh Tests/LiveTests/run.sh
```

The first mount checks that shared mmap fails. The second
requests DirectIoAllowMmap when advertised and verifies a shared mapping can read the file.
Use a recent Linux kernel and libfuse 3.17.2 or 3.18.x to exercise both cases. A SKIP means the positive
mapping case still needs qualification. Set `REQUIRE_DIRECT_IO_MMAP=1` to fail when the
capability is unavailable. The [platform workflow](../../.github/workflows/platform-tests.yml)
requires both cases on Ubuntu 26.04 x64 and ARM64 for .NET 10, .NET 11 and Mono.
Local runs remain opt-in and require no changes to the default MirrorFs configuration.

### Native Mono on Linux x64 and ARM64

Install `mono-devel` on Ubuntu 26.04 and use the host's Mono and libfuse.
The example uses x64. Set `rid=linux-arm64` on ARM64.

```sh
rid=linux-x64
export TEST_TARGET_FRAMEWORK=netstandard2.1 TEST_PUBLISH_DIR=Tests/Debug/mono/LiveTests
dotnet publish Tests/LiveTests/FuseDotNet.LiveTests.csproj -c Debug -f "$TEST_TARGET_FRAMEWORK" \
    -p:TargetFrameworks="$TEST_TARGET_FRAMEWORK" -r "$rid" --self-contained false \
    -p:UseAppHost=false -o "$TEST_PUBLISH_DIR"
REQUIRE_DIRECT_IO_MMAP=1 sh Tests/LiveTests/run.sh
```

### Alpine musl

Both [Alpine jobs](../../BUILD.md#alpine-musl) run the same 64-bit client and host
mount helper as the Debian jobs. The server uses Alpine's private loader and
libraries. The i386 server runs under Mono, and ARMv7 uses the packaged .NET 10
runtime and ICU data, under QEMU when necessary. Both jobs check the musl
`stat` size and require both direct I/O mapping modes.

### i386 Mono on an x64 Linux host

The [i386 jobs](../../.github/workflows/platform-tests.yml) publish the live server and
[both shim suites](../../BUILD.md#mono-library-checks) for `netstandard2.1`. The shims and
live server share the `netstandard.dll` facade from `mono-devel`. Each Debian container
exports its Mono runtime, the i386 loader and libfuse. The regular runner account starts
the 32-bit server on the host. The host provides `fusermount3` and the same x64 C client
used for native tests. Set `REQUIRE_I386_ON_X64=1` to check the OS, process architecture,
four-byte pointers and the expected `stat` size before mounting. Set `I386_TIME_BITS=32`
for the packaged 96-byte layout (the default) or `64` for the 108-byte layout.

To reproduce the Debian 13 run, use the workflow's export step to populate
`MONO_I386_PATH`. If a matching Mono, facade and libfuse are already installed,
leave `MONO_I386_PATH` unset to use `mono` from `PATH`.

```sh
export TEST_TARGET_FRAMEWORK=netstandard2.1 TEST_PUBLISH_DIR=Tests/Debug/mono/LiveTests
dotnet publish Tests/LiveTests/FuseDotNet.LiveTests.csproj -c Debug -f "$TEST_TARGET_FRAMEWORK" \
    -p:TargetFrameworks="$TEST_TARGET_FRAMEWORK" -r linux-x86 --self-contained false \
    -p:UseAppHost=false -o "$TEST_PUBLISH_DIR"
export MONO_I386_PATH="$PWD/mono-i386" REQUIRE_I386_ON_X64=1 REQUIRE_DIRECT_IO_MMAP=1
sh Tests/LiveTests/run.sh
```

Debian 11 ships libfuse 3.10.3 and Debian 12 ships 3.14.0. Set `REQUIRE_DIRECT_IO_MMAP=0`
for these packages to allow the positive mapping check to skip when the capability is absent. Both
[private time64 builds](../../BUILD.md#mono-library-checks) and Debian 13's
package require both mapping modes.

### ARM32 on a 64-bit Linux host

The [ARM32 jobs](../../.github/workflows/platform-tests.yml) publish the server for
`linux-arm` using `netstandard2.1` for Mono or a self-contained .NET 10 or 11 build.
Each Debian container supplies its own ARM32 loader,
libfuse and runtime dependencies. The regular runner account starts the server outside
Docker. ARM64 runners use native ARMv7 execution when available and QEMU otherwise.
The Debian 11 ARM32 job on x64 always uses QEMU. The host runs
`fusermount3` and the C client. Only the server uses the ARM32 libraries.

The server checks the process architecture, pointer width and `stat` size before
mounting. With glibc the time32 layout uses 104 bytes and time64 uses 112 bytes. Debian 11
runs Mono. Debian 12 and 13 run Mono, .NET 10 and .NET 11 with both time layouts.

| Debian | ARM32 libfuse | `ARM32_TIME_BITS` | `REQUIRE_DIRECT_IO_MMAP` |
| --- | --- | --- | --- |
| 11 | Packaged 3.10.3 | 32 | 0 |
| 12 | Packaged 3.14.0 | 32 | 0 |
| 12 | Private 3.17.2 | 64 | 1 |
| 13 | Packaged 3.17.2 | 64 | 1 |
| 13 | Private 3.17.2 | 32 | 1 |

For Mono, publish as in the [i386 Mono example](#i386-mono-on-an-x64-linux-host)
with `-r linux-arm`. Use the workflow's armhf Mono export and the settings above
for the selected libfuse. The example uses Debian 11. Set `QEMU_ARM` to the path
of a user-mode ARM emulator if the host needs one.

```sh
export TEST_TARGET_FRAMEWORK=netstandard2.1 TEST_PUBLISH_DIR=Tests/Debug/mono/LiveTests
export MONO_ARMHF_PATH="$PWD/mono-armhf" ARM32_TIME_BITS=32 REQUIRE_DIRECT_IO_MMAP=0
sh Tests/LiveTests/run.sh
```

For Debian 12 and 13, each job exports the ARM32 loader, libfuse and .NET runtime
dependencies to `$MONO_ARMHF_PATH/lib`. Both .NET versions use that directory
and the same `QEMU_ARM` setting as Mono. Use the export and settings for the
selected row above. This example uses Debian 13's packaged libfuse.

```sh
export TEST_TARGET_FRAMEWORK=net10.0 TEST_PUBLISH_DIR=Tests/Debug/arm/net10.0/LiveTests
dotnet publish Tests/LiveTests/FuseDotNet.LiveTests.csproj -c Debug -f "$TEST_TARGET_FRAMEWORK" \
    -p:TargetFrameworks="$TEST_TARGET_FRAMEWORK" -r linux-arm --self-contained -o "$TEST_PUBLISH_DIR"
export MONO_ARMHF_PATH="$PWD/mono-armhf" ARM32_TIME_BITS=64 REQUIRE_DIRECT_IO_MMAP=1
export ARMHF_LIBRARY_PATH="$MONO_ARMHF_PATH/lib"
sh Tests/LiveTests/run.sh
```

The script copies the loader into the publish directory so the .NET app host can find
the application DLL beside it. After publishing both .NET versions, run
`sh Tests/run-arm32-dotnet.sh LiveTests` to test both with the selected libfuse.

## FreeBSD

The FreeBSD 15 guests use .NET 10, `fusefs-libs3`, `pkgconf` and the base
system compiler and mount tools. Load the kernel module as root if needed. Run the test as
an account with permission to use `/dev/fuse`, mount with `mount_fusefs` and unmount the
filesystem. CI runs these commands as root.

The amd64 guest builds the tests locally and also runs them with `mono6.8`.

```sh
kldload -n fusefs
TEST_TARGET_FRAMEWORK=net10.0 sh Tests/LiveTests/run.sh
sh Tests/publish-mono.sh freebsd-x64
TEST_TARGET_FRAMEWORK=netstandard2.1 TEST_PUBLISH_DIR=Tests/Debug/mono/LiveTests sh Tests/LiveTests/run.sh
```

On ARM64, use the [host-published assemblies](../../BUILD.md#freebsd-arm64).
When the [Mono 6.8 runtime is cached](../../BUILD.md#mono-68-runtime-cache),
CI runs the live test again on Mono in the same guest.

```sh
kldload -n fusefs
TEST_TARGET_FRAMEWORK=net10.0 TEST_PUBLISH_DIR=Tests/Debug/freebsd-arm64/LiveTests sh Tests/LiveTests/run.sh
```

FreeBSD uses one mount per runtime. A second process on the same runtime calls
`Fuse.Unmount`. The script checks the mount table and waits for the server to exit.
It uses `umount` for cleanup if the test fails.

The FreeBSD FUSE driver [forwards only the access mode](https://github.com/freebsd/freebsd-src/blob/releng/15.2/sys/fs/fuse/fuse_file.h#L163-L178)
and [selects the append offset in the kernel](https://github.com/freebsd/freebsd-src/blob/releng/15.2/sys/fs/fuse/fuse_io.c#L337-L338).
The live client checks that a write after seeking to zero still appends. The
[MirrorFs tests](../OpenFlagsTests/README.md) supply `O_APPEND` directly to the
callback and check external file growth on FreeBSD too.

The FreeBSD [kernel regression test](https://github.com/freebsd/freebsd-src/blob/188a89823921121b43c933fdee8060a1775d8dab/tests/sys/fs/fusefs/write.cc#L1161-L1202)
expects a shared mapping to work when a file is opened with `direct_io`. The client must
read the expected byte through the mapping without negotiating Linux's `DirectIoAllowMmap`.
