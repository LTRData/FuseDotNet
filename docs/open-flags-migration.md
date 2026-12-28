# Open flags in version 2.0

`PosixOpenFlags` is now a four-byte, integer-backed readonly struct, following the library's `PosixResult` design. Its named values match the running operating system and process ABI. Linux x86/x64 and ARM/ARM64 have different values for some flags; FreeBSD x64 has its own mapping. Integer conversion preserves unknown bits without translating the native `FuseFileInfo.flags` storage.

This is a binary-breaking API change. Rebuild consumers. Flag combinations, bitwise operators, comparisons and typed `HasFlag` calls are supported, but enum-specific reflection, serialization, generic constraints and constant switch patterns need adjustment. Runtime-selected named values cannot be used as C# compile-time constants. For example, use `case var flags when flags == PosixOpenFlags.Write` rather than `case PosixOpenFlags.Write`.

`DirSync` has been removed with no compatibility alias. The FreeBSD bit previously given that name is `O_DSYNC`, now named `DataSync`. Review each old use and select `DataSync` only if synchronized data writes were the intended behavior. `SynchronousWrites` represents `O_SYNC`; on Linux its mask contains more than the `O_DSYNC` bit.

FreeBSD-only flags such as `SharedLock`, `ExclusiveLock`, `Execute`, `TtyInit`, `Verify` and `ResolveBeneath` throw `PlatformNotSupportedException` when accessed on Linux. They are never represented as zero or unrelated Linux bits. Access modes still require masking with `AccessModes`; `Read` is zero and must not be detected with `HasFlag(Read)`. `ToString()` reports the raw hexadecimal bits.

## Creation modes and append

`ToFileMode()` now selects only creation/truncation behavior:

| Flags | FileMode |
| --- | --- |
| Create + CreateNew | CreateNew |
| Create + Truncate, without CreateNew | Create |
| Create, without either flag above | OpenOrCreate |
| Truncate, without Create | Truncate |
| Neither Create nor Truncate | Open |

`CreateNew` represents O_EXCL and does not request creation by itself. `Append` does not affect this table. Consumers must implement append at write time; the helper no longer returns `FileMode.Append`, which would create files without O_CREAT and prevent read/write opens.

MirrorFs owns each native descriptor in a safe handle. It uses `pread` and `pwrite` for positioned I/O and a single `write` on an `O_APPEND` descriptor for atomic append. This keeps ordinary writes visible to other handles before release. On 32-bit glibc the sample uses the large-file variants of open, positioned I/O, allocation and truncation. On musl, the ordinary symbols already accept 64-bit offsets. In 3.0, `AccessModes` follows musl's `O_ACCMODE` mask, including `O_PATH`.

With writeback caching enabled, the kernel supplies append offsets and can issue reads on originally write-only handles. MirrorFs opens those handles read/write and clears `O_APPEND` because [Linux also applies it to positioned writes](https://man7.org/linux/man-pages/man2/pread.2.html). Writeback caching requires excluding external changes to the backing files. The sample does not request that capability itself.

The sample retrieves open-file attributes with [`statx` and `AT_EMPTY_PATH`](https://man7.org/linux/man-pages/man2/statx.2.html) on Linux and `fstat` on FreeBSD. It uses `fchmod` and `futimens` for handle-based updates, so replacing or unlinking the original path does not redirect an update. Mode-zero allocation uses [Linux `fallocate`](https://man7.org/linux/man-pages/man2/fallocate.2.html) or [FreeBSD `posix_fallocate`](https://github.com/freebsd/freebsd-src/blob/releng/15.2/lib/libsys/posix_fallocate.2). Both preserve existing contents and extend the file when needed. Other allocation modes return `ENOTSUP` so [Linux keeps forwarding later allocations](https://github.com/libfuse/libfuse/blob/fuse-3.18.2/include/fuse_lowlevel.h#L1151-L1154). Path and handle attribute queries preserve the backing permission bits, including execute permissions.

MirrorFs remains an illustrative filesystem with other unimplemented operations. This change does not add complete POSIX locking, permission or durability semantics to the sample.

Run `sh Tests/OpenFlagsTests/run.sh` to check the platform values against native headers and exercise the sample's creation, truncation and append behavior.
