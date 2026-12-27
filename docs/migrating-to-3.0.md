# Migrating from FuseDotNet 2.x to 3.0

Rebuild every filesystem implementation and consumer. Version 3.0 changes the callback
interface, the file information layout and the return type of `Fuse.CallMain`.

## Rename and initialization

Remove `IFuseRenameWithFlags` and `IFuseInitWithConfig` from your class declaration.
Keep their longer method signatures on `IFuseOperations` and remove the old overloads.
The proxy calls each operation exactly once.

```csharp
public PosixResult Rename(ReadOnlyNativeMemory<byte> from,
    ReadOnlyNativeMemory<byte> to, FuseRenameFlags flags)
{
    if (flags != FuseRenameFlags.None)
    {
        return PosixResult.EINVAL;
    }

    return RenameByPath(from, to);
}

public void Init(ref FuseConnInfo info, ref FuseConfig config)
{
    info.want |= info.capable & FuseCapabilities.DirectIoAllowMmap;
}
```

Here `RenameByPath` stands for the filesystem's ordinary rename implementation. Only
accept `NoReplace` if an existing destination is protected atomically. Only accept
`Exchange` if both entries can be swapped atomically. The wrapper rejects invalid
combinations and unknown flags before calling your implementation.

The example opts into shared mappings of direct I/O files on capable systems. Request
only features your implementation supports. The seven new names in `FuseCapabilities`
describe native bits and do not install additional operations. Leave the initialized
configuration unchanged unless your filesystem needs different settings.

## Optional native file information

Implement two overloads for each operation below. For the second overload, append
`ref FuseFileInfo fileInfo` to the listed parameters.

| Method | Parameters without file information |
| --- | --- |
| GetAttr | `ReadOnlyNativeMemory<byte> path, out FuseFileStat stat` |
| ChMod | `NativeMemory<byte> path, PosixFileMode mode` |
| ChOwn | `NativeMemory<byte> path, int uid, int gid` |
| Truncate | `ReadOnlyNativeMemory<byte> path, long size` |
| UTime | `ReadOnlyNativeMemory<byte> path, TimeSpec atime, TimeSpec mtime` |

The first overload runs when libfuse passes a NULL pointer, even if the file happens
to be open. The second runs for any non-NULL pointer, including one with no Context.
An absent native path appears as an empty memory view. Use the existing handle when
the path could be missing, renamed, unlinked or reused.

An implementation with immutable names can forward to common path logic if it can
guarantee the path still identifies the same object. For example, a filesystem using
path-based attributes can implement the longer overload as follows.

```csharp
public PosixResult GetAttr(ReadOnlyNativeMemory<byte> path, out FuseFileStat stat,
    ref FuseFileInfo fileInfo)
{
    if (path.Length == 0)
    {
        stat = default;
        return PosixResult.ENOTSUP;
    }

    return GetAttr(path, out stat);
}
```

For writable files see [MirrorFs](../MirrorFs/MirrorFsOperations.cs). Its handle-based
`Truncate` resizes the original file through its descriptor, even after unlink.
`Read` and `Write` use explicit offsets for ordinary I/O. An invalid handle
returns `EBADF`. The proxy never retries an error through the other overload.

## Timestamps and ARM32 file sizes

`TimeSpec.tv_sec` is now a `long`. Keep it as a 64-bit value when handling
timestamps after January 2038. The new `TimeSpec(long seconds, nint nanoseconds)`
constructor also preserves sub-millisecond precision. The single-argument
constructor still takes Unix milliseconds.

Use `FuseFileStat` for file attributes. On Linux i386 and ARM32 the wrapper
detects the time layout of the loaded libfuse once and marshals both `stat`
and `utimens` accordingly. On i386 the time32 layout is 96 bytes and the
time64 layout is 108 bytes. On ARM32 these sizes are 104 and 112 bytes.
File sizes and block counts retain all 64 bits with either layout.
On the older 32-bit time ABI, returning an out-of-range file timestamp from
`GetAttr` reports `EOVERFLOW`.

Use a time64 libfuse when clients need to set dates beyond January 2038.
On time32 builds, [libfuse can narrow the kernel's seconds to 32 bits](https://github.com/libfuse/libfuse/blob/fuse-3.10.3/lib/fuse_lowlevel.c#L77-L87)
before calling `UTime`. For example, a request for January 1, 2100 can arrive
as November 25, 1963 and succeed. The callback cannot distinguish that value
from an intentional request for the earlier date. This limitation also applies
when the backing filesystem supports 64-bit time.

For code working directly with native buffers, `TimeSpec` is now 16 bytes.
The older i386 and ARM32 layouts use eight-byte timestamps. The timestamp
fields of `LinuxX86FileStat` and `LinuxArm32FileStat` became properties so
they can convert between these representations. Replace any references to
those fields passed by ref with an explicit read and assignment.

## File options

`FuseFileInfoOptions` now uses uint. The `options` field became a property. Ordinary
assignments such as `fileInfo.options |= FuseFileInfoOptions.direct_io;` still work.
Replace field references passed by ref with an explicit read, update and assignment.
Remove hand-written offset and padding workarounds. The wrapper exposes only the
supported native prefix, and the managed type size is unsuitable for allocating native
arrays. Never retain callback references or make a second owner of the Context handle.

The property reads the loaded libfuse package version once. It accounts for the displaced
bits in 3.14.1–3.16, including `parallel_direct_writes`, and preserves unrecognized native
bits. Setting an unavailable option throws `NotSupportedException`. Set options before
allocating an open handle so a failure cannot leak the resource. Use matching headers
and libraries for native tests. Distributions that change the ABI without changing
the reported package version need independent verification.

## Main procedure and errors

`Fuse.CallMain` returns `FuseMainResult`. Compare with `FuseMainResult.Success`.
Catch `FuseMountException` for failures from Mount and use its Result, including in
a FuseService.Error handler. The numerical result can be used as a process exit code.

```csharp
try
{
    operations.Mount(args);
    return 0;
}
catch (FuseMountException ex)
{
    Console.Error.WriteLine(ex.Message);
    return (int)ex.Result;
}
```

The [public header](https://github.com/libfuse/libfuse/blob/fuse-3.18.2/include/fuse.h)
describes codes 1–7. The [3.18.2 implementation](https://github.com/libfuse/libfuse/blob/fuse-3.18.2/lib/helper.c)
uses 7 for a loop configuration failure and 8 for an error while running the loop.
Unknown results retain their integer value. Consult standard error for native diagnostics.
Continue using PosixResult for filesystem operations and TryUnmount, and PosixException
for failures of Unmount.
