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

- Ubuntu 26.04 x64 and ARM64 run both shim suites and the [Linux live tests](Tests/LiveTests/README.md) on .NET 10 and 11. Live tests check open files after replacement and unlink, direct I/O and shared mappings. CI sets `REQUIRE_DIRECT_IO_MMAP=1` so both mapping modes must run.
- Linux x64 runs both shim suites against pinned libfuse releases from 3.10.5 through 3.18.2. The matrix covers the bitfield change between 3.14.0 and 3.14.1 and the file handle alignment change in 3.17.
- Each release also supplies the headers for [compile-time layout checks](Tests/CallbackTests/layout32.c) using Linux i386 and ARM32 cross-compilers. Managed execution on 32-bit platforms requires separate testing.
- A FreeBSD 15 amd64 VM runs both shim suites and the [FreeBSD live mount test](Tests/LiveTests/README.md#freebsd) on .NET 10. Install `dotnet`, `fusefs-libs3` and `pkgconf` from the latest package branch. Only the live test needs the `fusefs` kernel module and mount permissions.

For live tests, use a disposable backing directory and mount point with appropriate FUSE permissions; MirrorFs can modify backing data. Unmount before releasing resources. Test concurrency where relevant and record host OS, architecture, native libfuse version and runtime. A native shim pass is not live filesystem qualification.

## Packages

Release library builds normally generate the LTRData.FuseDotNet NuGet package; shared properties define output paths (including `LocalNuGetPath` when configured). The build above disables package generation for verification. See [publish-nuget.yml](.github/workflows/publish-nuget.yml) for authorized release automation. Local development does not require publishing credentials.
