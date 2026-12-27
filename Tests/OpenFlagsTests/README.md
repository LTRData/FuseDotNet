# Open flags and MirrorFs regression checks

Install the .NET 10 SDK, a C compiler, pkg-config and libfuse 3 development headers, then run from the repository root:

```sh
sh Tests/OpenFlagsTests/run.sh
```

The native shim obtains open-flag values and file-info offsets from the installed headers, and writes native flag bits into the managed file-info structure. Checks cover all exposed platform flags, unknown bits, unsupported BSD-only flags on Linux, creation/truncation combinations and the intentional removal of `DirSync`.

The C helper also sets named bitfields individually. Tests compare the resulting native bytes with managed option writes, checking adjacent fields, padding, unknown bits and tail guards. Select matching headers and the runtime library with `FUSE_CFLAGS` and `LD_LIBRARY_PATH`.

The [Mono build](../../BUILD.md#mono-library-checks) and .NET 10 and 11 run the same MirrorFs checks on disposable backing files for creation, exclusive creation, truncation by path and by stream, unsupported rename flags, invalid handles and release cleanup. After replacement and unlink, the tests truncate and read through the original stream. They check the original file's mode and timestamps and verify its size after truncation and a buffered write.

All three runtimes check the errors for a missing append target without `O_CREAT` and an existing file with `O_CREAT | O_EXCL`. Successful opens cover read/write append, creation and truncation with `O_APPEND`, external file growth and concurrent writes through separate handles. The writeback test verifies that the kernel can read through a write-only open and supply the write offset.

On Mono an additional check extends an unlinked sparse file beyond 4 GiB, appends two bytes, verifies the size and reads the bytes back at the original end of the file. This guards against 32-bit offset limits in Mono.Posix seek and truncate operations on i386.

The Mono suite also uses [a separate C helper](time64.c) to set access and modification times on an open, unlinked file. Only that helper requests 64-bit `time_t`, leaving the libfuse shim's native ABI unchanged. The test verifies seconds and nanoseconds at the 2038 boundary and in 2100. On i386 it checks that native conversion reports `EOVERFLOW` for out-of-range values. A wrapped date would incorrectly pass the range check.

All three runtimes use native `UTIME_NOW` and `UTIME_OMIT` values to exercise every combination of current, omitted and explicit access/modification times. They verify that omitted timestamps remain unchanged and that a request setting both timestamps to now uses one current-time value.

No mount or root privileges are required. The script also works on FreeBSD with a compatible .NET 10 installation and libfuse headers. `DOTNET` may specify the SDK executable, and `FUSE_CFLAGS` may select a different header installation. These checks do not perform a live kernel FUSE mount.

Native helper libraries are built in temporary subdirectories of `Tests/Debug` and removed when the script exits. This avoids loading executable code from `/tmp` on systems where that filesystem is mounted with `noexec`.
