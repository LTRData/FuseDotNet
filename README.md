# FuseDotNet

.NET wrapper for FUSE 3 for implementing file systems in user space on Linux and FreeBSD.

FuseDotNet focuses on reducing garbage collection and heap allocation pressure. Its callbacks expose native-memory views of path names and I/O buffers instead of automatically allocating strings and byte arrays for every request.

## Package and repository contents

Install the [LTRData.FuseDotNet](https://www.nuget.org/packages/LTRData.FuseDotNet) NuGet package:

```sh
dotnet add package LTRData.FuseDotNet
```

The C# namespace is `FuseDotNet`.

**Upgrading from 2.x?** Version 3.0 breaks source and binary compatibility.
Rebuild applications and filesystem implementations together. The
[migration guide](docs/migrating-to-3.0.md) lists the required callback
changes and checks to run before deploying. It ships in the NuGet package
alongside the [consumer README](docs/nuget-readme.md).
If a coding agent is updating your filesystem, give it the
[3.0 migration prompt](docs/agent-migration-prompt-3.0.md).

| Project | Purpose |
| --- | --- |
| [FuseDotNet](https://github.com/LTRData/FuseDotNet/tree/master/FuseDotNet) | Library, callback interface, mount/unmount helpers and service lifecycle. |
| [MirrorFs](https://github.com/LTRData/FuseDotNet/tree/master/MirrorFs) | Sample that exposes an existing directory through FUSE. It can modify the underlying files; several operations are unimplemented. |
| [TempFs](https://github.com/LTRData/FuseDotNet/tree/master/TempFs) | Minimal callback demonstration exposing `test.txt` with fixed content. Writes are acknowledged but not stored. |

For DiscUtils file systems, use the separate [LTRData.DiscUtils.MountFuse](https://github.com/LTRData/DiscUtils/tree/LTRData.DiscUtils-initial/Integrations/DiscUtils.MountFuse) adapter.

## Frameworks and native requirements

The library targets `net11.0`, `net10.0`, `net9.0`, `net8.0`, `netstandard2.1`, `netstandard2.0` and `net48`. The .NET Standard and .NET Framework builds provide compatibility options for older runtimes, including Mono.

The current native platform mappings are:

| Operating system | Architectures | Notes |
| --- | --- | --- |
| Linux | x86, x64, ARM32, ARM64 | Requires a compatible runtime and native FUSE 3 installation. |
| FreeBSD | x64, ARM64 | CI exercises .NET 10 on both architectures. It also tests `netstandard2.1` on Mono 6.8 on x64 and on ARM64 when the [runtime is cached](BUILD.md#freebsd-arm64). |

Install FUSE 3 for the process architecture. On Debian 12 and 13, installing
`fuse3` is sufficient to run an application. The host also needs kernel FUSE
support and appropriate device and mount-point permissions.

FuseDotNet first asks the runtime for `fuse3`. On Linux, if loading fails, it
tries `libfuse3.so.4` and then `libfuse3.so.3`. FreeBSD keeps the original
`fuse3` lookup. The first successful binding serves all mounts and ABI checks
in that copy of FuseDotNet. A missing symbol in a loaded library is an error.

Mount privileges depend on the host configuration. On Linux, [libfuse's `fusermount3` helper](https://github.com/libfuse/libfuse#security-implications) can allow ordinary users to mount their own file systems.

### Requiring a private libfuse

Configure native lookup before the first libfuse call or access to
`FuseFileInfo.options`. A `DllNotFoundException` from an application's resolver
for `fuse3` also triggers Linux fallback. A missing private library can
therefore select an installed system library.

To keep a resolver or Mono dllmap that handles only `fuse3`, disable
FuseDotNet's additional Linux lookups at startup.

```csharp
AppContext.SetSwitch("FuseDotNet.DisableLibFuseFallback", true);
```

The runtime still resolves `fuse3` normally. Returning zero from a .NET
resolver lets the runtime continue searching. If the private library is
required, propagate a load failure. The switch leaves an existing binding
unchanged.

Alternatively, a .NET application can require the same library for all three
names. Load it once, let startup fail if it is missing, and keep the handle
alive for the lifetime of the binding.

```csharp
using FuseDotNet;
using System.Runtime.InteropServices;

var handle = NativeLibrary.Load("/opt/myfs/lib/libfuse3.so.4");
NativeLibrary.SetDllImportResolver(typeof(Fuse).Assembly, (name, _, _) =>
    name is "fuse3" or "libfuse3.so.4" or "libfuse3.so.3" ? handle : 0);
```

If the assembly already has a resolver, add these names to it.

**Recovery after a failed lookup.** A failed `Fuse.CallMain` library lookup
can be retried after correcting the configuration. If libfuse lookup fails
while initializing the native layout for `FuseFileInfo.options`, the runtime
caches that initialization failure. Further access can keep throwing
`TypeInitializationException` even after `CallMain` succeeds. Correct the
configuration and restart the application.

## Implementing a file system

Implement [IFuseOperations](https://github.com/LTRData/FuseDotNet/blob/master/FuseDotNet/IFuseOperations.cs), then call the `Mount` extension method. Path arguments contain UTF-8 bytes; `FuseHelper.GetString` can decode them when needed. Native-memory arguments refer to callback-owned buffers and must not be retained after the callback returns.

Given an existing `IFuseOperations operations` instance:

```csharp
using FuseDotNet;

operations.Mount(new[] { "MyFileSystem", "-f", "-s", "/path/to/mountpoint" });
```

Arguments follow the native FUSE command line, including a program name as the first argument. `-f` keeps FUSE in the foreground and the call blocks until unmounted; `-d` also enables native debug output. Without foreground mode, native FUSE may daemonize by forking the process. Use foreground mode when hosting FUSE in a managed application. `-s` selects single-threaded request handling; omit it only when the implementation handles concurrent callbacks.

Keep the operations object and its backing resources alive until the mount call returns after unmounting. Callbacks return `PosixResult` values; the wrapper translates these to native FUSE results. The wrapper does not expose every FUSE 3 operation: extended attributes, file locking and several other callbacks are currently left unset in [Fuse.Mount](https://github.com/LTRData/FuseDotNet/blob/master/FuseDotNet/Fuse.cs).

## Callback changes in 3.0

**Rebuild consumers against the [3.0 callback interface](FuseDotNet/IFuseOperations.cs).**
See the [migration guide](docs/migrating-to-3.0.md) for updated signatures and examples.

- `Rename` always receives flags, including `None`. Reject unsupported semantics before modifying either entry. `NoReplace` must preserve an existing destination and `Exchange` must swap entries atomically. The wrapper rejects unknown and conflicting flags with `EINVAL`.
- `Init` receives both connection information and the initialized configuration. Modify only required fields. The supported prefix ends at `auto_cache`. Enabling `hard_remove` requires support for open-but-unlinked files.
- Implement two overloads of `GetAttr`, `ChMod`, `ChOwn`, `Truncate` and `UTime`. The overload with `ref FuseFileInfo` runs when libfuse supplies file information. Use the handle when the original path may have changed.
- `Fuse.CallMain` returns `FuseMainResult`. A failed `Mount` throws `FuseMountException` with that result. Libfuse writes detailed diagnostics to standard error.

### Identifying the caller

Starting with 3.0.1, call `Fuse.TryGetContext` inside a request callback.
For example, a filesystem that needs caller information to create an entry
can check for it in `Create` or `MkDir`.

```csharp
if (!Fuse.TryGetContext(out var caller))
{
    return PosixResult.EACCES;
}

var owner = caller.Uid;
var group = caller.Gid;
```

Call on the callback thread before `await` or `Task.Run`. You can pass the
immutable `FuseContext` copy to other threads. The method returns `false` and
the default value outside a request, during initialization, destruction or
delayed writeback, when libfuse has no context, or when `Uid`, `Gid` and `Pid`
are all zero. A root request with a nonzero `Pid` still succeeds.

Linux omits credentials for `Release` and `ReleaseDir`. Libfuse can also call
`Unlink` without a caller when cleaning up an open-but-unlinked file. Always
release resources even when lookup fails. If cleanup needs information from
the original open, keep it in your per-handle `FuseFileInfo.Context`.

- `Uid` and `Gid` identify the caller. Supplementary groups are omitted.
  Namespace boundaries can leave IDs unavailable and reported as zero.
  A successful lookup alone cannot establish authorization.
- `Pid` identifies the requesting thread on Linux and the process on FreeBSD.
  IDs can be reused. Applications decide whether to look up a program name.
- `Umask` is the creation mask when supplied, otherwise zero. The kernel
  normally applies it before calling the filesystem. Check whether
  `FuseCapabilities.DontMask` was negotiated before applying a mask yourself.

## Service lifecycle and unmounting

[FuseService](https://github.com/LTRData/FuseDotNet/blob/master/FuseDotNet/FuseService.cs) hosts an operations instance on a long-running task. Pass foreground arguments with the mount point last.

- `Start()` launches the task; it does not wait for the mount to become ready.
- `WaitForExit()` and `WaitForExitAsync()` wait for completion. Their timeout overloads return whether the task finished; a timeout does not request unmounting.
- Subscribe to `Error` for failures from the service procedure and `Stopped` for a normal return from the mount call. The service disposes its operations object.
- `Dispose()` requests unmounting when it detects an active FUSE mount and waits for the task to stop. It can block if unmounting fails.

`Fuse.Unmount(path)` throws `PosixException` on a native unmount error. `Fuse.TryUnmount(path, out result)` returns a Boolean and the native error result. These call the OS unmount API directly, so their permissions can differ from those of a mount helper.

To unmount from another terminal on Linux using the FUSE helper:

```sh
fusermount3 -u /path/to/mountpoint
```

On FreeBSD, or where the caller has the required OS privileges:

```sh
umount /path/to/mountpoint
```

## Building and running samples

Use the .NET 11 SDK for the current source tree. For a single-target library build:

```sh
dotnet build FuseDotNet/FuseDotNet.csproj -c Debug -f net10.0
```

The library's Release configuration also generates a NuGet package. A full build targets all configured frameworks.

The samples currently target `net10.0` and `net11.0`, as well as `netstandard2.1`; choose a runnable .NET target with a matching installed runtime. From the repository root, with an existing empty mount directory:

```sh
dotnet run --project TempFs/TempFs.csproj -f net11.0 -- -f -s /path/to/mountpoint
```

For the mirror sample, supply the source directory before the FUSE options and use a separate mount directory:

```sh
dotnet run --project MirrorFs/MirrorFs.csproj -f net11.0 -- /path/to/source -f -s /path/to/mountpoint
```

These are illustrative implementations with incomplete file-system semantics; review their callbacks before adapting them.

## Continuous integration and NuGet publishing

The native FUSE callback tests and MirrorFs open-flag tests run on Linux x64
and ARM64 using both .NET 10 and .NET 11. The tests compile native FUSE 3 test
libraries and require the `libfuse3-dev` package. Run either test suite
locally with `TEST_TARGET_FRAMEWORK=net10.0` (default) or
`TEST_TARGET_FRAMEWORK=net11.0`, for example:

```sh
TEST_TARGET_FRAMEWORK=net11.0 sh Tests/CallbackTests/run.sh
TEST_TARGET_FRAMEWORK=net11.0 sh Tests/OpenFlagsTests/run.sh
```

The [platform workflow](.github/workflows/platform-tests.yml) also runs live mounts
on Linux and FreeBSD, tests multiple libfuse releases, checks i386 and ARM32 native
layouts and runs both shim suites and [live mounts](Tests/LiveTests/README.md#freebsd)
on FreeBSD x64 and ARM64. Linux i386 runs the [library checks](BUILD.md#mono-library-checks)
and [live mounts](Tests/LiveTests/README.md#i386-mono-on-an-x64-linux-host) under Mono on an x64 host.
[Alpine tests](BUILD.md#alpine-musl) cover musl time64 on i386 and ARM32.
[Debian ARM32 tests](BUILD.md#arm32-runtime-checks) cover both glibc timestamp layouts and
[live mounts](Tests/LiveTests/README.md#arm32-on-a-64-bit-linux-host) using Mono on
Debian 11 and .NET on Debian 12 and 13. See [platform checks](BUILD.md#platform-checks)
for the test environments and coverage.

NuGet publishing is a separate, tag-triggered operation. After merging
changes to `master`, create an annotated publication tag:

```sh
git switch master
git pull --ff-only
git tag -a publish/2026.11.12.1 -m "NuGet publication 2026.11.12.1"
git push origin publish/2026.11.12.1
```

The [publishing workflow](.github/workflows/publish-nuget.yml) accepts only
`publish/*` tags whose commit is reachable from `master`. It checks all
library targets, builds samples and exercises .NET 10/11 native regression
checks on Linux x64 and ARM64 before packaging `LTRData.FuseDotNet`.

**A publication tag does not determine the NuGet package version.** The
`Version` and `PackageVersion` in `Directory.Build.props` remain the
authority. Release builds generate `.nupkg` and `.snupkg` files, and the
publishing workflow uploads those files without changing their versions.
Previously published versions are skipped; increase `Version` when a new
package version is required.

The first publication requires these one-time settings:

- Configure the NuGet.org Trusted Publishing policy for `LTRData/FuseDotNet`
  with GitHub workflow filename `publish-nuget.yml`, and environment
  `nuget-publish` if the policy specifies an environment.
- Set the GitHub Actions repository variable `NUGET_USER` to the NuGet.org
  account username associated with the policy, not the GitHub organization name.
- Create the `nuget-publish` GitHub Actions environment, optionally requiring
  approval and restricting deployments to `publish/*` tags.

Pull requests also run the release verification and packaging stages, but
**never** execute the publishing job; this checks generated artifacts before
publication. The build-and-test jobs have no NuGet publishing credentials.
Only the final environment-protected job obtains a temporary credential via
Trusted Publishing after the package artifact is built and verified. No
long-lived NuGet API key is stored in GitHub.

## License

FuseDotNet is distributed under the [MIT License](https://github.com/LTRData/FuseDotNet/blob/master/LICENSE.txt).

## Developer documentation

- [Build and test instructions](BUILD.md)
- [Migrating to 3.0](docs/migrating-to-3.0.md)
- [Linux and FreeBSD live tests](Tests/LiveTests/README.md)
- [Architecture](ARCHITECTURE.md)
- [Contributing](CONTRIBUTING.md)
- [AI coding agent instructions](AGENTS.md)
