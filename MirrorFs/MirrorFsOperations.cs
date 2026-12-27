using FuseDotNet;
using FuseDotNet.Extensions;
using LTRData.Extensions.Native.Memory;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace MirrorFs;

#if NET5_0_OR_GREATER
[SupportedOSPlatform("linux")]
[SupportedOSPlatform("freebsd")]
#endif
internal class MirrorFsOperations(string basePath) : IFuseOperations
{
    public string BasePath { get; } = basePath;

    private bool writebackCache;

    public string GetPath(ReadOnlyNativeMemory<byte> fileNamePtr)
        => Path.Join(BasePath, FuseHelper.GetString(fileNamePtr));

    public PosixResult Access(ReadOnlyNativeMemory<byte> fileNamePtr, PosixAccessMode mask)
    {
        var path = GetPath(fileNamePtr);

        var exists = File.Exists(path) || Directory.Exists(path);

        if (exists)
        {
            return PosixResult.Success;
        }
        else
        {
            return PosixResult.ENOENT;
        }
    }

    public PosixResult Create(ReadOnlyNativeMemory<byte> fileNamePtr, int mode, ref FuseFileInfo fileInfo) => Open(fileNamePtr, ref fileInfo);

    public void Dispose() { }

    public PosixResult Flush(ReadOnlyNativeMemory<byte> readOnlySpan, ref FuseFileInfo fileInfo) => PosixResult.ENOSYS;

    public PosixResult FSync(ReadOnlyNativeMemory<byte> fileNamePtr, bool datasync, ref FuseFileInfo fileInfo) => PosixResult.ENOSYS;

    public PosixResult FSyncDir(ReadOnlyNativeMemory<byte> fileNamePtr, bool datasync, ref FuseFileInfo fileInfo) => PosixResult.ENOSYS;

    public PosixResult GetAttr(ReadOnlyNativeMemory<byte> fileNamePtr, out FuseFileStat stat, ref FuseFileInfo fileInfo)
    {
        stat = default;
        if (fileInfo.Context is FileStream stream)
        {
            lock (stream)
            {
                var handle = stream.SafeFileHandle;
#if NETSTANDARD2_1
                return NativeMethods.GetAttr(handle, out stat);
#else
                stat.st_size = stream.Length;
                stat.st_birthtim = File.GetCreationTimeUtc(handle);
                stat.st_mtim = File.GetLastWriteTimeUtc(handle);
                stat.st_ctim = stat.st_mtim;
                stat.st_atim = File.GetLastAccessTimeUtc(handle);
                stat.st_mode = File.GetAttributes(handle).ToPosixFileMode();
                return PosixResult.Success;
#endif
            }
        }

        // OpenDir stores no handle. Only directory queries can use the path here.
        return fileInfo.Context is null && fileNamePtr.Length > 0 && Directory.Exists(GetPath(fileNamePtr))
            ? GetAttr(fileNamePtr, out stat)
            : PosixResult.ENOTSUP;
    }

    public PosixResult GetAttr(ReadOnlyNativeMemory<byte> fileNamePtr, out FuseFileStat stat)
    {
        var path = GetPath(fileNamePtr);

        if (File.Exists(path))
        {
            var info = new FileInfo(GetPath(fileNamePtr));
            stat = new()
            {
                st_size = info.Length,
                st_birthtim = info.CreationTimeUtc,
                st_mtim = info.LastWriteTimeUtc,
                st_ctim = info.LastWriteTimeUtc,
                st_atim = info.LastAccessTimeUtc,
                st_mode = info.Attributes.ToPosixFileMode()
            };
            return PosixResult.Success;
        }
        else if (Directory.Exists(path))
        {
            var info = new DirectoryInfo(GetPath(fileNamePtr));
            stat = new()
            {
                st_birthtim = info.CreationTimeUtc,
                st_mtim = info.LastWriteTimeUtc,
                st_ctim = info.LastWriteTimeUtc,
                st_atim = info.LastAccessTimeUtc,
                st_mode = info.Attributes.ToPosixFileMode()
            };
            return PosixResult.Success;
        }
        else
        {
            stat = default;
            return PosixResult.ENOENT;
        }
    }

    public void Init(ref FuseConnInfo fuse_conn_info, ref FuseConfig config)
        => writebackCache = fuse_conn_info.want.HasFlag(FuseCapabilities.WritebackCache);
    
    public PosixResult IoCtl(ReadOnlyNativeMemory<byte> readOnlySpan, int cmd, nint arg, ref FuseFileInfo fileInfo, FuseIoctlFlags flags, nint data) => PosixResult.ENOSYS;
    
    public PosixResult Link(ReadOnlyNativeMemory<byte> from, ReadOnlyNativeMemory<byte> to) => PosixResult.ENOSYS;

    public PosixResult MkDir(ReadOnlyNativeMemory<byte> fileNamePtr, PosixFileMode mode) => PosixResult.ENOSYS;

    public PosixResult Open(ReadOnlyNativeMemory<byte> fileNamePtr, ref FuseFileInfo fileInfo)
    {
        var path = GetPath(fileNamePtr);
        var access = fileInfo.flags.ToFileAccess();

        if (!writebackCache && fileInfo.flags.HasFlag(PosixOpenFlags.Append))
        {
            fileInfo.Context = NativeMethods.OpenAppend(path, fileInfo.flags);
        }
        else
        {
            // With writeback caching the kernel supplies append offsets and may
            // issue reads even for handles originally opened write-only.
            if (writebackCache && access == FileAccess.Write)
            {
                access = FileAccess.ReadWrite;
            }

            fileInfo.Context = File.Open(path,
                                        fileInfo.flags.ToFileMode(),
                                        access,
                                        fileInfo.flags.ToFileShare());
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
        if (fileInfo.Context is not Stream stream)
        {
            readLength = 0;
            return PosixResult.EBADF;
        }

        lock (stream)
        {
            stream.Position = position;
            readLength = stream.Read(buffer.Span);
        }

        return PosixResult.Success;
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
        if (fileInfo.Context is not Stream stream)
        {
            return PosixResult.Success;
        }

        try
        {
            stream.Close();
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
        if (fileInfo.Context is not Stream stream)
        {
            return PosixResult.EBADF;
        }

        lock (stream)
        {
            if (!stream.CanWrite)
            {
                return PosixResult.EBADF;
            }

            stream.SetLength(size);
        }

        return PosixResult.Success;
    }

    public PosixResult Truncate(ReadOnlyNativeMemory<byte> fileNamePtr, long size)
    {
        using var file = File.Open(GetPath(fileNamePtr),
                                   FileMode.Open,
                                   FileAccess.ReadWrite,
                                   FileShare.ReadWrite | FileShare.Delete);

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

    public unsafe PosixResult Write(ReadOnlyNativeMemory<byte> fileNamePtr, ReadOnlyNativeMemory<byte> buffer, long position, out int writtenLength, ref FuseFileInfo fileInfo)
    {
        if (fileInfo.Context is not Stream stream)
        {
            writtenLength = 0;
            return PosixResult.EBADF;
        }

        lock (stream)
        {
            if (!writebackCache && fileInfo.flags.HasFlag(PosixOpenFlags.Append) && stream is FileStream fileStream)
            {
                // The callback already supplies a stable native address. Pinning
                // the span prevents Mono from compiling even the writeback path.
                var result = NativeMethods.write(fileStream.SafeFileHandle, (byte*)buffer.Address, (nuint)buffer.Length);

                if (result < 0)
                {
                    writtenLength = 0;
                    return Marshal.GetLastWin32Error();
                }

                writtenLength = (int)result;
            }
            else
            {
                stream.Position = position;
                stream.Write(buffer.Span);
                writtenLength = buffer.Length;
            }
        }

        return PosixResult.Success;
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

        if (fileInfo.Context is not Stream stream)
        {
            return PosixResult.EBADF;
        }

        var newLength = checked(offset + length);
        if (newLength < stream.Length)
        {
            stream.SetLength(newLength);
        }

        return PosixResult.Success;
    }
}