using FuseDotNet;
using FuseDotNet.Extensions;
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
    [DllImport("libc", EntryPoint = "write", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, SetLastError = true)]
    private static extern nint Write(SafeHandle fd, nint buffer, nuint count);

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

#if NETSTANDARD2_1
    // Mono's FileStream performs a time32 stat during open on i386. Keep the
    // descriptor in libc for its entire lifetime and use 64-bit offsets.
    [DllImport("libc", EntryPoint = "open64", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, SetLastError = true)]
    private static extern int Open64([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags, uint mode);

    [DllImport("libc", EntryPoint = "close", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern int CloseDescriptor(int fd);

    [DllImport("libc", EntryPoint = "pread64", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, SetLastError = true)]
    private static extern nint PRead64(FileHandle fd, nint buffer, nuint count, long offset);

    [DllImport("libc", EntryPoint = "pwrite64", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, SetLastError = true)]
    private static extern nint PWrite64(FileHandle fd, nint buffer, nuint count, long offset);

    [DllImport("libc", EntryPoint = "ftruncate64", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, SetLastError = true)]
    private static extern int FTruncate64(FileHandle fd, long length);

    [DllImport("libc", EntryPoint = "fallocate64", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, SetLastError = true)]
    private static extern int FAllocate64(FileHandle fd, int mode, long offset, long length);

    internal sealed class FileHandle : SafeHandleMinusOneIsInvalid
    {
        internal FileHandle(string path, PosixOpenFlags flags, uint mode) : base(ownsHandle: true)
        {
            CanWrite = flags.ToFileAccess() != FileAccess.Read;
            if (!CanWrite && flags.HasFlag(PosixOpenFlags.Truncate))
            {
                throw new PosixException(PosixResult.EINVAL);
            }

            var supported = PosixOpenFlags.AccessModes | PosixOpenFlags.Append | PosixOpenFlags.Truncate | PosixOpenFlags.Create;
            if (flags.HasFlag(PosixOpenFlags.Create))
            {
                supported |= PosixOpenFlags.CreateNew;
            }

            var fd = Open64(path, (flags & supported) | PosixOpenFlags.CloseOnExec, mode);
            if (fd < 0)
            {
                throw new PosixException(Marshal.GetLastWin32Error());
            }

            SetHandle((nint)fd);
        }

        internal bool CanWrite { get; }

        internal void SetLength(long length)
        {
            if (FTruncate64(this, length) < 0)
            {
                throw new PosixException(Marshal.GetLastWin32Error());
            }
        }

        protected override bool ReleaseHandle() => CloseDescriptor((int)handle) == 0;
    }

    internal static FileHandle Open(string path, PosixOpenFlags flags, uint mode) => new(path, flags, mode);

    internal static PosixResult ReadAt(FileHandle file, NativeMemory<byte> buffer, long offset, out int length)
        => TransferResult(PRead64(file, buffer.Address, (nuint)buffer.Length, offset), out length);

    internal static PosixResult WriteAt(FileHandle file, ReadOnlyNativeMemory<byte> buffer, long offset, bool append, out int length)
        => TransferResult(append
            ? Write(file, buffer.Address, (nuint)buffer.Length)
            : PWrite64(file, buffer.Address, (nuint)buffer.Length, offset), out length);

    internal static PosixResult Allocate(FileHandle file, long offset, long length)
        => FAllocate64(file, 0, offset, length) < 0 ? Marshal.GetLastWin32Error() : PosixResult.Success;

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
        const int atFdcwd = -100;
        const int atEmptyPath = 0x1000;
        const uint statxBasicStats = 0x7FF;
        const uint statxBtime = 0x800;
        const uint mask = statxBasicStats | statxBtime;
        stat = default;
        var emptyPath = (byte)0;
        StatxBuffer info;
        try
        {
            // Mono's File.Exists can report a missing file for a time32 overflow.
            var result = handle is null
                ? Statx(atFdcwd, path, 0, mask, out info)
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

        // Keep MirrorFs's file modes and leave directory sizes unset.
        const PosixFileMode typeMask = (PosixFileMode)0xF000;
        var directory = (info.Mode & typeMask) == PosixFileMode.Directory;
        var attributes = directory ? FileAttributes.Directory : default;
        if ((info.Mode & PosixFileMode.OwnerWrite) == 0)
        {
            attributes |= FileAttributes.ReadOnly;
        }

        stat.st_mode = attributes.ToPosixFileMode();
        stat.st_size = directory ? 0 : (long)info.Size;

        // Keep the full timestamp until FuseFileStat checks the libfuse time ABI.
        if ((info.Mask & statxBtime) != 0)
        {
            stat.st_birthtim = new(info.BirthSeconds, (nint)info.BirthNanoseconds);
        }

        stat.st_atim = new(info.AccessSeconds, (nint)info.AccessNanoseconds);
        stat.st_mtim = new(info.ModificationSeconds, (nint)info.ModificationNanoseconds);
        stat.st_ctim = stat.st_mtim;
        return PosixResult.Success;
    }
#else
    internal static PosixResult GetAttr(string path, out FuseFileStat stat)
    {
        stat = default;
        FileSystemInfo info;
        if (File.Exists(path))
        {
            var file = new FileInfo(path);
            stat.st_size = file.Length;
            info = file;
        }
        else if (Directory.Exists(path))
        {
            info = new DirectoryInfo(path);
        }
        else
        {
            return PosixResult.ENOENT;
        }

        stat.st_birthtim = info.CreationTimeUtc;
        stat.st_mtim = info.LastWriteTimeUtc;
        stat.st_ctim = stat.st_mtim;
        stat.st_atim = info.LastAccessTimeUtc;
        stat.st_mode = info.Attributes.ToPosixFileMode();
        return PosixResult.Success;
    }

    internal static PosixResult GetAttr(FileStream stream, out FuseFileStat stat)
    {
        var handle = stream.SafeFileHandle;
        stat = default;
        stat.st_size = stream.Length;
        stat.st_birthtim = File.GetCreationTimeUtc(handle);
        stat.st_mtim = File.GetLastWriteTimeUtc(handle);
        stat.st_ctim = stat.st_mtim;
        stat.st_atim = File.GetLastAccessTimeUtc(handle);
        stat.st_mode = File.GetAttributes(handle).ToPosixFileMode();
        return PosixResult.Success;
    }

    [DllImport("libc", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, SetLastError = true)]
    private static extern int open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags, uint mode);

    internal static PosixResult ReadAt(FileStream stream, NativeMemory<byte> buffer, long offset, out int length)
    {
        lock (stream)
        {
            stream.Position = offset;
            length = stream.Read(buffer.Span);
        }

        return PosixResult.Success;
    }

    internal static PosixResult WriteAt(FileStream stream, ReadOnlyNativeMemory<byte> buffer, long offset, bool append, out int length)
    {
        lock (stream)
        {
            if (append)
            {
                return TransferResult(Write(stream.SafeFileHandle, buffer.Address, (nuint)buffer.Length), out length);
            }

            stream.Position = offset;
            stream.Write(buffer.Span);
            length = buffer.Length;
        }

        return PosixResult.Success;
    }

    internal static FileStream Open(string path, PosixOpenFlags flags, uint mode)
    {
        if (!flags.HasFlag(PosixOpenFlags.Append))
        {
            return File.Open(path, flags.ToFileMode(), flags.ToFileAccess(), flags.ToFileShare());
        }

        // A native O_APPEND descriptor and write() provide atomic append even
        // across separate handles and writers outside this FUSE mount. FileStream
        // writes may use pwrite(), whose interaction with O_APPEND differs by OS.
        flags &= PosixOpenFlags.AccessModes | PosixOpenFlags.Create | PosixOpenFlags.CreateNew | PosixOpenFlags.Truncate;
        flags |= PosixOpenFlags.Append | PosixOpenFlags.CloseOnExec;

        var fd = open(path, flags, mode);

        if (fd < 0)
        {
            throw new PosixException(Marshal.GetLastWin32Error());
        }

        var handle = new SafeFileHandle((nint)fd, ownsHandle: true);

        try
        {
            // Disable managed buffering because append writes use the same
            // descriptor directly. Reads still use the normal FileStream path.
            return new FileStream(handle, flags.ToFileAccess(), bufferSize: 1, isAsync: false);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }
#endif
}