# Migrating from FuseDotNet 2.x to 3.0

**3.0 breaks source and binary compatibility.** Update the `LTRData.FuseDotNet`
reference and rebuild every application, filesystem implementation and plug-in
that uses the library. Deploy the rebuilt components together. Replacing only
`FuseDotNet.dll` can leave a host loading incompatible 2.x implementations.

If you only host a filesystem, start with [mount errors](#main-procedure-and-errors).
If you implement [`IFuseOperations`](https://github.com/LTRData/FuseDotNet/blob/master/FuseDotNet/IFuseOperations.cs),
use the tables below to update your class, then check the behavior of open files.

To have a coding agent migrate your filesystem, open your project and give the
agent the [3.0 migration prompt](https://github.com/LTRData/FuseDotNet/blob/master/docs/agent-migration-prompt-3.0.md).
It covers implementation, regression tests and live mount verification.

**Using 3.0.1 or later?** No additional interface changes are required.
Linux can load `libfuse3.so.4` or `libfuse3.so.3` if `fuse3` is unavailable.
If a private library is required, handle all three names in the resolver or
set `AppContext.SetSwitch("FuseDotNet.DisableLibFuseFallback", true)` before
first use. Otherwise a `DllNotFoundException` from a resolver for `fuse3`
can select a system library. See [private library lookup](https://github.com/LTRData/FuseDotNet#requiring-a-private-libfuse).

If you read `fuse_get_context` directly, use `Fuse.TryGetContext(out var caller)`
on the request thread before scheduling work. All-zero IDs mean the caller is unavailable, including
during Linux release and hidden-file cleanup. Check the return value before
using the snapshot. See [caller information](https://github.com/LTRData/FuseDotNet#identifying-the-caller).

## API changes at a glance

| Area | 2.x | 3.0 |
| --- | --- | --- |
| Rename | `Rename(from, to)`, optional `IFuseRenameWithFlags` | `Rename(from, to, flags)` on `IFuseOperations` |
| Initialization | `Init(ref info)`, optional `IFuseInitWithConfig` | `Init(ref info, ref config)` on `IFuseOperations` |
| File metadata and size | One signature per operation | [Two overloads](#optional-native-file-information) for each of five operations |
| `FuseFileInfo.options` | Field, enum based on `long` | Property, enum based on `uint` |
| `TimeSpec.tv_sec` | `nint` | `long` on all architectures |
| `Fuse.CallMain` | Returns `PosixResult` | Returns `FuseMainResult` |
| Nonzero libfuse status from `Mount` | Throws `PosixException` | Throws `FuseMountException` |

## Rename and initialization

Remove `IFuseRenameWithFlags` and `IFuseInitWithConfig` from your class declaration.
If you already implemented them, keep the longer signatures and remove the old
overloads once callers have migrated. For explicit interface implementations,
change the qualifier to `IFuseOperations`. The proxy calls each operation once.

For example, consider a 2.x implementation that supports ordinary rename and
accepts the default mount configuration. The examples use `FuseDotNet` and
`LTRData.Extensions.Native.Memory`. `RenameByPath` is your existing rename logic.

**2.x**

```csharp
public PosixResult Rename(ReadOnlyNativeMemory<byte> from,
    ReadOnlyNativeMemory<byte> to) => RenameByPath(from, to);

public void Init(ref FuseConnInfo info) { }
```

**3.0**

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
    // Keep libfuse's defaults and the caller's command-line settings.
}
```

Reject unsupported flags before changing either entry. Implement `NoReplace` only
if you can protect an existing destination atomically. Checking for existence
before an ordinary rename leaves a race. `Exchange` requires an atomic swap of
two existing entries. The wrapper rejects conflicting or unknown flags with
`EINVAL` before calling your implementation.

In `Init`, change only the fields you need. The supported `FuseConfig` prefix ends
at `auto_cache`. Enable `hard_remove` only if you can serve open files after unlink.
Request only capabilities your implementation supports. For example, if you
support shared mappings of direct I/O files, use
`info.want |= info.capable & FuseCapabilities.DirectIoAllowMmap;` inside `Init`.
Both references are valid only until the callback returns.

## Optional native file information

Keep your existing overload and add the one in the last column. Both return
`PosixResult`. The longer signature appends `ref FuseFileInfo fileInfo` to the
parameters in the middle column.

| Method | Parameters without file information | Add to a 2.x class |
| --- | --- | --- |
| `GetAttr` | `ReadOnlyNativeMemory<byte> path, out FuseFileStat stat` | Shorter overload |
| `ChMod` | `NativeMemory<byte> path, PosixFileMode mode` | Longer overload |
| `ChOwn` | `NativeMemory<byte> path, int uid, int gid` | Longer overload |
| `Truncate` | `ReadOnlyNativeMemory<byte> path, long size` | Longer overload |
| `UTime` | `ReadOnlyNativeMemory<byte> path, TimeSpec atime, TimeSpec mtime` | Shorter overload |

The **shorter overload** runs when libfuse passes a NULL file information pointer,
even for an open file. The **longer overload** runs for any non-NULL pointer,
even if `fileInfo.Context` is null. An absent path appears as an empty memory
view. The proxy never retries an error through the other overload.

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

For writable files, a path might already identify a replacement file. Suppose
you store an `OpenFile` object in `Context` during `Open` or `Create`, and its
`SetLength` method returns a `PosixResult`. Keep your 2.x path-based `Truncate`
and add the handle-based overload below.

```csharp
public PosixResult Truncate(ReadOnlyNativeMemory<byte> path, long size,
    ref FuseFileInfo fileInfo)
    => fileInfo.Context is OpenFile file ? file.SetLength(size) : PosixResult.EBADF;
```

This implementation requires a valid handle. Follow the same identity checks
for attribute reads and changes. If an operation is unsupported, return an
appropriate error from both overloads. [MirrorFs](https://github.com/LTRData/FuseDotNet/blob/master/MirrorFs/MirrorFsOperations.cs)
shows one way to keep using the original descriptor after a rename or unlink.

## Timestamps and ARM32 file sizes

`TimeSpec.tv_sec` is now a `long`. Keep it as a 64-bit value when handling
timestamps after January 2038. The new `TimeSpec(long seconds, nint nanoseconds)`
constructor and comparison operators preserve sub-millisecond precision. The single-argument
constructor taking a single `long` still takes Unix milliseconds. In `UTime`,
handle each timestamp independently. Check `IsOmit` before converting the time
and preserve that attribute. `IsPseudoNow` requests the current time.

Use `FuseFileStat` for file attributes. On Linux i386 and ARM32 the wrapper
detects the time layout of the loaded libfuse once and marshals both `stat`
and `utimens` accordingly. Here are the native `stat` sizes in bytes.

| Process | glibc time32 | glibc time64 | musl 1.2 time64 |
| --- | ---: | ---: | ---: |
| i386 | 96 | 108 | 144 |
| ARM32 | 104 | 112 | 152 |

Musl retains the legacy inode offset and appends the three 64-bit timestamps.
Use `FuseFileStat.NativeStructSize` when allocating a single native buffer.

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
The time32 layouts use eight-byte timestamps. The timestamp
fields of `LinuxX86FileStat` and `LinuxArm32FileStat` became properties so
they can convert between these representations. Replace any references to
those fields passed by ref with an explicit read and assignment.

## File options

`FuseFileInfoOptions` now uses `uint`. The `options` field became a property. Ordinary
assignments such as `fileInfo.options |= FuseFileInfoOptions.direct_io;` still work.
Replace field references passed by ref with an explicit read, update and assignment.
Remove hand-written offset and padding workarounds. The wrapper exposes only the
supported native prefix, and the managed type size is unsuitable for allocating native
arrays. Never retain callback references or make a second owner of the `Context`
handle. Dispose resources you own and clear `fileInfo.Context` once in `Release`
or `ReleaseDir`. Clearing the property frees the managed handle without disposing
the object it referenced.

The property reads the loaded libfuse package version once. Configure native
lookup before first access. A failed static layout initialization can leave
`options` throwing `TypeInitializationException` even if a later `Fuse.CallMain`
works. Fix the library installation or mapping and restart the application.

The property accounts for the displaced bits in 3.14.1–3.16, including
`parallel_direct_writes`, and preserves unrecognized native
bits. Setting an unavailable option throws `NotSupportedException`. Set options before
allocating an open handle so a failure cannot leak the resource.

The proxy now translates `NotSupportedException` to `ENOTSUP`. Use this error for
an unsupported option or operation mode. Reserve `NotImplementedException` or
`ENOSYS` for a missing operation. On Linux, [returning `ENOSYS` from `Open`](https://github.com/libfuse/libfuse/blob/fuse-3.18.2/include/fuse.h#L455-L459)
can make the kernel accept the open and skip future calls on that mount.

Use matching headers and libraries for native tests. Distributions that change the ABI without changing
the reported package version need independent verification.

When checking open flags, use `PosixOpenFlags.AccessModes`. On musl the native
`O_ACCMODE` mask includes `O_SEARCH` (`O_PATH`). A hard-link callback now receives
the requested destination in `Link`'s second argument. Remove any workarounds
for receiving the source twice.

## Main procedure and errors

`Fuse.CallMain` returns `FuseMainResult`. Compare with `FuseMainResult.Success`.
When libfuse reports a failure from `Mount`, catch `FuseMountException` and read
its `Result`. The exception derives directly from `Exception`, so a 2.x
`catch (PosixException)` will miss it. In a `FuseService.Error` handler, check
`e.Exception` for the same type. The numeric result can serve as a process exit
code. This example assumes a method returning `int` and an argument list that
includes the program name.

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
Continue returning `PosixResult` from filesystem operations. `Fuse.TryUnmount`
still reports a `PosixResult` through its output parameter, and `Fuse.Unmount`
still throws `PosixException` on native failure.

## Before deploying

- [ ] Rebuild the host and all implementations. Load each plug-in using the
      same 3.x assembly the host will deploy.
- [ ] Exercise both overloads of each affected callback, including a supplied
      `FuseFileInfo` with no context. Verify that an error causes no second call.
- [ ] Check ordinary rename, an occupied destination with `NoReplace` and an
      `Exchange` request. Verify both entries are unchanged on rejection.
- [ ] Mount with disposable data. Keep a file open, rename it and create another
      file at its old path. Read attributes and truncate through the original
      descriptor. Check that the replacement stays intact, then repeat after unlink.
- [ ] Check timestamp precision and both sentinel values. On 32-bit Linux, verify
      the libfuse time ABI before testing a date in 2100 and a file over 4 GiB.
- [ ] Exercise a failed mount and a successful mount/unmount cycle. Check the
      reported status and verify that the server exits and releases its handles.
