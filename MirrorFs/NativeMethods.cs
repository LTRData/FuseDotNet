using FuseDotNet;
using FuseDotNet.Extensions;
using Microsoft.Win32.SafeHandles;
#if NETSTANDARD2_1
using Mono.Unix.Native;
#endif
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace MirrorFs;

#if NET5_0_OR_GREATER
[SupportedOSPlatform("linux")]
[SupportedOSPlatform("freebsd")]
#endif
internal static class NativeMethods
{
    [DllImport("libc", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, SetLastError = true)]
    internal static extern unsafe nint write(SafeFileHandle fd, byte* buffer, nuint count);

#if NETSTANDARD2_1
    internal static FileStream OpenAppend(string path, PosixOpenFlags flags)
    {
        // Mono cannot wrap a descriptor from open() in a FileStream. Let Mono
        // own the descriptor and keep FileStream's 64-bit seek/truncate on i386.
        FileStream stream;
        try
        {
            stream = new FileStream(path, flags.ToFileMode(), flags.ToFileAccess(), flags.ToFileShare(), bufferSize: 1);
        }
        catch (FileNotFoundException ex)
        {
            throw new PosixException(PosixResult.ENOENT, ex);
        }
        catch (IOException ex) when (ex.HResult == unchecked((int)0x80070050)) // Mono ERROR_FILE_EXISTS
        {
            throw new PosixException(PosixResult.EEXIST, ex);
        }

        try
        {
            // The stream is still private. Preserve the existing status flags
            // and enable atomic append before publishing it to any callback.
            var fd = (int)stream.SafeFileHandle.DangerousGetHandle();
            var current = Syscall.fcntl(fd, FcntlCommand.F_GETFL);
            if (current < 0 || Syscall.fcntl(fd, FcntlCommand.F_SETFL, current | (int)PosixOpenFlags.Append) < 0)
            {
                throw new PosixException(Marshal.GetLastWin32Error());
            }

            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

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
    private static extern unsafe int Statx(SafeFileHandle fd, byte* path, int flags, uint mask, out StatxBuffer info);

    [DllImport("libc", EntryPoint = "statx", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, SetLastError = true)]
    private static extern int Statx(int fd, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags, uint mask, out StatxBuffer info);

    internal static PosixResult GetAttr(FileStream stream, out FuseFileStat stat)
        => GetAttr(stream.SafeFileHandle, string.Empty, out stat);

    internal static PosixResult GetAttr(string path, out FuseFileStat stat)
        => GetAttr(null, path, out stat);

    private static unsafe PosixResult GetAttr(SafeFileHandle? handle, string path, out FuseFileStat stat)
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
            // Mono.Posix fstat can silently wrap timestamps on 32-bit Linux.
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

    internal static FileStream OpenAppend(string path, PosixOpenFlags flags)
    {
        // A native O_APPEND descriptor and write() provide atomic append even
        // across separate handles and writers outside this FUSE mount. FileStream
        // writes may use pwrite(), whose interaction with O_APPEND differs by OS.
        flags &= PosixOpenFlags.AccessModes | PosixOpenFlags.Create | PosixOpenFlags.CreateNew | PosixOpenFlags.Truncate;
        flags |= PosixOpenFlags.Append | PosixOpenFlags.CloseOnExec;

        var fd = open(path, flags, (uint)(PosixFileMode.OwnerReadWrite | PosixFileMode.GroupReadWrite | PosixFileMode.OthersReadWrite));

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