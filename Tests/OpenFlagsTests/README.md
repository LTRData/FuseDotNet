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

The tests set timestamps through 2100 by path and by handle after unlink, checking nanoseconds and verifying that a replacement file stays unchanged. On older glibc, invalid nanoseconds must return `EINVAL` even for a date outside the time32 range.

On Debian 11 i386 and ARM32, `REQUIRE_LEGACY_GLIBC=1` checks that libc lacks the time64 setters so the suite exercises the real `utimensat_time64` syscall.

On older glibc, `TEST_TIME64_ENOSYS` selects how a separate Mono process simulates a missing syscall after the full suite.

- `1` uses `strace` on i386 and native ARM32. The script checks the trace for an injected `ENOSYS` from `utimensat_time64`.
- `dllmap` works under QEMU user-mode emulation, where guest `ptrace` is unavailable. The script applies a [Mono DllMap configuration](time64.config) to a temporary copy of the test assembly. It redirects MirrorFs's two `libc` imports of `syscall` to a [test helper](time64.c) and requires evidence of injection by both path and open handle. The time32 setters and libc's internal syscalls still run normally.

Both modes check that the time32 setters preserve nanoseconds through the last representable second, reject seconds above and below the signed 32-bit range with `EOVERFLOW`, and leave both timestamps unchanged on error. The tests also pass out-of-range seconds with `UTIME_NOW` and `UTIME_OMIT` to verify that the setters ignore them.

All three runtimes use native `UTIME_NOW` and `UTIME_OMIT` values to exercise every combination of current, omitted and explicit access/modification times. They verify that omitted timestamps remain unchanged and that a request setting both timestamps to now uses one current-time value.

No mount or root privileges are required. FreeBSD amd64 and [ARM64](../../BUILD.md#freebsd-arm64) run the same checks on .NET 10. CI also runs them on [Mono 6.8](../../BUILD.md#mono-library-checks) on amd64 and on ARM64 when the [runtime is cached](../../BUILD.md#mono-68-runtime-cache). `DOTNET` may specify the SDK executable, and `FUSE_CFLAGS` may select a different header installation. These checks do not perform a live kernel FUSE mount.

Native helper libraries are built in temporary subdirectories of `Tests/Debug` and removed when the script exits. This avoids loading executable code from `/tmp` on systems where that filesystem is mounted with `noexec`.
