using FuseDotNet.Extensions;
using FuseDotNet.Logging;
using FuseDotNet.Native;
using System;
using System.Buffers;
using System.Runtime.Versioning;
using System.Text;

#pragma warning disable IDE0079 // Remove unnecessary suppression
#pragma warning disable IDE0060 // Remove unused parameter
#pragma warning disable IDE1006 // Naming Styles

namespace FuseDotNet;

/// <summary>
/// The fuse operation proxy.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="FuseOperationProxy"/> class.
/// </remarks>
/// <param name="operations">
/// A <see cref="IFuseOperations"/> that contains the custom implementation of the driver.
/// </param>
/// <param name="getContext">Reads the calling thread's context from the library running this mount.</param>
/// <param name="logger">
/// A <see cref="ILogger"/> that handle all logging.
/// </param>
#if NET5_0_OR_GREATER
[SupportedOSPlatform("linux")]
[SupportedOSPlatform("freebsd")]
#endif
internal sealed class FuseOperationProxy(IFuseOperations operations, ILogger logger, Func<nint>? getContext)
{
    private readonly IFuseOperations operations = operations;

    private readonly ILogger logger = logger;

    internal int readlink(nint path, nint target, nint size)
    {
        try
        {
            using var request = new RequestScope(getContext);
            var result = operations.ReadLink(FuseHelper.SpanFromIntPtr(path), new(target, (int)size));
            return -result;
        }
        catch (Exception ex)
        {
            logger.Error($"readlink(): {ex}");
            return -ex.ToPosixResult();
        }
    }

    internal int link(nint path, nint target)
    {
        try
        {
            using var request = new RequestScope(getContext);
            var result = operations.Link(from: FuseHelper.SpanFromIntPtr(path), to: FuseHelper.SpanFromIntPtr(target));
            return -result;
        }
        catch (Exception ex)
        {
            logger.Error($"link(): {ex}");
            return -ex.ToPosixResult();
        }
    }

    internal int mkdir(nint path, PosixFileMode mode)
    {
        try
        {
            using var request = new RequestScope(getContext);
            var result = operations.MkDir(FuseHelper.SpanFromIntPtr(path), mode);
            return -result;
        }
        catch (Exception ex)
        {
            logger.Error($"mkdir(): {ex}");
            return -ex.ToPosixResult();
        }
    }

    internal unsafe int chmod(nint path, PosixFileMode mode, nint fileInfo)
    {
        try
        {
            using var request = new RequestScope(getContext);
            FuseFileInfo scratch;
            using var info = new FileInfoView(fileInfo, &scratch);
            var name = FuseHelper.SpanFromIntPtr(path);
            var result = fileInfo == 0
                ? operations.ChMod(name, mode)
                : operations.ChMod(name, mode, ref info.Required);
            return -result;
        }
        catch (Exception ex)
        {
            logger.Error($"chmod(): {ex}");
            return -ex.ToPosixResult();
        }
    }

    internal unsafe int chown(nint path, int uid, int gid, nint fileInfo)
    {
        try
        {
            using var request = new RequestScope(getContext);
            FuseFileInfo scratch;
            using var info = new FileInfoView(fileInfo, &scratch);
            var name = FuseHelper.SpanFromIntPtr(path);
            var result = fileInfo == 0
                ? operations.ChOwn(name, uid, gid)
                : operations.ChOwn(name, uid, gid, ref info.Required);
            return -result;
        }
        catch (Exception ex)
        {
            logger.Error($"chown(): {ex}");
            return -ex.ToPosixResult();
        }
    }

    internal unsafe int flush(nint path, nint fileInfo)
    {
        try
        {
            using var request = new RequestScope(getContext);
            FuseFileInfo scratch;
            using var info = new FileInfoView(fileInfo, &scratch);
            var result = operations.Flush(FuseHelper.SpanFromIntPtr(path), ref info.Required);
            return -result;
        }
        catch (Exception ex)
        {
            logger.Error($"flush(): {ex}");
            return -ex.ToPosixResult();
        }
    }

    internal unsafe int write(nint path, nint buffer, nint size, long position, nint fileInfo)
    {
        try
        {
            FuseFileInfo scratch;
            using var info = new FileInfoView(fileInfo, &scratch);
            // libfuse cannot identify the original caller for a delayed page-cache write.
            var writePage = (info.Required.RawOptions & (uint)FuseFileInfoOptions.write_page) != 0;
            using var request = new RequestScope(writePage ? null : getContext);
            var result = operations.Write(FuseHelper.SpanFromIntPtr(path), new(buffer, (int)size), position, out var writtenLength, ref info.Required);
            if (result == PosixResult.Success)
            {
                return writtenLength;
            }

            return -result;
        }
        catch (Exception ex)
        {
            logger.Error($"write(): {ex}");
            return -ex.ToPosixResult();
        }
    }

    internal int unlink(nint path)
    {
        try
        {
            using var request = new RequestScope(getContext);
            var result = operations.Unlink(FuseHelper.SpanFromIntPtr(path));
            return -result;
        }
        catch (Exception ex)
        {
            logger.Error($"unlink(): {ex}");
            return -ex.ToPosixResult();
        }
    }

    internal unsafe int ioctl(nint path, int cmd, nint arg, nint fileInfo, FuseIoctlFlags flags, nint data)
    {
        try
        {
            using var request = new RequestScope(getContext);
            FuseFileInfo scratch;
            using var info = new FileInfoView(fileInfo, &scratch);
            var result = operations.IoCtl(FuseHelper.SpanFromIntPtr(path), cmd, arg, ref info.Required, flags, data);
            return -result;
        }
        catch (Exception ex)
        {
            logger.Error($"open(): {ex}");
            return -ex.ToPosixResult();
        }
    }

    internal unsafe int utimens(nint path, nint timespec, nint fileInfo)
    {
        try
        {
            using var request = new RequestScope(getContext);
            FuseFileInfo scratch;
            using var info = new FileInfoView(fileInfo, &scratch);
            TimeSpec atime;
            TimeSpec mtime;
            if (sizeof(nint) == 4 && FuseFileStat.UsesTime32)
            {
                var times = (TimeSpec32*)timespec;
                atime = times[0].ToTimeSpec();
                mtime = times[1].ToTimeSpec();
            }
            else
            {
                var times = (TimeSpec*)timespec;
                atime = times[0];
                mtime = times[1];
            }

            var name = FuseHelper.SpanFromIntPtr(path);
            var result = fileInfo == 0
                ? operations.UTime(name, atime, mtime)
                : operations.UTime(name, atime, mtime, ref info.Required);
            return -result;
        }
        catch (Exception ex)
        {
            logger.Error($"utimens(): {ex}");
            return -ex.ToPosixResult();
        }
    }

    internal unsafe int create(nint path, int mode, nint fileInfo)
    {
        try
        {
            using var request = new RequestScope(getContext);
            FuseFileInfo scratch;
            using var info = new FileInfoView(fileInfo, &scratch);
            var result = operations.Create(FuseHelper.SpanFromIntPtr(path), mode, ref info.Required);
            return -result;
        }
        catch (Exception ex)
        {
            logger.Error($"create(): {ex}");
            return -ex.ToPosixResult();
        }
    }

    internal int symlink(nint path, nint target)
    {
        try
        {
            using var request = new RequestScope(getContext);
            var result = operations.SymLink(FuseHelper.SpanFromIntPtr(path), FuseHelper.SpanFromIntPtr(target));
            return -result;
        }
        catch (Exception ex)
        {
            logger.Error($"symlink(): {ex}");
            return -ex.ToPosixResult();
        }
    }

    internal int rename(nint path, nint target, FuseRenameFlags flags)
    {
        try
        {
            using var request = new RequestScope(getContext);
            if (flags is not (FuseRenameFlags.None or FuseRenameFlags.NoReplace or FuseRenameFlags.Exchange))
            {
                return -PosixResult.EINVAL;
            }

            return -operations.Rename(FuseHelper.SpanFromIntPtr(path), FuseHelper.SpanFromIntPtr(target), flags);
        }
        catch (Exception ex)
        {
            logger.Error($"rename(): {ex}");
            return -ex.ToPosixResult();
        }
    }

    internal int rmdir(nint path)
    {
        try
        {
            using var request = new RequestScope(getContext);
            var result = operations.RmDir(FuseHelper.SpanFromIntPtr(path));
            return -result;
        }
        catch (Exception ex)
        {
            logger.Error($"rmdir(): {ex}");
            return -ex.ToPosixResult();
        }
    }

    internal unsafe int truncate(nint path, long size, nint fileInfo)
    {
        try
        {
            using var request = new RequestScope(getContext);
            FuseFileInfo scratch;
            using var info = new FileInfoView(fileInfo, &scratch);
            var name = FuseHelper.SpanFromIntPtr(path);
            var result = fileInfo == 0
                ? operations.Truncate(name, size)
                : operations.Truncate(name, size, ref info.Required);
            return -result;
        }
        catch (Exception ex)
        {
            logger.Error($"truncate(): {ex}");
            return -ex.ToPosixResult();
        }
    }

    internal unsafe int open(nint path, nint fileInfo)
    {
        try
        {
            using var request = new RequestScope(getContext);
            FuseFileInfo scratch;
            using var info = new FileInfoView(fileInfo, &scratch);
            var result = operations.Open(FuseHelper.SpanFromIntPtr(path), ref info.Required);
            return -result;
        }
        catch (Exception ex)
        {
            logger.Error($"open(): {ex}");
            return -ex.ToPosixResult();
        }
    }

    internal unsafe int opendir(nint path, nint fileInfo)
    {
        try
        {
            using var request = new RequestScope(getContext);
            FuseFileInfo scratch;
            using var info = new FileInfoView(fileInfo, &scratch);
            var result = operations.OpenDir(FuseHelper.SpanFromIntPtr(path), ref info.Required);
            return -result;
        }
        catch (Exception ex)
        {
            logger.Error($"opendir(): {ex}");
            return -ex.ToPosixResult();
        }
    }

    internal unsafe int fsync(nint path, int datasync, nint fileInfo)
    {
        try
        {
            using var request = new RequestScope(getContext);
            FuseFileInfo scratch;
            using var info = new FileInfoView(fileInfo, &scratch);
            var result = operations.FSync(FuseHelper.SpanFromIntPtr(path), datasync != 0, ref info.Required);
            return -result;
        }
        catch (Exception ex)
        {
            logger.Error($"fsync(): {ex}");
            return -ex.ToPosixResult();
        }
    }

    internal unsafe int release(nint path, nint fileInfo)
    {
        try
        {
            using var request = new RequestScope(getContext);
            FuseFileInfo scratch;
            using var info = new FileInfoView(fileInfo, &scratch);
            var result = operations.Release(FuseHelper.SpanFromIntPtr(path), ref info.Required);
            return -result;
        }
        catch (Exception ex)
        {
            logger.Error($"release(): {ex}");
            return -ex.ToPosixResult();
        }
    }

    internal unsafe int releasedir(nint path, nint fileInfo)
    {
        try
        {
            using var request = new RequestScope(getContext);
            FuseFileInfo scratch;
            using var info = new FileInfoView(fileInfo, &scratch);
            var result = operations.ReleaseDir(FuseHelper.SpanFromIntPtr(path), ref info.Required);
            return -result;
        }
        catch (Exception ex)
        {
            logger.Error($"releasedir(): {ex}");
            return -ex.ToPosixResult();
        }
    }

    internal unsafe nint init(ref FuseConnInfo fuse_conn_info, nint config)
    {
        try
        {
            using var request = new RequestScope(null);
            if (config == 0)
            {
                throw new ArgumentException("Missing FUSE configuration", nameof(config));
            }

            operations.Init(ref fuse_conn_info, ref *(FuseConfig*)config);
            return 0;
        }
        catch (Exception ex)
        {
            logger.Error($"init(): {ex}");
            return 0;
        }
    }

    internal int access(nint path, PosixAccessMode mask)
    {
        try
        {
            using var request = new RequestScope(getContext);
            var result = operations.Access(FuseHelper.SpanFromIntPtr(path), mask);
            return -result;
        }
        catch (Exception ex)
        {
            logger.Error($"access(): {ex}");
            return -ex.ToPosixResult();
        }
    }

    internal unsafe int fallocate(nint path, FuseAllocateMode mode, long offset, long length, nint fileInfo)
    {
        try
        {
            using var request = new RequestScope(getContext);
            FuseFileInfo scratch;
            using var info = new FileInfoView(fileInfo, &scratch);
            var result = operations.FAllocate(FuseHelper.SpanFromIntPtr(path), mode, offset, length, ref info.Required);
            return -result;
        }
        catch (Exception ex)
        {
            logger.Error($"access(): {ex}");
            return -ex.ToPosixResult();
        }
    }

    internal void destroy(nint context)
    {
        try
        {
            using var request = new RequestScope(null);
            operations.Dispose();
        }
        catch (Exception ex)
        {
            logger.Error($"destroy(): {ex}");
        }
    }

    internal unsafe int fsyncdir(nint path, int datasync, nint fileInfo)
    {
        try
        {
            using var request = new RequestScope(getContext);
            FuseFileInfo scratch;
            using var info = new FileInfoView(fileInfo, &scratch);
            var result = operations.FSyncDir(FuseHelper.SpanFromIntPtr(path), datasync != 0, ref info.Required);
            return -result;
        }
        catch (Exception ex)
        {
            logger.Error($"fsyncdir(): {ex}");
            return -ex.ToPosixResult();
        }
    }

    internal int statfs(nint path, nint statptr)
    {
        try
        {
            using var request = new RequestScope(getContext);
            var result = operations.StatFs(FuseHelper.SpanFromIntPtr(path), out var statvfs);
            statvfs.MarshalToNative(statptr);
            return -result;
        }
        catch (Exception ex)
        {
            logger.Error($"statfs(): {ex}");
            return -ex.ToPosixResult();
        }
    }

    internal unsafe int getattr(nint path, nint statptr, nint fileInfo)
    {
        try
        {
            using var request = new RequestScope(getContext);
            FuseFileInfo scratch;
            using var info = new FileInfoView(fileInfo, &scratch);
            var name = FuseHelper.SpanFromIntPtr(path);
            var result = fileInfo == 0
                ? operations.GetAttr(name, out var stat)
                : operations.GetAttr(name, out stat, ref info.Required);
            if (result == PosixResult.Success)
            {
                stat.MarshalToNative(statptr);
            }

            return -result;
        }
        catch (Exception ex)
        {
            logger.Error($"getattr(): {ex}");
            return -ex.ToPosixResult();
        }
    }

    internal unsafe int readdir(nint path, nint buf, nint fuse_fill_dir_t, long offset, nint fileInfo, FuseReadDirFlags flags)
    {
        try
        {
            using var request = new RequestScope(getContext);
            FuseFileInfo scratch;
            using var info = new FileInfoView(fileInfo, &scratch);
            var pathPtr = FuseHelper.SpanFromIntPtr(path);

            var result = operations.ReadDir(pathPtr, out var entries, ref info.Required, offset, flags);

            if (result != PosixResult.Success)
            {
                return -result;
            }

            var fuse_fill_dir = (delegate* unmanaged[Cdecl]<nint, in byte, void*, long, FuseFillDirFlags, int>)fuse_fill_dir_t;

            if (logger.DebugEnabled)
            {
                var pathstr = FuseHelper.GetString(pathPtr);

                logger.Debug($"Filling files for directory '{pathstr}'");
            }

            var stat = stackalloc byte[FuseFileStat.NativeStructSize];

            var name = ArrayPool<byte>.Shared.Rent(512);

            try
            {
                foreach (var file in entries)
                {
                    if (logger.DebugEnabled)
                    {
                        logger.Debug($"Directory entry: {file}");
                    }

                    file.Stat.MarshalToNative((nint)stat);

                    var length = Encoding.UTF8.GetByteCount(file.Name) + 1;  // Extra byte for null terminator

                    if (name.Length < length)
                    {
                        ArrayPool<byte>.Shared.Return(name);
                        name = null;
                        name = ArrayPool<byte>.Shared.Rent(length);
                    }

                    length = Encoding.UTF8.GetBytes(file.Name, 0, file.Name.Length, name, 0);
                    
                    name[length] = 0; // Add null terminator

                    var fill_result = fuse_fill_dir(buf, name[0], stat, file.Offset, file.Flags);

                    if (fill_result != 0)
                    {
                        break;
                    }
                }
            }
            finally
            {
                if (name is not null)
                {
                    ArrayPool<byte>.Shared.Return(name);
                }
            }

            if (logger.DebugEnabled)
            {
                logger.Debug($"Finished filling files for directory");
            }

            return 0;
        }
        catch (Exception ex)
        {
            logger.Error($"readdir(): {ex}");
            return -ex.ToPosixResult();
        }
    }

    internal unsafe int read(nint path, nint buffer, nint size, long position, nint fileInfo)
    {
        try
        {
            using var request = new RequestScope(getContext);
            FuseFileInfo scratch;
            using var info = new FileInfoView(fileInfo, &scratch);
            var result = operations.Read(FuseHelper.SpanFromIntPtr(path), new(buffer, (int)size), position, out var readLength, ref info.Required);
            if (result == PosixResult.Success)
            {
                return readLength;
            }

            return -result;
        }
        catch (Exception ex)
        {
            logger.Error($"read(): {ex}");
            return -ex.ToPosixResult();
        }
    }
}