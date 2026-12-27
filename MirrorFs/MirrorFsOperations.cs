using FuseDotNet;
using FuseDotNet.Extensions;
using LTRData.Extensions.Native.Memory;
using System.Runtime.Versioning;
#if NETSTANDARD2_1
using OpenFile = MirrorFs.NativeMethods.FileHandle;
#else
using OpenFile = System.IO.FileStream;
#endif

namespace MirrorFs;

#if NET5_0_OR_GREATER
[SupportedOSPlatform("linux")]
[SupportedOSPlatform("freebsd")]
#endif
internal class MirrorFsOperations(string basePath) : IFuseOperations
{
    public string BasePath { get; } = basePath;

    private const uint DefaultMode = (uint)(PosixFileMode.OwnerReadWrite | PosixFileMode.GroupReadWrite | PosixFileMode.OthersReadWrite);
    private const uint PermissionMask = (uint)(PosixFileMode.OwnerAll | PosixFileMode.GroupAll | PosixFileMode.OthersAll);

    private bool writebackCache;

    public string GetPath(ReadOnlyNativeMemory<byte> fileNamePtr)
        => Path.Join(BasePath, FuseHelper.GetString(fileNamePtr));

    public PosixResult Access(ReadOnlyNativeMemory<byte> fileNamePtr, PosixAccessMode mask)
    {
#if NETSTANDARD2_1
        // File.Exists can mistake a time32 overflow for a missing file on Mono.
        return GetAttr(fileNamePtr, out _);
#else
        var path = GetPath(fileNamePtr);
        return File.Exists(path) || Directory.Exists(path) ? PosixResult.Success : PosixResult.ENOENT;
#endif
    }

    public PosixResult Create(ReadOnlyNativeMemory<byte> fileNamePtr, int mode, ref FuseFileInfo fileInfo)
        => Open(fileNamePtr, fileInfo.flags | PosixOpenFlags.Create, (uint)mode & PermissionMask, ref fileInfo);

    public void Dispose() { }

    public PosixResult Flush(ReadOnlyNativeMemory<byte> readOnlySpan, ref FuseFileInfo fileInfo) => PosixResult.ENOSYS;

    public PosixResult FSync(ReadOnlyNativeMemory<byte> fileNamePtr, bool datasync, ref FuseFileInfo fileInfo) => PosixResult.ENOSYS;

    public PosixResult FSyncDir(ReadOnlyNativeMemory<byte> fileNamePtr, bool datasync, ref FuseFileInfo fileInfo) => PosixResult.ENOSYS;

    public PosixResult GetAttr(ReadOnlyNativeMemory<byte> fileNamePtr, out FuseFileStat stat, ref FuseFileInfo fileInfo)
    {
        if (fileInfo.Context is OpenFile file)
        {
            lock (file)
            {
                return NativeMethods.GetAttr(file, out stat);
            }
        }

        // OpenDir stores no handle. Only directory queries can use the path here.
        stat = default;
        return fileInfo.Context is null && fileNamePtr.Length > 0 && Directory.Exists(GetPath(fileNamePtr))
            ? GetAttr(fileNamePtr, out stat)
            : PosixResult.ENOTSUP;
    }

    public PosixResult GetAttr(ReadOnlyNativeMemory<byte> fileNamePtr, out FuseFileStat stat)
        => NativeMethods.GetAttr(GetPath(fileNamePtr), out stat);

    public void Init(ref FuseConnInfo fuse_conn_info, ref FuseConfig config)
        => writebackCache = fuse_conn_info.want.HasFlag(FuseCapabilities.WritebackCache);
    
    public PosixResult IoCtl(ReadOnlyNativeMemory<byte> readOnlySpan, int cmd, nint arg, ref FuseFileInfo fileInfo, FuseIoctlFlags flags, nint data) => PosixResult.ENOSYS;
    
    public PosixResult Link(ReadOnlyNativeMemory<byte> from, ReadOnlyNativeMemory<byte> to) => PosixResult.ENOSYS;

    public PosixResult MkDir(ReadOnlyNativeMemory<byte> fileNamePtr, PosixFileMode mode) => PosixResult.ENOSYS;

    public PosixResult Open(ReadOnlyNativeMemory<byte> fileNamePtr, ref FuseFileInfo fileInfo)
        => Open(fileNamePtr, fileInfo.flags, DefaultMode, ref fileInfo);

    private PosixResult Open(ReadOnlyNativeMemory<byte> fileNamePtr, PosixOpenFlags flags, uint mode, ref FuseFileInfo fileInfo)
    {
        if (writebackCache)
        {
            // The kernel supplies append offsets and may read a write-only handle.
            // Linux pwrite also appends if O_APPEND is left on the descriptor.
            flags &= ~PosixOpenFlags.Append;
            if ((flags & PosixOpenFlags.AccessModes) == PosixOpenFlags.Write)
            {
                flags = (flags & ~PosixOpenFlags.AccessModes) | PosixOpenFlags.ReadWrite;
            }
        }

        var file = NativeMethods.Open(GetPath(fileNamePtr), flags, mode);
        try
        {
            fileInfo.Context = file;
        }
        catch
        {
            file.Dispose();
            throw;
        }

        return PosixResult.Success;
    }

    public PosixResult OpenDir(ReadOnlyNativeMemory<byte> fileNamePtr, ref FuseFileInfo fileInfo)
    {
        if (Directory.Exists(GetPath(fileNamePtr)))
        {
            return PosixResult.Success;
        }
        else
        {
            return PosixResult.ENOENT;
        }
    }

    public PosixResult Read(ReadOnlyNativeMemory<byte> fileNamePtr, NativeMemory<byte> buffer, long position, out int readLength, ref FuseFileInfo fileInfo)
    {
        if (fileInfo.Context is not OpenFile file)
        {
            readLength = 0;
            return PosixResult.EBADF;
        }

        return NativeMethods.ReadAt(file, buffer, position, out readLength);
    }

    public PosixResult ReadDir(ReadOnlyNativeMemory<byte> fileNamePtr, out IEnumerable<FuseDirEntry> entries, ref FuseFileInfo fileInfo, long offset, FuseReadDirFlags flags)
    {
        var path = GetPath(fileNamePtr);

        var files = Directory.EnumerateFiles(path)
            .Select(entry => new FuseDirEntry(Path.GetFileName(entry), 0, 0, new() { st_mode = PosixFileMode.Regular }));

        var dirs = Directory.EnumerateDirectories(path)
            .Select(entry => new FuseDirEntry(Path.GetFileName(entry), 0, 0, new() { st_mode = PosixFileMode.Directory }));

        entries = FuseHelper.DotEntries.Concat(files).Concat(dirs);

        return PosixResult.Success;
    }

    public PosixResult ReadLink(ReadOnlyNativeMemory<byte> fileNamePtr, NativeMemory<byte> target) => PosixResult.ENOSYS;

    public PosixResult Release(ReadOnlyNativeMemory<byte> fileNamePtr, ref FuseFileInfo fileInfo)
    {
        if (fileInfo.Context is not OpenFile file)
        {
            return PosixResult.Success;
        }

        try
        {
            file.Close();
        }
        finally
        {
            fileInfo.Context = null;
        }

        return PosixResult.Success;
    }

    public PosixResult ReleaseDir(ReadOnlyNativeMemory<byte> fileNamePtr, ref FuseFileInfo fileInfo) => PosixResult.Success;

    public PosixResult Rename(ReadOnlyNativeMemory<byte> from, ReadOnlyNativeMemory<byte> to, FuseRenameFlags flags)
    {
        if (flags != FuseRenameFlags.None)
        {
            return PosixResult.EINVAL;
        }

        File.Move(GetPath(from), GetPath(to));
        return PosixResult.Success;
    }

    public PosixResult RmDir(ReadOnlyNativeMemory<byte> fileNamePtr)
    {
        Directory.Delete(GetPath(fileNamePtr));
        return PosixResult.Success;
    }

    public PosixResult StatFs(ReadOnlyNativeMemory<byte> fileNamePtr, out FuseVfsStat statvfs)
    {
        statvfs = new()
        {
            f_bsize = 512,
            f_bfree = 1,
            f_bavail = 1,
        };

        return PosixResult.Success;
    }

    public PosixResult SymLink(ReadOnlyNativeMemory<byte> from, ReadOnlyNativeMemory<byte> to) => PosixResult.ENOSYS;

    public PosixResult Truncate(ReadOnlyNativeMemory<byte> fileNamePtr, long size, ref FuseFileInfo fileInfo)
    {
        if (fileInfo.Context is not OpenFile file)
        {
            return PosixResult.EBADF;
        }

        lock (file)
        {
            if (!file.CanWrite)
            {
                return PosixResult.EBADF;
            }

            file.SetLength(size);
        }

        return PosixResult.Success;
    }

    public PosixResult Truncate(ReadOnlyNativeMemory<byte> fileNamePtr, long size)
    {
        using var file = NativeMethods.Open(GetPath(fileNamePtr), PosixOpenFlags.ReadWrite, DefaultMode);

        file.SetLength(size);

        return PosixResult.Success;
    }

    public PosixResult Unlink(ReadOnlyNativeMemory<byte> fileNamePtr)
    {
        File.Delete(GetPath(fileNamePtr));
        return PosixResult.Success;
    }

    public PosixResult UTime(ReadOnlyNativeMemory<byte> fileNamePtr, TimeSpec atime, TimeSpec mtime, ref FuseFileInfo fileInfo)
    {
#if NET7_0_OR_GREATER
        if (fileInfo.Context is not FileStream stream)
        {
            return PosixResult.EBADF;
        }

        lock (stream)
        {
            var now = DateTime.UtcNow;
            if (!atime.IsOmit)
            {
                File.SetLastAccessTimeUtc(stream.SafeFileHandle, atime.IsPseudoNow ? now : atime.ToDateTime().UtcDateTime);
            }

            if (!mtime.IsOmit)
            {
                File.SetLastWriteTimeUtc(stream.SafeFileHandle, mtime.IsPseudoNow ? now : mtime.ToDateTime().UtcDateTime);
            }
        }

        return PosixResult.Success;
#else
        return PosixResult.ENOTSUP;
#endif
    }

    public PosixResult UTime(ReadOnlyNativeMemory<byte> fileNamePtr, TimeSpec atime, TimeSpec mtime)
    {
        var path = GetPath(fileNamePtr);
        var now = DateTime.UtcNow;

        if (!atime.IsOmit)
        {
            File.SetLastAccessTimeUtc(path, atime.IsPseudoNow ? now : atime.ToDateTime().UtcDateTime);
        }

        if (!mtime.IsOmit)
        {
            File.SetLastWriteTimeUtc(path, mtime.IsPseudoNow ? now : mtime.ToDateTime().UtcDateTime);
        }

        return PosixResult.Success;
    }

    public PosixResult Write(ReadOnlyNativeMemory<byte> fileNamePtr, ReadOnlyNativeMemory<byte> buffer, long position, out int writtenLength, ref FuseFileInfo fileInfo)
    {
        if (fileInfo.Context is not OpenFile file)
        {
            writtenLength = 0;
            return PosixResult.EBADF;
        }

        var append = !writebackCache && fileInfo.flags.HasFlag(PosixOpenFlags.Append);
        return NativeMethods.WriteAt(file, buffer, position, append, out writtenLength);
    }

    public PosixResult ChMod(NativeMemory<byte> fileNamePtr, PosixFileMode mode, ref FuseFileInfo fileInfo)
    {
#if NET7_0_OR_GREATER
        if (fileInfo.Context is not FileStream stream)
        {
            return PosixResult.EBADF;
        }

        lock (stream)
        {
            File.SetUnixFileMode(stream.SafeFileHandle, (UnixFileMode)mode);
        }

        return PosixResult.Success;
#else
        return PosixResult.ENOTSUP;
#endif
    }

    public PosixResult ChMod(NativeMemory<byte> fileNamePtr, PosixFileMode mode)
    {
#if NET7_0_OR_GREATER
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(GetPath(fileNamePtr), (UnixFileMode)mode);
        }

        return PosixResult.Success;
#else
        return PosixResult.ENOTSUP;
#endif
    }

    public PosixResult ChOwn(NativeMemory<byte> fileNamePtr, int uid, int gid, ref FuseFileInfo fileInfo)
        => PosixResult.ENOSYS;

    public PosixResult ChOwn(NativeMemory<byte> fileNamePtr, int uid, int gid) => PosixResult.ENOSYS;

    public PosixResult FAllocate(NativeMemory<byte> fileNamePtr, FuseAllocateMode mode, long offset, long length, ref FuseFileInfo fileInfo)
    {
        if (mode != 0)
        {
            return PosixResult.ENOSYS;
        }

        if (fileInfo.Context is not OpenFile file)
        {
            return PosixResult.EBADF;
        }

#if NETSTANDARD2_1
        return NativeMethods.Allocate(file, offset, length);
#else
        var newLength = checked(offset + length);
        if (newLength < file.Length)
        {
            file.SetLength(newLength);
        }

        return PosixResult.Success;
#endif
    }
}