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

The [opt-in Linux live tests](Tests/LiveTests/README.md) exercise open files after replacement and unlink, direct I/O and shared mappings on a real mount. Run these separately from the native shims.

For live tests, use a disposable backing directory and mount point with appropriate FUSE permissions; MirrorFs can modify backing data. Unmount before releasing resources. Test concurrency where relevant and record host OS, architecture, native libfuse version and runtime. A native shim pass is not live filesystem qualification.

## Packages

Release library builds normally generate the LTRData.FuseDotNet NuGet package; shared properties define output paths (including `LocalNuGetPath` when configured). The build above disables package generation for verification. See [publish-nuget.yml](.github/workflows/publish-nuget.yml) for authorized release automation. Local development does not require publishing credentials.
