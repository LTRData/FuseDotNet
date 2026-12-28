# Callback regression checks

For the separate Linux x64 runtime package checks, run `sh Tests/CallbackTests/runtime.sh`
with Docker and the .NET 11 SDK. The script publishes both test programs and
runs them in fresh Debian 12 and 13 containers without libfuse development
files. Separate processes exercise each first use, concurrent initialization,
missing libraries, retry, symbol errors, both SONAMEs together, an unversioned
library, a .NET resolver and Mono dllmap. With system libraries installed,
the tests check the fallback opt-out on both runtimes and compare a failed
.NET resolver for `fuse3` with a resolver requiring the same private path
for all three names. No mount or FUSE device is needed.

Install the .NET 10 SDK, a C compiler, pkg-config and libfuse 3 development headers, then run from the repository root:

```sh
sh Tests/CallbackTests/run.sh
```

The native shim calls the actual managed delegates using FUSE 3 signatures and obtains configuration offsets from the installed headers. Checks cover distinct hard-link paths, unsupported open options, rename flag handling, both overloads of all five nullable file-information callbacks, native write-back, missing paths, exceptions, the compact i386 prefix, initialization, capabilities, and untouched configuration bytes. A warmed-up truncate dispatch loop checks managed allocation.

The context checks use a reusable native `struct fuse_context` with nonzero
padding. They verify the snapshot, platform-specific `mode_t` width, thread
isolation, nested scopes, exceptions, null contexts, lifecycle calls and
writeback. All-zero IDs must fail even with a nonzero mask. A single nonzero
ID suffices, including a root request with a PID. The
[live tests](../LiveTests/README.md) check real client IDs and cleanup.

The suite compares the managed buffer sizes with native `sizeof(struct stat)` and `sizeof(struct statvfs)` before invoking callbacks. Native code also checks the returned file size and filesystem statistics, including a block count larger than 32 bits. See the [Mono instructions](../../BUILD.md#mono-library-checks) to test a 32-bit process on a 64-bit OS.

The suite invokes the installed libfuse for version and argument-error tests, including through FuseService. Expected diagnostics on standard error include a bad mount point, a missing mount point and an unknown option. None of these calls mounts a filesystem.

Timestamp checks obtain `UTIME_NOW` and `UTIME_OMIT` from the native headers and pass all combinations with explicit timestamps through the `utimens` callback. They verify `timespec` layout, recognition of both signals regardless of `tv_sec`, nanosecond ordering, current-time conversion and millisecond conversion of explicit timestamps.

The native `getattr` checks read file sizes, block counts and inode numbers above 32 bits and all three file timestamps. The [i386 Mono](../../BUILD.md#mono-library-checks) and [ARM32 runtime checks](../../BUILD.md#arm32-runtime-checks) exercise the year 2100 on the 64-bit time ABI and verify overflow errors on the 32-bit time ABI.

No mount or root privileges are required. These checks exercise the native callback boundary. Mounted filesystem qualification requires separate live tests. FreeBSD amd64 and [ARM64](../../BUILD.md#freebsd-arm64) run the same checks on .NET 10. CI also runs them on [Mono 6.8](../../BUILD.md#mono-library-checks) on amd64 and on ARM64 when the [runtime is cached](../../BUILD.md#mono-68-runtime-cache). `DOTNET` may specify the SDK executable, and `FUSE_CFLAGS` may select a different header installation.

Native helper libraries are built in temporary subdirectories of `Tests/Debug` and removed when the script exits. This avoids loading executable code from `/tmp` on systems where that filesystem is mounted with `noexec`.
