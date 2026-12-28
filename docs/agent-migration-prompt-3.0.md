# Migrate this filesystem from FuseDotNet 2.x to 3.x

Inspect the consuming repository, implement the migration to the
`LTRData.FuseDotNet` NuGet package and verify the result. Use the requested 3.x
version or a stable 3.x release that fits the project's version policy. If the
project already uses 3.x, audit the migration and fix remaining gaps. Preserve
the supported platforms, target frameworks and filesystem behavior, including
read-only restrictions.

## Understand the implementation first

Read the [3.0 migration guide](https://github.com/LTRData/FuseDotNet/blob/master/docs/migrating-to-3.0.md).
The restored package includes `README.md`, `docs/migrating-to-3.0.md` and XML
documentation for each target framework. Use those files when working offline.

For the original 3.0 contract, review
[`IFuseOperations`](https://github.com/LTRData/FuseDotNet/blob/cfd36efe550df56f21ac0cbb06bea91f429b1925/FuseDotNet/IFuseOperations.cs),
the [callback proxy](https://github.com/LTRData/FuseDotNet/blob/cfd36efe550df56f21ac0cbb06bea91f429b1925/FuseDotNet/FuseOperationProxy.cs)
and [open flag semantics](https://github.com/LTRData/FuseDotNet/blob/cfd36efe550df56f21ac0cbb06bea91f429b1925/docs/open-flags-migration.md).
[MirrorFs](https://github.com/LTRData/FuseDotNet/tree/cfd36efe550df56f21ac0cbb06bea91f429b1925/MirrorFs)
illustrates descriptor-based operations. Choose an approach that fits this
filesystem's backing store.

Find every implementation, adapter, base class, test double, host and plug-in.
Trace how an open object is identified from `Open` or `Create` through `Release`,
including concurrent callbacks, rename, replacement and unlink. Identify any
workarounds for 2.x behavior and determine which operations the backend supports
atomically.

## Migrate the callback contract

3.0 breaks source and binary compatibility. Update package references, central
versions and lock files as applicable. Rebuild consumers together and verify that
hosts and plug-ins load the same 3.x assembly.

Move `IFuseRenameWithFlags` and `IFuseInitWithConfig` implementations onto
`IFuseOperations`, including explicit interface implementations.

- Use `Rename(from, to, flags)`. Preserve ordinary rename. `NoReplace` must protect
  an existing destination atomically. An existence check followed by an ordinary
  rename leaves a race. `Exchange` requires an atomic swap. Reject unsupported
  flags before changing either entry.
- Use `Init(ref info, ref config)`. Preserve libfuse defaults and command-line
  settings. Request only capabilities the kernel advertises and the filesystem
  implements. Review open files after unlink before enabling `hard_remove`, and
  check concurrency and caching assumptions before enabling writeback or direct I/O.

Implement both overloads of `GetAttr`, `ChMod`, `ChOwn`, `Truncate` and `UTime`.
The native file information pointer selects exactly one overload.

- A NULL pointer selects the shorter overload, even for an open file.
- Any supplied pointer selects the overload with `ref FuseFileInfo`, even when
  `fileInfo.Context` is null. An absent path appears as an empty memory view.
- The proxy never retries an error through the other overload. Return an
  appropriate error from both overloads for operations the filesystem rejects.

**Preserve the identity of the original open object.** Use a valid handle or
stable object identifier when available. Delegate to common path logic only when
the path is guaranteed to identify the intended object. If identity cannot be
established, return an appropriate error. Never read or modify a replacement
file through the original handle.

## Audit behavior that can change even when the code compiles

- **Ownership.** Callback memory and references expire on return. Copy data that
  must outlive a call. Clean up failed opens. Dispose owned resources and clear
  `Context` exactly once in `Release` or `ReleaseDir`. Clearing the property frees
  the managed handle without disposing the referenced object.
- **Native workarounds.** For 3.0.1 or later, review private libfuse imports.
  Linux runtime SONAMEs are supported directly. If the application requires
  a private library, map all three names or disable fallback with
  `AppContext.SetSwitch("FuseDotNet.DisableLibFuseFallback", true)` before
  using libfuse or `FuseFileInfo.options`. Test with the private library
  missing and a system library available. Replace manual
  `fuse_get_context` reads with `Fuse.TryGetContext` on the callback thread.
  Preserve the authorization policy. Handle an unavailable caller, including
  all-zero IDs during cleanup, and always release owned resources.
- **Options and flags.** `FuseFileInfo.options` is a property and
  `FuseFileInfoOptions` uses `uint`. Remove obsolete offset and bitfield
  workarounds. Set options before acquiring handles where practical. Mask access
  with `PosixOpenFlags.AccessModes` because `Read` is zero. Check creation,
  truncation, append at write time, permission bits and ownership. `Link` now
  receives the destination in its second argument.
- **Unsupported requests.** Return `ENOTSUP` for an unsupported option or mode.
  Reserve `ENOSYS` for a missing operation. Linux can stop forwarding subsequent
  requests after `ENOSYS`, particularly for `Open` and `FAllocate`.
- **Timestamps.** Keep `TimeSpec.tv_sec` as a `long`. The one-argument constructor
  takes Unix milliseconds. The two-argument form takes seconds and nanoseconds.
  Before conversion, check each timestamp independently. Preserve the existing
  value for `IsOmit` and use the current time for `IsPseudoNow`. Keep the
  available precision. On 32-bit Linux, audit custom
  marshalling for glibc and musl layouts. Post-2038 updates require time64
  libfuse because time32 can wrap seconds before the callback runs.
- **Mount failures.** Compare `Fuse.CallMain` with `FuseMainResult.Success`.
  Catch `FuseMountException` from `Mount` and inspect `Result`. A
  `PosixException` catch will miss it. Review `FuseService.Error`, logging and
  exit codes. Callbacks and unmounting retain POSIX error handling.

## Verify the migration

Build all supported targets and add focused regression tests. Exercise both
overloads, null context, absent paths, rename conflicts, both timestamp
sentinels and unsupported requests followed by valid ones. Verify that rejected
mutations leave the original data and metadata intact.

Where FUSE is available, use disposable backing data and a temporary mount.

1. Keep file A open, rename it and create file B at A's old path.
2. Query attributes and truncate through A's original descriptor. Verify that
   the operation affects A and B remains intact. Repeat after unlink where supported.
3. For read-only or immutable filesystems, verify object identity and rejected
   mutations within the operations the filesystem supports.
4. Exercise a failed mount and a successful mount/unmount cycle. Check the
   reported status, server exit and resource cleanup.

Report the changes, behavioral decisions, removed workarounds and coordinated
deployment requirements. List commands and results separately for builds,
callback tests and live mounts. Identify untested environments and give
reproduction steps for outstanding checks. Leave publishing, deployment and
pushing to the maintainer unless explicitly requested.
