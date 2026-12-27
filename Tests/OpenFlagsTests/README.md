# Open flags and MirrorFs regression checks

Install the .NET 10 SDK, a C compiler, pkg-config and libfuse 3 development headers, then run from the repository root:

```sh
sh Tests/OpenFlagsTests/run.sh
```

The native shim obtains open-flag values and file-info offsets from the installed headers, and writes native flag bits into the managed file-info structure. Checks cover all exposed platform flags, unknown bits, unsupported BSD-only flags on Linux, creation/truncation combinations and the intentional removal of `DirSync`.

The C helper also sets named bitfields individually. Tests compare the resulting native bytes with managed option writes, checking adjacent fields, padding, unknown bits and tail guards. Select matching headers and the runtime library with `FUSE_CFLAGS` and `LD_LIBRARY_PATH`.

The [Mono build](../../BUILD.md#mono-library-checks) and .NET 10 and 11 run the same MirrorFs checks on disposable backing files for creation, exclusive creation, truncation by path and by handle, unsupported rename flags, invalid handles and release cleanup. After replacement and unlink, the tests truncate and read through the original handle. They check the original file's mode and timestamps and verify its size after truncation and a write.

All three runtimes check the errors for a missing append target without `O_CREAT` and an existing file with `O_CREAT | O_EXCL`. Successful opens cover read/write append, creation and truncation with `O_APPEND`, external file growth and concurrent writes through separate handles. The writeback test verifies that the kernel can read through a write-only open and supply the write offset.

The suite checks native descriptor release, write-only access, read-only truncation errors and allocation inside a file and beyond EOF. It verifies that a positioned write followed by an append through a second handle preserves both writes before and after release. It also extends an unlinked sparse file beyond 4 GiB, appends two bytes and verifies the size and contents.

[A separate C helper](time64.c) requests 64-bit `time_t` independently of the libfuse ABI. When older glibc only provides 32-bit time, the helper uses the Linux `utimensat_time64` system call to prepare future timestamps by path and by descriptor. All targets open existing files dated just past the 2038 cutoff and in 2100, verify nanoseconds, append and write at offsets beyond 4 GiB. Native conversion must report `EOVERFLOW` for timestamps outside the time32 range and preserve them on time64.

The tests update permissions and timestamps by path and by handle after unlink, checking that a replacement file stays unchanged. On older glibc they verify nanosecond precision through the last second of signed 32-bit time. Both setters must reject seconds above and below that range with `EOVERFLOW`, leave both timestamps unchanged on error and ignore out-of-range seconds for `UTIME_NOW` and `UTIME_OMIT`.

All three runtimes use native `UTIME_NOW` and `UTIME_OMIT` values to exercise every combination of current, omitted and explicit access/modification times. They verify that omitted timestamps remain unchanged and that a request setting both timestamps to now uses one current-time value.

No mount or root privileges are required. The script also works on FreeBSD with a compatible .NET 10 installation and libfuse headers. `DOTNET` may specify the SDK executable, and `FUSE_CFLAGS` may select a different header installation. These checks do not perform a live kernel FUSE mount.

Native helper libraries are built in temporary subdirectories of `Tests/Debug` and removed when the script exits. This avoids loading executable code from `/tmp` on systems where that filesystem is mounted with `noexec`.
