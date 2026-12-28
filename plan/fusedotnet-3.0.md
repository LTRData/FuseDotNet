# FuseDotNet 3.0 — Simplified callback interface and native API corrections

## Objectives

Correct [#15](https://github.com/LTRData/FuseDotNet/issues/15) (file information layout),
[#16](https://github.com/LTRData/FuseDotNet/issues/16) (truncate file information),
[#17](https://github.com/LTRData/FuseDotNet/issues/17) (capabilities) and
[#18](https://github.com/LTRData/FuseDotNet/issues/18) (mount errors).
Allow source and binary breaks for correctness and simplicity. Preserve low allocation,
direct native memory access, supported frameworks, platforms, release automation and signing policy.

## One filesystem callback interface

Remove IFuseRenameWithFlags and IFuseInitWithConfig and their runtime checks. Put the complete
signatures on IFuseOperations. Do not add a separate truncate interface.

- `Rename(from, to, FuseRenameFlags flags)` receives ordinary renames as None. Reject unknown flags
  and invalid combinations in the proxy. NoReplace must preserve an existing destination and Exchange
  must swap entries atomically. Reject unsupported semantics before modifying either entry.
- `Init(ref FuseConnInfo info, ref FuseConfig config)` runs once with libfuse's initialized settings.
  Preserve the supported configuration prefix, command-line values, untouched tail and reference lifetime.

Require both overloads of each of the following methods on all targets. Append
`ref FuseFileInfo fileInfo` to the second overload. Keep existing path types.

| Operation | Parameters in the first overload |
| --- | --- |
| GetAttr | ReadOnlyNativeMemory&lt;byte&gt; path, out FuseFileStat stat |
| Truncate | ReadOnlyNativeMemory&lt;byte&gt; path, long size |
| ChMod | NativeMemory&lt;byte&gt; path, PosixFileMode mode |
| ChOwn | NativeMemory&lt;byte&gt; path, int uid, int gid |
| UTime | ReadOnlyNativeMemory&lt;byte&gt; path, TimeSpec atime, TimeSpec mtime |

Use native pointers internally. Dispatch exactly once using the presence of the pointer.

```csharp
var result = fileInfo == null
    ? operations.Truncate(path, size)
    : operations.Truncate(path, size, ref *fileInfo);
```

Never fabricate a structure, expose a null ref, retry on failure or retain callback-owned views.
Keep mandatory structure arguments as single refs and preserve exception and negative errno translation.
Document that an open file may arrive without file information and that a path may be absent with
file information. Show forwarding to path-based logic where safe and explain the risks after rename,
unlink or replacement. See the [native contract](https://github.com/libfuse/libfuse/blob/fuse-3.18.2/include/fuse.h).

## Native file information and capabilities

- Change FuseFileInfoOptions to uint. Keep write_page through noflush at bits 0–7 and add
  parallel_direct_writes at bit 8. Store a private four-byte native word at offset 4 and expose
  the strongly typed options property. Preserve Context ownership, padding, unknown bits and native tail.
- Verify process-specific alignment and handle offsets. Keep native references direct, without
  copying structures or allocating in dispatch.
- Account for [upstream bitfield differences](https://github.com/libfuse/libfuse/issues/1029).
  In 3.14.0 parallel_direct_writes is absent. In 3.14.1 through 3.16.2 it precedes flush at bit 3.
  In 3.17.1 and 3.18.2 it follows noflush at bit 8. Check boundaries and earlier versions against
  headers, identify the loaded package once including patch level, translate locally in options
  and report unsupported requests explicitly.
- Extend uint FuseCapabilities with HandleKillPrivV2 (21), ExpireOnly (26), SetXAttrExt (27),
  DirectIoAllowMmap (28), Passthrough (29), NoExportSupport (30) and OverIoUring (31).
  Leave negotiation to implementations, e.g. `info.want |= info.capable & FuseCapabilities.DirectIoAllowMmap;`.
  Defer extended 64-bit negotiation.

## Mount results

Use FuseMainResult for fuse_main_real and Fuse.CallMain. Map codes 0–7 to Success, InvalidArguments,
NoMountPoint, SetupFailed, MountFailed, DaemonizeFailed, SignalHandlersFailed and RuntimeError.
Mount throws FuseMountException derived directly from Exception with a typed Result on nonzero returns.
Describe the failure, include the numeric code and direct users to standard error. Preserve unknown codes.
Keep PosixResult for callbacks and TryUnmount, PosixException for Unmount, service error propagation
and cleanup. Both sample programs should report the correct libfuse exit code.

## Samples

Update MirrorFs and TempFs with the interface changes. Demonstrate overload forwarding where safe.
MirrorFs must resize the open stream under its synchronization lock when supplied, reject invalid
handles and continue supporting path-only truncation. Reject unsupported rename flags. Keep TempFs
minimal and report errors for unsupported behavior.

## Verification and delivery

1. Establish regression coverage against 2.0.2. Test native bitfields both ways, offsets, version
   differences, tail guards, handle allocation and release.
2. Correct file information layout and mappings.
3. Unify initialization and rename. Test invalid and unsupported flags, atomic semantics, single
   initialization, native write-back and untouched configuration bytes.
4. Implement overloads. Exercise both pointer states for every method, a missing path, valid references,
   exactly-once calls, exception translation and renamed, replaced and unlinked backing files.
5. Add capability names and compare with native headers including bit 31.
6. Correct mount results. Test codes 0–7, unknown results, invalid arguments without mounting,
   messages, service propagation and continued POSIX error handling.
7. Update README, architecture, XML comments, tests and a 3.0 migration guide covering recompilation,
   removed interfaces, signatures, forwarding, file information and errors. Target 3.0.0.

Build all library targets and both samples. Run native shims on .NET 10 and 11 on Linux x64 and ARM64.
Qualify FreeBSD x64 and Linux 32-bit layouts separately. Check allocation-free dispatch. Record
host, headers and runtime. Report live mount tests separately for truncate after rename or unlink,
direct I/O and capability negotiation. Keep changes in focused commits on the working branch.
Open a draft PR for maintainer review. Merging and publishing remain separate decisions.
