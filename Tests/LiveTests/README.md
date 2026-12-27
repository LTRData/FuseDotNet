# Live FUSE tests on Linux and FreeBSD

Each run mounts a test-only MirrorFs subclass in the foreground with a disposable backing
directory. The C client replaces an open file from outside the mount and unlinks another
through the mount. It verifies that each `ftruncate` affects the original open file, checks
the data read through the unlinked handle and tests a shared mapping with `direct_io` set.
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
requires both cases on Ubuntu 26.04 x64 and ARM64. Local runs remain opt-in and require no
changes to the default MirrorFs configuration.

### i386 Mono on an x64 Linux host

The [i386 jobs](../../.github/workflows/platform-tests.yml) publish the live server and
[both shim suites](../../BUILD.md#mono-library-checks) for `netstandard2.1`. The shims and
live server share the `netstandard.dll` facade from `mono-devel`. Each Debian container
exports its Mono runtime, the i386 loader and libfuse. The regular runner account starts
the 32-bit server on the host. The host provides `fusermount3` and the same x64 C client
used for native tests. Set `REQUIRE_I386_ON_X64=1` to check the OS, process architecture,
four-byte pointers and 96-byte `stat` before mounting.

To reproduce the Debian 13 run, use the workflow's export step to populate
`MONO_I386_PATH`. If a matching Mono, facade and libfuse are already installed,
leave `MONO_I386_PATH` unset to use `mono` from `PATH`.

```sh
export TEST_TARGET_FRAMEWORK=netstandard2.1 TEST_PUBLISH_DIR=Tests/Debug/mono/LiveTests
dotnet publish Tests/LiveTests/FuseDotNet.LiveTests.csproj -c Debug -f "$TEST_TARGET_FRAMEWORK" \
    -p:TargetFrameworks="$TEST_TARGET_FRAMEWORK" -o "$TEST_PUBLISH_DIR"
export MONO_I386_PATH="$PWD/mono-i386" REQUIRE_I386_ON_X64=1 REQUIRE_DIRECT_IO_MMAP=1
sh Tests/LiveTests/run.sh
```

Debian 12 uses libfuse 3.14.0. Set `REQUIRE_DIRECT_IO_MMAP=0` there to allow the
positive mapping check to skip when the capability is absent. Both jobs require
handle-based truncation, reading after unlink and mapping rejection.

The client uses `O_RDWR`. The Mono test subclass rejects `O_APPEND` because Mono cannot
wrap MirrorFs's native append descriptor in a `FileStream`. When libfuse requests
attributes after truncation, the subclass reads the size from the open stream and
supplies the known mode of the writable regular files in this fixture. A pathname
lookup could return the replacement file. These checks cover neither native append
nor general handle-based metadata on Mono.

### ARM32 on a 64-bit Linux host

The [ARM32 jobs](../../.github/workflows/platform-tests.yml) publish the server for
`linux-arm` on .NET 10 and 11. Each Debian container supplies its own ARM32 loader,
libfuse and runtime dependencies. The regular runner account starts the server outside
Docker, using native ARMv7 execution when available and QEMU otherwise. The host runs
`fusermount3` and the C client. Only the server uses the ARM32 libraries.

Debian 12 uses 32-bit time and a 104-byte `stat`. Its libfuse 3.14.0 supports the
handle tests and mapping rejection. The mapping-allowed check skips when the capability
is absent. Debian 13 uses 64-bit time and a 112-byte `stat`. Both mapping modes must
pass there. The server verifies the process architecture, pointer width and selected
`stat` size before mounting.

To reproduce the Debian 13 run, use the workflow's library export step to populate
`ARMHF_LIBRARY_PATH` with the loader and shared libraries, including `libfuse3.so`.
Set `QEMU_ARM` to the path of a user-mode ARM emulator if the host needs one.

```sh
export TEST_TARGET_FRAMEWORK=net10.0 TEST_PUBLISH_DIR=Tests/Debug/arm/net10.0/LiveTests
dotnet publish Tests/LiveTests/FuseDotNet.LiveTests.csproj -c Debug -f "$TEST_TARGET_FRAMEWORK" \
    -p:TargetFrameworks="$TEST_TARGET_FRAMEWORK" -r linux-arm --self-contained -o "$TEST_PUBLISH_DIR"
export ARMHF_LIBRARY_PATH="$PWD/armhf" ARM32_TIME_BITS=64 REQUIRE_DIRECT_IO_MMAP=1
sh Tests/LiveTests/run.sh
```

For Debian 12 use its libraries with `ARM32_TIME_BITS=32` and `REQUIRE_DIRECT_IO_MMAP=0`.
The script copies the loader into the publish directory so the .NET app host can find
the application DLL beside it.

## FreeBSD

The FreeBSD 15 amd64 CI guest uses the .NET 10 SDK, `fusefs-libs3`, `pkgconf` and the base
system compiler and mount tools. Load the kernel module as root if needed. Run the test as
an account with permission to use `/dev/fuse`, mount with `mount_fusefs` and unmount with
`umount`. The CI guest runs these commands as root.

```sh
kldload -n fusefs
TEST_TARGET_FRAMEWORK=net10.0 sh Tests/LiveTests/run.sh
```

FreeBSD uses one mount. Its [kernel regression test](https://github.com/freebsd/freebsd-src/blob/188a89823921121b43c933fdee8060a1775d8dab/tests/sys/fs/fusefs/write.cc#L1161-L1202)
expects a shared mapping to work when a file is opened with `direct_io`. The client must
read the expected byte through the mapping without negotiating Linux's `DirectIoAllowMmap`.
