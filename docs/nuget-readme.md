# FuseDotNet

Implement a FUSE 3 filesystem in C# on Linux or FreeBSD. FuseDotNet passes paths
and data buffers to your callbacks as views over native memory, avoiding a copy
for each request.

## Upgrading from 2.x

**3.0 breaks source and binary compatibility. Rebuild every filesystem implementation
and application that uses FuseDotNet.** Update plug-ins and their hosts together.

Read the [2.x to 3.0 migration guide](https://github.com/LTRData/FuseDotNet/blob/master/docs/migrating-to-3.0.md)
before deploying. If a coding agent is updating your filesystem, give it the
[migration prompt](https://github.com/LTRData/FuseDotNet/blob/master/docs/agent-migration-prompt-3.0.md).
Both files are available offline in this package at `docs/migrating-to-3.0.md`
and `docs/agent-migration-prompt-3.0.md`.

- **Implementing a filesystem?** Move flagged `Rename` and configurable `Init` into
  `IFuseOperations`. Implement both overloads of `GetAttr`, `ChMod`, `ChOwn`,
  `Truncate` and `UTime`. The native pointer selects the overload, even when
  `fileInfo.Context` is null. Use the open handle if a name can change or disappear.
- **Hosting a filesystem?** Check `Fuse.CallMain` against `FuseMainResult.Success`.
  Catch `FuseMountException` when `Mount` reports a libfuse failure. Unmount
  errors still use `PosixException`.
- **Working with native layouts?** Review `FuseFileInfo.options`, the underlying
  type of `FuseFileInfoOptions` and the 64-bit seconds in `TimeSpec`. On 32-bit
  Linux, use a time64 build of libfuse to set dates beyond January 2038.
  The wrapper detects glibc time32, glibc time64 and musl 1.2 time64 layouts.

## Mounting a filesystem

Install **libfuse 3** for the architecture of your process. The host needs kernel
FUSE support, a mount point and permission to mount. The package supports Linux
x86, x64, ARM32 and ARM64, and FreeBSD x64 and ARM64.

On Linux, FuseDotNet tries `fuse3`, then `libfuse3.so.4` and `libfuse3.so.3`
when a library cannot be loaded. This supports Debian 12 and 13 with just
the `fuse3` runtime package. FreeBSD uses `fuse3`.

**Private libraries.** A `DllNotFoundException` from a .NET resolver for
`fuse3` also triggers Linux fallback. To require a private installation,
map all three names to the same library and propagate loading errors.
Alternatively, keep a resolver or Mono dllmap for `fuse3` and set
`AppContext.SetSwitch("FuseDotNet.DisableLibFuseFallback", true)` at startup.
This disables the two additional names. The runtime still searches for
`fuse3` if a .NET resolver returns zero.

Configure lookup before calling libfuse or accessing `FuseFileInfo.options`.
If native layout initialization fails, `options` can keep throwing
`TypeInitializationException` even after a successful `Fuse.CallMain` retry.
Correct the configuration and restart the application.

Implement [`IFuseOperations`](https://github.com/LTRData/FuseDotNet/blob/master/FuseDotNet/IFuseOperations.cs).
For a foreground, single-threaded mount, pass your implementation and an existing
mount directory to a method like this one.

```csharp
using FuseDotNet;

static void Run(IFuseOperations operations, string mountPoint)
{
    operations.Mount(new[] { "myfs", "-f", "-s", mountPoint });
}
```

`Mount` blocks until the filesystem is unmounted or the session fails. Keep the
operations instance and backing resources alive until it returns. Without `-s`,
callbacks can run concurrently. Use callback paths, buffers and references only
during the call. Return a `PosixResult` error for unsupported operations.

See [TempFs](https://github.com/LTRData/FuseDotNet/tree/master/TempFs) for a
small example and [MirrorFs](https://github.com/LTRData/FuseDotNet/tree/master/MirrorFs)
for operations on open files. MirrorFs can modify the backing directory. Use
disposable data when trying it.

## Request caller information in 3.0.1

Use `Fuse.TryGetContext(out var caller)` on the callback thread before
`await` or `Task.Run`. On success, the immutable `FuseContext` copy is safe to
pass to other threads. It is independent of `FuseFileInfo.Context`. Outside a
request, during initialization, destruction or delayed writeback, without a
native context, or when all three IDs are zero, the method returns `false`
and the default value. Root with a nonzero `Pid` still succeeds.

Linux omits credentials during `Release` and `ReleaseDir`. Libfuse can also
issue `Unlink` without a caller during hidden-file cleanup. Release resources
even when caller lookup fails.

`Uid` and `Gid` omit supplementary groups. `Pid` is the Linux thread ID or
FreeBSD process ID. IDs may be zero across namespaces. A successful lookup
alone cannot establish authorization. `Umask` is zero when absent. On creation,
the kernel normally applies the mask unless `FuseCapabilities.DontMask` was
negotiated.
