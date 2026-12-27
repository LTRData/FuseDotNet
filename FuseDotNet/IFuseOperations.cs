using LTRData.Extensions.Native.Memory;
using System;
using System.Collections.Generic;

namespace FuseDotNet;

/// <summary>High-level FUSE 3 callbacks. Return a POSIX error for unsupported operations.</summary>
/// <remarks>
/// Callbacks may run concurrently. Paths, buffers and references are borrowed until return only.
/// </remarks>
public interface IFuseOperations : IDisposable
{
    PosixResult OpenDir(ReadOnlyNativeMemory<byte> fileNamePtr, ref FuseFileInfo fileInfo);
    PosixResult GetAttr(ReadOnlyNativeMemory<byte> fileNamePtr, out FuseFileStat stat, ref FuseFileInfo fileInfo);        
    PosixResult Read(ReadOnlyNativeMemory<byte> fileNamePtr, NativeMemory<byte> buffer, long position, out int readLength, ref FuseFileInfo fileInfo);        
    PosixResult ReadDir(ReadOnlyNativeMemory<byte> fileNamePtr, out IEnumerable<FuseDirEntry> entries, ref FuseFileInfo fileInfo, long offset, FuseReadDirFlags flags);
    PosixResult Open(ReadOnlyNativeMemory<byte> fileNamePtr, ref FuseFileInfo fileInfo);

    /// <summary>Initializes the filesystem with libfuse defaults and command-line settings.
    /// Modify only the requested fields and do not retain either reference.</summary>
    void Init(ref FuseConnInfo fuse_conn_info, ref FuseConfig config);

    PosixResult Access(ReadOnlyNativeMemory<byte> fileNamePtr, PosixAccessMode mask);
    PosixResult StatFs(ReadOnlyNativeMemory<byte> fileNamePtr, out FuseVfsStat statvfs);
    PosixResult FSyncDir(ReadOnlyNativeMemory<byte> fileNamePtr, bool datasync, ref FuseFileInfo fileInfo);
    PosixResult ReadLink(ReadOnlyNativeMemory<byte> fileNamePtr, NativeMemory<byte> target);
    PosixResult ReleaseDir(ReadOnlyNativeMemory<byte> fileNamePtr, ref FuseFileInfo fileInfo);
    PosixResult Link(ReadOnlyNativeMemory<byte> from, ReadOnlyNativeMemory<byte> to);
    PosixResult MkDir(ReadOnlyNativeMemory<byte> fileNamePtr, PosixFileMode mode);
    PosixResult Release(ReadOnlyNativeMemory<byte> fileNamePtr, ref FuseFileInfo fileInfo);
    PosixResult RmDir(ReadOnlyNativeMemory<byte> fileNamePtr);
    PosixResult FSync(ReadOnlyNativeMemory<byte> fileNamePtr, bool datasync, ref FuseFileInfo fileInfo);
    PosixResult Unlink(ReadOnlyNativeMemory<byte> fileNamePtr);
    PosixResult Write(ReadOnlyNativeMemory<byte> fileNamePtr, ReadOnlyNativeMemory<byte> buffer, long position, out int writtenLength, ref FuseFileInfo fileInfo);
    PosixResult SymLink(ReadOnlyNativeMemory<byte> from, ReadOnlyNativeMemory<byte> to);
    PosixResult Flush(ReadOnlyNativeMemory<byte> fileNamePtr, ref FuseFileInfo fileInfo);

    /// <summary>Rename normally for None. NoReplace must preserve any existing destination.
    /// Exchange must atomically swap two existing entries. If unsupported, fail before modifying either entry.</summary>
    PosixResult Rename(ReadOnlyNativeMemory<byte> from, ReadOnlyNativeMemory<byte> to, FuseRenameFlags flags);

    PosixResult Truncate(ReadOnlyNativeMemory<byte> fileNamePtr, long size);
    PosixResult UTime(ReadOnlyNativeMemory<byte> fileNamePtr, TimeSpec atime, TimeSpec mtime, ref FuseFileInfo fileInfo);
    PosixResult Create(ReadOnlyNativeMemory<byte> fileNamePtr, int mode, ref FuseFileInfo fileInfo);
    PosixResult IoCtl(ReadOnlyNativeMemory<byte> fileNamePtr, int cmd, nint arg, ref FuseFileInfo fileInfo, FuseIoctlFlags flags, nint data);
    PosixResult ChMod(NativeMemory<byte> fileNamePtr, PosixFileMode mode);
    PosixResult ChOwn(NativeMemory<byte> fileNamePtr, int uid, int gid);
    PosixResult FAllocate(NativeMemory<byte> fileNamePtr, FuseAllocateMode mode, long offset, long length, ref FuseFileInfo fileInfo);
}