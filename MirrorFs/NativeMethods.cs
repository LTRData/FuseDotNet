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

    internal static PosixResult GetAttr(SafeFileHandle handle, out FuseFileStat stat)
    {
        stat = default;
        var acquired = false;
        try
        {
            handle.DangerousAddRef(ref acquired);
            if (Syscall.fstat((int)handle.DangerousGetHandle(), out var info) < 0)
            {
                return Marshal.GetLastWin32Error();
            }

            // Match Mono's FileAttributes and MirrorFs's path-based stat.
            var attributes = (info.st_mode & FilePermissions.S_IWUSR) != 0 ? FileAttributes.Normal : FileAttributes.ReadOnly;
            stat.st_mode = attributes.ToPosixFileMode();
            stat.st_size = info.st_size;
            stat.st_atim = new(info.st_atime, (nint)info.st_atime_nsec);
            stat.st_mtim = new(info.st_mtime, (nint)info.st_mtime_nsec);
            stat.st_ctim = stat.st_mtim;
            return PosixResult.Success;
        }
        finally
        {
            if (acquired)
            {
                handle.DangerousRelease();
            }
        }
    }
#else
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