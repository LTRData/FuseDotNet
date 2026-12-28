using FuseDotNet;
using FuseDotNet.Extensions;
using FuseDotNet.Native;
using LTRData.Extensions.Native.Memory;
using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace MirrorFs;

#if NET5_0_OR_GREATER
[SupportedOSPlatform("linux")]
[SupportedOSPlatform("freebsd")]
#endif
internal static class NativeMethods
{
    private const int AtFdcwd = -100;
    private static readonly bool IsFreeBsd = RuntimeInformation.IsOSPlatform(OSPlatform.Create("FREEBSD"));

    // musl uses 64-bit off_t even in 32-bit processes and may omit the *64 aliases.
    private static readonly bool UseLargeFileSymbols = IntPtr.Size == 4 && !LinuxLibc.IsMusl;

    [DllImport("libc", EntryPoint = "open", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, SetLastError = true)]
    private static extern int Open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags, uint mode);

    [DllImport("libc", EntryPoint = "open64", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, SetLastError = true)]
    private static extern int Open64([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags, uint mode);

    [DllImport("libc", EntryPoint = "close", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern int CloseDescriptor(int fd);

    [DllImport("libc", EntryPoint = "pread", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, SetLastError = true)]
    private static extern nint PRead(FileHandle fd, nint buffer, nuint count, long offset);

    [DllImport("libc", EntryPoint = "pread64", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, SetLastError = true)]
    private static extern nint PRead64(FileHandle fd, nint buffer, nuint count, long offset);

    [DllImport("libc", EntryPoint = "pwrite", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, SetLastError = true)]
    private static extern nint PWrite(FileHandle fd, nint buffer, nuint count, long offset);

    [DllImport("libc", EntryPoint = "pwrite64", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, SetLastError = true)]
    private static extern nint PWrite64(FileHandle fd, nint buffer, nuint count, long offset);

    [DllImport("libc", EntryPoint = "write", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, SetLastError = true)]
    private static extern nint Write(FileHandle fd, nint buffer, nuint count);

    [DllImport("libc", EntryPoint = "ftruncate", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, SetLastError = true)]
    private static extern int FTruncate(FileHandle fd, long length);

    [DllImport("libc", EntryPoint = "ftruncate64", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, SetLastError = true)]
    private static extern int FTruncate64(FileHandle fd, long length);

    [DllImport("libc", EntryPoint = "fallocate", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, SetLastError = true)]
    private static extern int FAllocate(FileHandle fd, int mode, long offset, long length);

    [DllImport("libc", EntryPoint = "fallocate64", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, SetLastError = true)]
    private static extern int FAllocate64(FileHandle fd, int mode, long offset, long length);

    [DllImport("libc", EntryPoint = "posix_fallocate", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern int PosixFAllocate(FileHandle fd, long offset, long length);

    private static PosixResult Status(int result) => result < 0 ? Marshal.GetLastWin32Error() : PosixResult.Success;

    private static PosixResult TransferResult(nint result, out int length)
    {
        if (result < 0)
        {
            length = 0;
            return Marshal.GetLastWin32Error();
        }

        length = (int)result;
        return PosixResult.Success;
    }

    // Descriptor zero is valid. Passing this handle directly to P/Invoke
    // keeps the descriptor alive for the duration of each operation.
    internal sealed class FileHandle : SafeHandleMinusOneIsInvalid
    {
        private readonly bool canWrite;
        private readonly bool append;

        internal FileHandle(string path, PosixOpenFlags flags, uint mode) : base(ownsHandle: true)
        {
            canWrite = flags.ToFileAccess() != FileAccess.Read;
            append = flags.HasFlag(PosixOpenFlags.Append);
            if (!canWrite && flags.HasFlag(PosixOpenFlags.Truncate))
            {
                throw new PosixException(PosixResult.EINVAL);
            }

            var supported = PosixOpenFlags.AccessModes | PosixOpenFlags.Append | PosixOpenFlags.Truncate | PosixOpenFlags.Create;
            if (flags.HasFlag(PosixOpenFlags.Create))
            {
                supported |= PosixOpenFlags.CreateNew;
            }

            var nativeFlags = (flags & supported) | PosixOpenFlags.CloseOnExec;
            var fd = UseLargeFileSymbols ? Open64(path, nativeFlags, mode) : Open(path, nativeFlags, mode);
            if (fd < 0)
            {
                throw new PosixException(Marshal.GetLastWin32Error());
            }

            SetHandle((nint)fd);
        }

        internal PosixResult ReadAt(NativeMemory<byte> buffer, long offset, out int length)
        {
            var count = (nuint)buffer.Length;
            var result = UseLargeFileSymbols
                ? PRead64(this, buffer.Address, count, offset)
                : PRead(this, buffer.Address, count, offset);
            return TransferResult(result, out length);
        }

        internal PosixResult WriteAt(ReadOnlyNativeMemory<byte> buffer, long offset, out int length)
        {
            var count = (nuint)buffer.Length;
            if (append)
            {
                // A single write on O_APPEND lets the backing filesystem select EOF.
                return TransferResult(Write(this, buffer.Address, count), out length);
            }

            var result = UseLargeFileSymbols
                ? PWrite64(this, buffer.Address, count, offset)
                : PWrite(this, buffer.Address, count, offset);
            return TransferResult(result, out length);
        }

        internal PosixResult SetLength(long length)
        {
            if (!canWrite)
            {
                return PosixResult.EBADF;
            }

            return Status(UseLargeFileSymbols ? FTruncate64(this, length) : FTruncate(this, length));
        }

        internal PosixResult Allocate(long offset, long length)
        {
            if (IsFreeBsd)
            {
                // posix_fallocate returns the error number directly.
                return PosixFAllocate(this, offset, length);
            }

            return Status(UseLargeFileSymbols ? FAllocate64(this, 0, offset, length) : FAllocate(this, 0, offset, length));
        }

        protected override bool ReleaseHandle() => CloseDescriptor((int)handle) == 0;
    }

    // mode_t is uint32_t on Linux and uint16_t on FreeBSD.
    [DllImport("libc", EntryPoint = "fchmod", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, SetLastError = true)]
    private static extern int FChmod(FileHandle file, uint mode);

    [DllImport("libc", EntryPoint = "chmod", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, SetLastError = true)]
    private static extern int Chmod([MarshalAs(UnmanagedType.LPUTF8Str)] string path, uint mode);

    [DllImport("libc", EntryPoint = "fchmod", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, SetLastError = true)]
    private static extern int FreeBsdFChmod(FileHandle file, PosixFileMode mode);

    [DllImport("libc", EntryPoint = "chmod", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, SetLastError = true)]
    private static extern int FreeBsdChmod([MarshalAs(UnmanagedType.LPUTF8Str)] string path, PosixFileMode mode);

    internal static PosixResult SetMode(FileHandle file, PosixFileMode mode)
        => Status(IsFreeBsd ? FreeBsdFChmod(file, mode) : FChmod(file, (uint)mode));

    internal static PosixResult SetMode(string path, PosixFileMode mode)
        => Status(IsFreeBsd ? FreeBsdChmod(path, mode) : Chmod(path, (uint)mode));

    [DllImport("libc", EntryPoint = "futimens", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, SetLastError = true)]
    private static extern unsafe int Futimens(FileHandle file, void* times);

    [DllImport("libc", EntryPoint = "utimensat", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, SetLastError = true)]
    private static extern unsafe int UtimensAt(int dir, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, void* times, int flags);

    [DllImport("libc", EntryPoint = "__futimens64", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, SetLastError = true)]
    private static extern unsafe int Futimens64(FileHandle file, TimeSpec* times);

    [DllImport("libc", EntryPoint = "__utimensat64", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, SetLastError = true)]
    private static extern unsafe int UtimensAt64(int dir, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, TimeSpec* times, int flags);

    [DllImport("libc", EntryPoint = "__futimens_time64", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, SetLastError = true)]
    private static extern unsafe int MuslFutimens(FileHandle file, TimeSpec* times);

    [DllImport("libc", EntryPoint = "__utimensat_time64", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, SetLastError = true)]
    private static extern unsafe int MuslUtimensAt(int dir, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, TimeSpec* times, int flags);

    // Linux i386 and ARM EABI both assign 412 to utimensat_time64.
    private const int SysUtimensAtTime64 = 412;
    private static volatile bool missingTime64Setters;

    [DllImport("libc", EntryPoint = "syscall", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, SetLastError = true)]
    private static extern unsafe nint Syscall(nint number, int dir, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, long* times, int flags);

    [DllImport("libc", EntryPoint = "syscall", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, SetLastError = true)]
    private static extern unsafe nint Syscall(nint number, FileHandle file, nint path, long* times, int flags);

    internal static PosixResult SetTimes(FileHandle file, TimeSpec access, TimeSpec modification)
        => SetTimes(file, string.Empty, access, modification);

    internal static PosixResult SetTimes(string path, TimeSpec access, TimeSpec modification)
        => SetTimes(null, path, access, modification);

    private static unsafe PosixResult SetTimes(FileHandle? file, string path, TimeSpec access, TimeSpec modification)
    {
        var times = stackalloc TimeSpec[2] { access, modification };
        if (IntPtr.Size == 8)
        {
            return Status(file is null ? UtimensAt(AtFdcwd, path, times, 0) : Futimens(file, times));
        }

        if (LinuxLibc.IsMusl)
        {
            return Status(file is null ? MuslUtimensAt(AtFdcwd, path, times, 0) : MuslFutimens(file, times));
        }

        // These are glibc's _TIME_BITS=64 entry points on i386 and ARM32.
        // The backing libc and the loaded libfuse can use different time ABIs.
        if (!missingTime64Setters)
        {
            try
            {
                return Status(file is null ? UtimensAt64(AtFdcwd, path, times, 0) : Futimens64(file, times));
            }
            catch (EntryPointNotFoundException)
            {
                // Both symbols arrived in glibc 2.34. Avoid an exception on every update.
                missingTime64Setters = true;
            }
        }

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux)
            && RuntimeInformation.ProcessArchitecture is Architecture.X86 or Architecture.Arm)
        {
            // Each __kernel_timespec has two signed 64-bit fields, including tv_nsec.
            // A NULL path targets the open file even after rename or unlink.
            var kernelTimes = stackalloc long[4] { access.tv_sec, access.tv_nsec, modification.tv_sec, modification.tv_nsec };
            var result = file is null
                ? Syscall(SysUtimensAtTime64, AtFdcwd, path, kernelTimes, 0)
                : Syscall(SysUtimensAtTime64, file, 0, kernelTimes, 0);
            var status = Status((int)result);
            if (status != PosixResult.ENOSYS)
            {
                return status;
            }
        }

        return SetLegacyTimes(file, path, times);
    }

    private static unsafe PosixResult SetLegacyTimes(FileHandle? file, string path, TimeSpec* times)
    {
        // Older glibc only exports the original time32 functions.
        var legacy = stackalloc int[4];
        for (var i = 0; i < 2; i++)
        {
            var time = times[i];
            var seconds = time.IsOmit || time.IsPseudoNow ? 0 : time.tv_sec;
            if (seconds is < int.MinValue or > int.MaxValue)
            {
                return LinuxResult.EOVERFLOW;
            }

            legacy[i * 2] = (int)seconds;
            legacy[(i * 2) + 1] = (int)time.tv_nsec;
        }

        return Status(file is null ? UtimensAt(AtFdcwd, path, legacy, 0) : Futimens(file, legacy));
    }

    [DllImport("libc", EntryPoint = "stat", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, SetLastError = true)]
    private static extern int FreeBsdStat([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out FreeBSDX64FileStat stat);

    [DllImport("libc", EntryPoint = "fstat", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, SetLastError = true)]
    private static extern int FreeBsdFStat(FileHandle file, out FreeBSDX64FileStat stat);

    // Linux UAPI <linux/stat.h>. statx has the same 256-byte layout on all
    // supported Linux architectures, including 64-bit seconds on i386.
    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct StatxBuffer
    {
        [FieldOffset(0x00)] public uint Mask;
        [FieldOffset(0x1C)] public PosixFileMode Mode;
        [FieldOffset(0x28)] public ulong Size;
        [FieldOffset(0x40)] public long AccessSeconds;
        [FieldOffset(0x48)] public uint AccessNanoseconds;
        [FieldOffset(0x50)] public long BirthSeconds;
        [FieldOffset(0x58)] public uint BirthNanoseconds;
        [FieldOffset(0x60)] public long ChangeSeconds;
        [FieldOffset(0x68)] public uint ChangeNanoseconds;
        [FieldOffset(0x70)] public long ModificationSeconds;
        [FieldOffset(0x78)] public uint ModificationNanoseconds;
    }

    [DllImport("libc", EntryPoint = "statx", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, SetLastError = true)]
    private static extern unsafe int Statx(FileHandle fd, byte* path, int flags, uint mask, out StatxBuffer info);

    [DllImport("libc", EntryPoint = "statx", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, SetLastError = true)]
    private static extern int Statx(int fd, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags, uint mask, out StatxBuffer info);

    internal static PosixResult GetAttr(FileHandle file, out FuseFileStat stat)
        => GetAttr(file, string.Empty, out stat);

    internal static PosixResult GetAttr(string path, out FuseFileStat stat)
        => GetAttr(null, path, out stat);

    private static unsafe PosixResult GetAttr(FileHandle? handle, string path, out FuseFileStat stat)
    {
        stat = default;
        if (IsFreeBsd)
        {
            FreeBSDX64FileStat native;
            var status = handle is null ? FreeBsdStat(path, out native) : FreeBsdFStat(handle, out native);
            if (status < 0)
            {
                return Marshal.GetLastWin32Error();
            }

            SetModeAndSize(ref stat, native.st_mode, native.st_size);
            stat.st_birthtim = native.st_birthtim;
            stat.st_atim = native.st_atim;
            stat.st_mtim = native.st_mtim;
            stat.st_ctim = native.st_ctim;
            return PosixResult.Success;
        }

        const int atEmptyPath = 0x1000;
        const uint statxBasicStats = 0x7FF;
        const uint statxBtime = 0x800;
        const uint mask = statxBasicStats | statxBtime;
        var emptyPath = (byte)0;
        StatxBuffer info;
        try
        {
            var result = handle is null
                ? Statx(AtFdcwd, path, 0, mask, out info)
                : Statx(handle, &emptyPath, atEmptyPath, mask, out info);
            if (result < 0)
            {
                return Marshal.GetLastWin32Error();
            }
        }
        catch (EntryPointNotFoundException)
        {
            return PosixResult.ENOTSUP;
        }

        SetModeAndSize(ref stat, info.Mode, (long)info.Size);
        if ((info.Mask & statxBtime) != 0)
        {
            stat.st_birthtim = new(info.BirthSeconds, (nint)info.BirthNanoseconds);
        }

        stat.st_atim = new(info.AccessSeconds, (nint)info.AccessNanoseconds);
        stat.st_mtim = new(info.ModificationSeconds, (nint)info.ModificationNanoseconds);
        stat.st_ctim = new(info.ChangeSeconds, (nint)info.ChangeNanoseconds);
        return PosixResult.Success;
    }

    private static void SetModeAndSize(ref FuseFileStat stat, PosixFileMode mode, long size)
    {
        // MirrorFs exposes directories and ordinary files. Preserve all permission bits.
        const PosixFileMode typeMask = (PosixFileMode)0xF000;
        var directory = (mode & typeMask) == PosixFileMode.Directory;
        stat.st_mode = (mode & ~typeMask) | (directory ? PosixFileMode.Directory : PosixFileMode.Regular);
        stat.st_size = directory ? 0 : size;
    }
}