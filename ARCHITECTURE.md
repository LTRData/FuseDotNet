# FuseDotNet architecture

FuseDotNet bridges managed filesystem implementations to native FUSE 3 callbacks, using native-memory views to reduce allocations. See [README.md](README.md) for public usage and platform requirements.

```text
OS kernel FUSE requests <-> native libfuse
                       <-> managed callback proxy
                       <-> IFuseOperations implementation
                       <-> application-specific backing store
```

| Area | Responsibility |
| --- | --- |
| [Fuse.cs](FuseDotNet/Fuse.cs) | Native mount and callback setup. |
| [FuseOperationProxy.cs](FuseDotNet/FuseOperationProxy.cs) | Callback dispatch and managed/native result translation. |
| [IFuseOperations.cs](FuseDotNet/IFuseOperations.cs) | Public filesystem operation contract. |
| [Native](FuseDotNet/Native) | Native ABI and platform-specific interop. |
| [FuseService.cs](FuseDotNet/FuseService.cs) | Service-style mount lifecycle. |
| [MirrorFs](MirrorFs), [TempFs](TempFs) | Example implementations, not complete general-purpose filesystems. |
| [Tests](Tests) | Native shim and managed regression checks. |

[IFuseOperations](FuseDotNet/IFuseOperations.cs) includes rename flags and initialization configuration. The proxy dispatches one of two overloads for each nullable file-information pointer. A NULL pointer can occur even for an open file. An operation with file information may have an empty path.

[FileInfoView](FuseDotNet/Native/FileInfoView.cs) borrows the native prefix directly on the usual layouts. Pre-3.17 i386 has a shorter prefix, so the view adapts it on the stack and writes back the option word, handle and lock owner on return. The [options property](FuseDotNet/FuseFileInfo.cs) handles the [upstream bitfield change](https://github.com/libfuse/libfuse/issues/1029). See the [3.0 migration guide](docs/migrating-to-3.0.md).

Native paths and buffers belong to the callback; retaining them after return is unsafe. The caller owns backing resources for the mount lifetime; callbacks can be concurrent.

Use the actual native ABI and platform mappings rather than inventing flags or assuming structure layout. Keep native translation in the wrapper and filesystem semantics in the implementation. Unsupported native callbacks and unsupported implementation behavior must remain distinguishable. MirrorFs exposes real files and can modify them; TempFs is a minimal demonstration. See [open flags migration](docs/open-flags-migration.md) and [BUILD.md](BUILD.md).
