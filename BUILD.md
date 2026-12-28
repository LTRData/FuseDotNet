# Building and testing FuseDotNet

Install Git, .NET 10 and 11 SDKs, a C compiler, pkg-config and libfuse 3 development headers. On Ubuntu:

```sh
sudo apt-get install libfuse3-dev pkg-config build-essential
```

On FreeBSD, provide equivalent native tools and a compatible .NET installation. The library targets .NET Framework 4.8, .NET Standard 2.0/2.1 and .NET 8–11; see [README.md](README.md) for platform limitations and [Directory.Build.props](Directory.Build.props) for current targets. Building the library does not require mounting a filesystem.

From the root:

```sh
dotnet build FuseDotNet/FuseDotNet.csproj -c Release -p:GeneratePackageOnBuild=false -m:1
dotnet build MirrorFs/MirrorFs.csproj -c Debug
```

MirrorFs uses native file descriptors on all target frameworks. On Linux it uses [`statx`](https://man7.org/linux/man-pages/man2/statx.2.html) for path and handle attributes (Linux 4.11, glibc 2.28). FreeBSD x64 and ARM64 use `stat` and `fstat`.

On Linux i386 and ARM32, MirrorFs uses the time64 timestamp setters introduced in glibc 2.34. When those entry points are missing, it calls `utimensat_time64` directly for both paths and open descriptors. Only `ENOSYS` selects the older time32 setters, which return `EOVERFLOW` for out-of-range seconds.

Use a **time64 libfuse** for mounted files with timestamps beyond 2038. A time32 lookup reports `EOVERFLOW`, but setting such a timestamp through a time32 mount can silently store a wrapped date. See [timestamp compatibility](docs/migrating-to-3.0.md#timestamps-and-arm32-file-sizes).

The [MirrorFs tests](Tests/OpenFlagsTests/README.md) need a temporary filesystem supporting sparse files larger than 4 GiB and nanosecond timestamps through 2100. On 32-bit Linux with older glibc, the test fixture needs kernel headers and a kernel supporting `utimensat_time64` to prepare future-dated files.

## Native callback regression checks

```sh
TEST_TARGET_FRAMEWORK=net10.0 sh Tests/CallbackTests/run.sh
TEST_TARGET_FRAMEWORK=net11.0 sh Tests/CallbackTests/run.sh
TEST_TARGET_FRAMEWORK=net10.0 sh Tests/OpenFlagsTests/run.sh
TEST_TARGET_FRAMEWORK=net11.0 sh Tests/OpenFlagsTests/run.sh
```

See the [callback tests](Tests/CallbackTests/README.md) and [open flags tests](Tests/OpenFlagsTests/README.md) for native shim requirements, overrides (`DOTNET`, `FUSE_CFLAGS`) and coverage. CI executes these on Ubuntu x64 and ARM64; consult [callback workflow](.github/workflows/callback-tests.yml) and [open flags workflow](.github/workflows/open-flags-tests.yml). Use matching libfuse headers and runtime libraries. For a separate installation set both `FUSE_CFLAGS` and `LD_LIBRARY_PATH`. The scripts do not need root privileges and do not perform a live mount.

## Platform checks

The [platform workflow](.github/workflows/platform-tests.yml) adds the following coverage separately from release verification.

- Ubuntu 26.04 x64 and ARM64 run both shim suites and the [Linux live tests](Tests/LiveTests/README.md) on .NET 10, .NET 11 and Mono. All three runtimes use the host's libfuse. Live tests check open files after replacement and unlink, direct I/O and shared mappings. CI sets `REQUIRE_DIRECT_IO_MMAP=1` so both mapping modes must run.
- Linux x64 runs both shim suites against pinned libfuse releases from 3.10.5 through 3.18.2. The matrix covers the bitfield change between 3.14.0 and 3.14.1 and the file handle alignment change in 3.17.
- Debian 12 and 13 x64 run published .NET 11 and Mono programs with the FUSE runtime packages alone. Run `sh Tests/CallbackTests/runtime.sh` with Docker on Linux x64 to reproduce the [library lookup checks](Tests/CallbackTests/README.md).
- Each release also supplies the headers for [compile-time layout checks](Tests/CallbackTests/layout32.c) using Linux i386 and ARM32 cross-compilers.
- [Alpine 3.23](#alpine-musl) runs both shim suites and live mounts on i386 Mono and ARMv7 .NET 10 with musl time64.
- Debian armhf containers run both [ARM32 suites](#arm32-runtime-checks) under Mono on Debian 11, 12 and 13. Debian 12 and 13 also run .NET 10 and 11. All jobs run [ARM32 live mounts](Tests/LiveTests/README.md#arm32-on-a-64-bit-linux-host) with the host's mount helper and C client.
- Debian 11, 12 and 13 i386 containers run the [Mono library checks](#mono-library-checks) and supply the runtime for [i386 live mounts](Tests/LiveTests/README.md#i386-mono-on-an-x64-linux-host) on x64 hosts. All three use their packaged time32 libfuse. Debian 12 and 13 also run with a private time64 build of libfuse 3.17.2. The packages exercise both the compact and padded file information layouts.
- FreeBSD 15 amd64 and arm64 VMs run both shim suites and the [FreeBSD live mount test](Tests/LiveTests/README.md#freebsd) on .NET 10. Both use `dotnet`, `fusefs-libs3` and `pkgconf` from the latest package branch. The amd64 job also runs all three suites with the `mono6.8` package. The [arm64 job](#freebsd-arm64) runs them on Mono when the runtime is cached. Only the live test needs the `fusefs` kernel module and mount permissions.

For live tests, use a disposable backing directory and mount point with appropriate FUSE permissions; MirrorFs can modify backing data. Unmount before releasing resources. Test concurrency where relevant and record host OS, architecture, native libfuse version and runtime. A native shim pass is not live filesystem qualification.

## FreeBSD ARM64

The [VM action](https://github.com/vmactions/freebsd-vm#6-select-architecture) runs the `aarch64` guest under QEMU on an x64 runner. To reduce work under emulation, CI publishes the managed assemblies on the host. The guest compiles the native shims and live client with its own headers and runs all tests against its own kernel and libfuse.

On the build host, run the following from the repository root.

```sh
for suite in CallbackTests OpenFlagsTests LiveTests; do
    dotnet publish "Tests/$suite/FuseDotNet.$suite.csproj" -c Debug -f net10.0 \
        -p:TargetFrameworks=net10.0 -r freebsd-arm64 --self-contained false \
        -p:UseAppHost=false -o "Tests/Debug/freebsd-arm64/$suite"
done
```

Copy `Tests` including `Tests/Debug/freebsd-arm64` to the guest. Run the shim suites from the directory containing `Tests`.

```sh
for suite in CallbackTests OpenFlagsTests; do
    TEST_TARGET_FRAMEWORK=net10.0 TEST_PUBLISH_DIR="Tests/Debug/freebsd-arm64/$suite" sh "Tests/$suite/run.sh"
done
```

### Mono 6.8 runtime cache

The FreeBSD 15 arm64 package repository currently offers Mono 5.20, which lacks the .NET Standard 2.1 support required by the Mono suites. The platform job always runs .NET 10. On an exact Mono cache hit, it also runs both shim suites and a separate live mount on Mono in the same VM. Any test failure fails the job. A cache miss skips only Mono and appears in the job summary.

To populate or replenish the cache for pull requests, select **Actions → FreeBSD ARM64 Mono experiment → Run workflow** on `master`. GitHub [shares default branch caches with other branches](https://docs.github.com/en/actions/reference/workflows-and-actions/dependency-caching#restrictions-for-accessing-a-cache). Only the [manual workflow](.github/workflows/freebsd-arm64-mono.yml) builds Mono on a cache miss. It builds the native SGen runtime and helpers from the pinned `lang/mono6.8` port and extracts only the portable DLLs from the matching FreeBSD amd64 package. This test runtime omits the compiler and BTLS provider.

Both workflows use the [same cache key](.github/actions/freebsd-arm64-mono/action.yml), which includes the guest release, architecture, ports revision and [build script](.github/scripts/freebsd-arm64-mono.sh) hash. Each Mono run publishes fresh test assemblies with `sh Tests/publish-mono.sh freebsd-arm64`. The manual workflow also reports setup and test times.

## Alpine musl

The [platform workflow](.github/workflows/platform-tests.yml) publishes the three
test assemblies for Alpine x86 (Mono, `netstandard2.1`) and ARMv7 (.NET 10,
`linux-musl-arm` without an app host). The [Alpine test script](.github/scripts/test-alpine.sh)
runs both shim suites against the distribution's headers, libfuse and runtime.
`REQUIRE_MUSL_TIME64=1` adds explicit checks for a 144-byte i386 or 152-byte
ARM32 `stat`. The loader, runtime and libraries are then staged for
[unprivileged live mounts](Tests/LiveTests/README.md#alpine-musl) outside the container.

The 32-bit musl 1.2 layouts retain the inode offsets of the time32 structures
and append three time64 timestamps. The wrapper checks the loaded libfuse inode
offset and the presence of musl's `__fstat_time64` entry point. MirrorFs uses
the ordinary large-file functions and the time64 timestamp setters selected by
musl's headers. Its Linux attribute queries require libc with `statx` support.

## ARM32 runtime checks

The ARM64 runner checks whether an ARMv7 container can execute and enables QEMU only if needed. A second Debian 11 job always runs ARM32 Mono under QEMU on x64 so every platform workflow tests DllMap injection and the emulated live server.

The native shims use the time ABI of the selected libfuse and 64-bit file offsets. The armhf packages use time32 on Debian 11 and 12 and [time64 on Debian 13](https://www.debian.org/releases/trixie/release-notes/whats-new.en.html).

Debian 12 and 13 each have two ARM32 jobs. One uses the packaged libfuse and the other builds libfuse 3.17.2 for the alternate ABI (time64 on Debian 12 and time32 on Debian 13). Each job runs the shim suites on Mono, .NET 10 and .NET 11 in the same container and exports one set of libraries for all three live servers.

For [Mono](#mono-library-checks), use `linux-arm` and set `ARM32_TIME_BITS` to match the selected libfuse. On Debian 11 also set `REQUIRE_LEGACY_GLIBC=1`. Its glibc 2.31 lacks the symbols required by the .NET 10 and 11 ARM32 runtimes. The .NET tests use self-contained `linux-arm` executables.

To reproduce a run, publish with the SDK on the build host. For example, for .NET 10 use

```sh
for suite in CallbackTests OpenFlagsTests; do
    dotnet publish "Tests/$suite/FuseDotNet.$suite.csproj" -c Debug -f net10.0 \
        -p:TargetFrameworks=net10.0 -r linux-arm --self-contained -o "Tests/Debug/arm/net10.0/$suite"
done
```

Copy `Tests` including the published directories to the ARM32 environment. Install the native development and runtime dependencies listed in the [workflow](.github/workflows/platform-tests.yml). For the packaged libfuse, set `ARM32_TIME_BITS` to `32` on Debian 12 or `64` on Debian 13. The callback suite checks the process architecture, pointer width and native time layout before invoking callbacks.

```sh
export ARM32_TIME_BITS=32
export FUSE_CFLAGS="$(pkg-config --cflags fuse3) -U_TIME_BITS -D_TIME_BITS=$ARM32_TIME_BITS"
for suite in CallbackTests OpenFlagsTests; do
    TEST_PUBLISH_DIR="Tests/Debug/arm/net10.0/$suite" sh "Tests/$suite/run.sh"
done
```

After publishing both .NET versions, run `sh Tests/run-arm32-dotnet.sh CallbackTests OpenFlagsTests` to exercise both. For a [private libfuse build](#mono-library-checks), select its headers and time flags in `FUSE_CFLAGS` and its library directory in `LD_LIBRARY_PATH`.

`ARM32_TIME_BITS` is a test assertion. The library independently determines the glibc layout from the inode offset used by the loaded libfuse. The shim checks above need no mount privileges. For the live phase the host needs access to `/dev/fuse` and a working `fusermount3`. All libfuse 3.17.2 jobs require both direct I/O mapping modes. The Debian 11 and 12 packages allow the positive mapping check to skip.

## Mono library checks

Publish the two shim suites and the live server for `netstandard2.1` with the .NET SDK. The example uses `linux-x86` for i386. For Linux x64, ARM64 or ARM32, substitute `linux-x64`, `linux-arm64` or `linux-arm` respectively. Use `freebsd-x64` for FreeBSD amd64. MirrorFs calls libc directly and requires no Mono.Posix package.

```sh
sh Tests/publish-mono.sh linux-x86
```

On the test host, provide Mono with the `netstandard.dll` facade, a C compiler, pkg-config and libfuse 3 development files for the same process architecture. On Debian and Ubuntu 26.04 the facade comes from `mono-devel`. On FreeBSD use `mono6.8` because the default `mono` package selects 5.20, which lacks .NET Standard 2.1. If using a separate host, copy the `Tests` directory including `Tests/Debug/mono`. The scripts compile the native shims and run the published DLLs under Mono.

```sh
for suite in CallbackTests OpenFlagsTests; do
    TEST_TARGET_FRAMEWORK=netstandard2.1 TEST_PUBLISH_DIR="Tests/Debug/mono/$suite" sh "Tests/$suite/run.sh"
done
```

The i386 jobs set `REQUIRE_I386_ON_X64=1` to verify that the callback tests and [live server](Tests/LiveTests/README.md#i386-mono-on-an-x64-linux-host) run as x86 processes with four-byte pointers on an x64 OS. The native `stat` and `statvfs` layouts must match the process. All three Mono suites exercise the library's `netstandard2.1` build. Release builds still compile and package `net48`.

All three Debian 11 jobs use the [Debian archive](https://www.debian.org/distrib/archive) and set `REQUIRE_LEGACY_GLIBC=1` to exercise the direct syscall on glibc 2.31. A second Mono process [tests the fallback when the syscall returns ENOSYS](Tests/OpenFlagsTests/README.md). CI uses `strace` on i386 and native ARM32 (`TEST_TIME64_ENOSYS=1`) and Mono DllMap under ARM32 QEMU user-mode emulation (`TEST_TIME64_ENOSYS=dllmap`). Debian 12 and 13 provide time64 setters even with a time32 libfuse.

Set `I386_TIME_BITS` or `ARM32_TIME_BITS` to `32` or `64` to check the expected libfuse ABI in tests. FuseDotNet detects the loaded library's layout independently. The [platform workflow](.github/workflows/platform-tests.yml) builds private libfuse libraries with `-D_FILE_OFFSET_BITS=64` and either `-U_TIME_BITS -D_TIME_BITS=32` or `-U_TIME_BITS -D_TIME_BITS=64`. To test a private build locally, include the same time flags and paths to its source and generated headers in `FUSE_CFLAGS`. Set `LD_LIBRARY_PATH` to its library directory. Both shim scripts already define `_FILE_OFFSET_BITS=64`.

To publish and run the sample itself on i386, use

```sh
dotnet publish MirrorFs/MirrorFs.csproj -c Debug -f netstandard2.1 -r linux-x86 \
    --self-contained false -p:UseAppHost=false -o Debug/mono/MirrorFs
mono Debug/mono/MirrorFs/MirrorFs.dll /path/to/source -f -s /path/to/mountpoint
```

## Packages

Release builds of the library normally generate a NuGet package. The build at
the top of this page disables packaging. To check a package locally, run the
following from the repository root with the .NET 11 SDK and PowerShell 7.

```sh
export LocalNuGetPath="$(mktemp -d /var/tmp/fusedotnet-packages.XXXXXXXX)"
dotnet build FuseDotNet/FuseDotNet.csproj -c Release -m:1
pwsh -NoProfile -File .github/scripts/Test-NuGetPackage.ps1 "$LocalNuGetPath"/*.nupkg
```

The [library project](FuseDotNet/FuseDotNet.csproj) packages
[`docs/nuget-readme.md`](docs/nuget-readme.md) as `README.md` and includes
[`docs/migrating-to-3.0.md`](docs/migrating-to-3.0.md) and
[`docs/agent-migration-prompt-3.0.md`](docs/agent-migration-prompt-3.0.md)
at their original paths. The [packaging workflow](.github/workflows/publish-nuget.yml)
compares all three files with their sources and checks the README selection,
description, breaking-change notice and migration links before uploading the
artifacts. Pull requests run these checks without publishing credentials.
