# Open flags and MirrorFs regression checks

Install the .NET 10 SDK, a C compiler, pkg-config and libfuse 3 development headers, then run from the repository root:

```sh
sh Tests/OpenFlagsTests/run.sh
```

The native shim obtains open-flag values and file-info offsets from the installed headers, and writes native flag bits into the managed file-info structure. Checks cover all exposed platform flags, unknown bits, unsupported BSD-only flags on Linux, creation/truncation combinations and the intentional removal of `DirSync`.

The C helper also sets named bitfields individually. Tests compare the resulting native bytes with managed option writes, checking adjacent fields, padding, unknown bits and tail guards. Select matching headers and the runtime library with `FUSE_CFLAGS` and `LD_LIBRARY_PATH`.

The [Mono build](../../BUILD.md#mono-library-checks) and .NET 10 and 11 run the same MirrorFs checks on disposable backing files for creation, exclusive creation, truncation by path and by stream, unsupported rename flags, invalid handles and release cleanup. After replacement and unlink, the tests truncate and read through the original stream. MirrorFs returns `ENOTSUP` for handle-based attributes on `netstandard2.1`. On .NET 10 and 11 the tests verify the open file's size.

All three runtimes check append failures for a missing file without `O_CREAT` and an existing file with `O_CREAT | O_EXCL`. They also verify that writeback caching permits reads on a write-only open and honors the supplied write offset. These cases work on Mono because they avoid wrapping a native descriptor in a `FileStream`.

Successful native append opens require .NET 10 or 11 in this suite. These checks cover read/write append, creation and truncation with `O_APPEND`, external file growth and concurrent writes through separate handles.

All three runtimes use native `UTIME_NOW` and `UTIME_OMIT` values to exercise every combination of current, omitted and explicit access/modification times. They verify that omitted timestamps remain unchanged and that a request setting both timestamps to now uses one current-time value.

No mount or root privileges are required. The script also works on FreeBSD with a compatible .NET 10 installation and libfuse headers. `DOTNET` may specify the SDK executable, and `FUSE_CFLAGS` may select a different header installation. These checks do not perform a live kernel FUSE mount.

Native helper libraries are built in temporary subdirectories of `Tests/Debug` and removed when the script exits. This avoids loading executable code from `/tmp` on systems where that filesystem is mounted with `noexec`.
