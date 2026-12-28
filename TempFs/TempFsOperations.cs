using FuseDotNet;
using FuseDotNet.Extensions;
using LTRData.Extensions.Native.Memory;
using System;
using System.Collections.Generic;
using System.Runtime.Versioning;

namespace TempFs;

#if NET5_0_OR_GREATER
[SupportedOSPlatform("linux")]
[SupportedOSPlatform("freebsd")]
#endif
internal class TempFsOperations : IFuseOperations
{
    public PosixResult GetAttr(ReadOnlyNativeMemory<byte> fileNamePtr, out FuseFileStat stat, ref FuseFileInfo fileInfo)
        => GetAttr(fileNamePtr, out stat);

    public PosixResult GetAttr(ReadOnlyNativeMemory<byte> fileNamePtr, out FuseFileStat stat)
    {
        var fileName = FuseHelper.GetString(fileNamePtr);

        Console.WriteLine($"Getting attributes for file '{fileName}'");

        stat = default;

        if (fileName == "/")
        {
            stat.st_mode = fileModeDirs;
            stat.st_nlink = 2;
            stat.st_atim =
                stat.st_mtim =
                stat.st_ctim =
                stat.st_birthtim = TimeSpec.Now();
        }
        else
        {
            stat.st_mode = fileModeReg;
            stat.st_nlink = 1;
            stat.st_size = FileContents.LongLength;
            stat.st_atim =
                stat.st_mtim =
                stat.st_ctim =
                stat.st_birthtim = TimeSpec.Now();
        }

        return PosixResult.Success;
    }

    private static readonly byte[] FileContents = "Hello world!\n"u8.ToArray();

    private readonly PosixFileMode fileModeDirs = PosixFileMode.Directory
        | PosixFileMode.OwnerAll
        | PosixFileMode.GroupReadExecute
        | PosixFileMode.OthersReadExecute;
    
    private readonly PosixFileMode fileModeReg = PosixFileMode.Regular
        | PosixFileMode.OwnerRead
        | PosixFileMode.OwnerWrite
        | PosixFileMode.GroupRead
        | PosixFileMode.OthersRead;

    public PosixResult OpenDir(ReadOnlyNativeMemory<byte> fileNamePtr, ref FuseFileInfo fileInfo)
    {
        var fileName = FuseHelper.GetString(fileNamePtr);

        Console.WriteLine($"Opening directory '{fileName}'");

        return PosixResult.Success;
    }

    public PosixResult Read(ReadOnlyNativeMemory<byte> fileNamePtr, NativeMemory<byte> buffer, long position, out int readLength, ref FuseFileInfo fileInfo)
    {
        var fileName = FuseHelper.GetString(fileNamePtr);

        Console.WriteLine($"Reading file '{fileName}', {buffer.Length} bytes from position {position}");

        FileContents.CopyTo(buffer.Span);
        
        readLength = FileContents.Length;

        return PosixResult.Success;
    }

    public PosixResult ReadDir(ReadOnlyNativeMemory<byte> fileNamePtr, out IEnumerable<FuseDirEntry> entries, ref FuseFileInfo fileInfo, long offset, FuseReadDirFlags flags)
    {
        var fileName = FuseHelper.GetString(fileNamePtr);

        entries = EnumerateEntries(fileName);

        return PosixResult.Success;
    }

    private static IEnumerable<FuseDirEntry> EnumerateEntries(string fileName)
    {
        Console.WriteLine($"Reading directory '{fileName}'");

        yield return new(Name: ".", Offset: 0, Flags: 0, Stat: new() { st_mode = PosixFileMode.Directory });

        yield return new(Name: "..", Offset: 0, Flags: 0, Stat: new() { st_mode = PosixFileMode.Directory });

        yield return new(Name: "test.txt", Offset: 0, Flags: 0, Stat: new() { st_mode = PosixFileMode.Regular });
    }

    public PosixResult Open(ReadOnlyNativeMemory<byte> fileNamePtr, ref FuseFileInfo fileInfo) => PosixResult.Success;

    public void Init(ref FuseConnInfo fuse_conn_info, ref FuseConfig config)
        => Console.WriteLine($"Initializing file system, driver capabilities: {fuse_conn_info.capable}, requested: {fuse_conn_info.want}");

    public PosixResult Access(ReadOnlyNativeMemory<byte> fileNamePtr, PosixAccessMode mask) => PosixResult.Success;

    public PosixResult StatFs(ReadOnlyNativeMemory<byte> fileNamePtr, out FuseVfsStat statvfs)
    {
        statvfs = default;
        return PosixResult.Success;
    }

    public PosixResult FSyncDir(ReadOnlyNativeMemory<byte> fileNamePtr, bool datasync, ref FuseFileInfo fileInfo) => PosixResult.Success;

    public PosixResult ReadLink(ReadOnlyNativeMemory<byte> fileNamePtr, NativeMemory<byte> target) => PosixResult.ENOSYS;

    public PosixResult ReleaseDir(ReadOnlyNativeMemory<byte> fileNamePtr, ref FuseFileInfo fileInfo) => PosixResult.Success;
    
    public PosixResult MkDir(ReadOnlyNativeMemory<byte> fileNamePtr, PosixFileMode mode) => PosixResult.Success;
    
    public PosixResult Release(ReadOnlyNativeMemory<byte> fileNamePtr, ref FuseFileInfo fileInfo) => PosixResult.Success;
    
    public PosixResult RmDir(ReadOnlyNativeMemory<byte> fileNamePtr) => PosixResult.Success;
    
    public PosixResult FSync(ReadOnlyNativeMemory<byte> fileNamePtr, bool datasync, ref FuseFileInfo fileInfo) => PosixResult.Success;
    
    public PosixResult Unlink(ReadOnlyNativeMemory<byte> fileNamePtr) => PosixResult.Success;
    
    public PosixResult SymLink(ReadOnlyNativeMemory<byte> from, ReadOnlyNativeMemory<byte> to) => PosixResult.Success;
    
    public PosixResult Rename(ReadOnlyNativeMemory<byte> from, ReadOnlyNativeMemory<byte> to, FuseRenameFlags flags) => PosixResult.ENOSYS;
    
    public PosixResult Truncate(ReadOnlyNativeMemory<byte> fileNamePtr, long size) => PosixResult.ENOSYS;

    public PosixResult Truncate(ReadOnlyNativeMemory<byte> fileNamePtr, long size, ref FuseFileInfo fileInfo)
        => Truncate(fileNamePtr, size);
    
    public void Dispose() => Console.WriteLine("Disposing file system");
    
    public PosixResult Write(ReadOnlyNativeMemory<byte> fileNamePtr, ReadOnlyNativeMemory<byte> buffer, long position, out int writtenLength, ref FuseFileInfo fileInfo)
    {
        var fileName = FuseHelper.GetString(fileNamePtr);

        Console.WriteLine($"Writing file '{fileName}', {buffer.Length} bytes at position {position}");

        writtenLength = buffer.Length;
        return PosixResult.Success;
    }

    public PosixResult Link(ReadOnlyNativeMemory<byte> from, ReadOnlyNativeMemory<byte> to) => PosixResult.Success;
    
    public PosixResult Flush(ReadOnlyNativeMemory<byte> readOnlySpan, ref FuseFileInfo fileInfo) => PosixResult.Success;
    
    public PosixResult UTime(ReadOnlyNativeMemory<byte> fileNamePtr, TimeSpec atime, TimeSpec mtime) => PosixResult.ENOSYS;

    public PosixResult UTime(ReadOnlyNativeMemory<byte> fileNamePtr, TimeSpec atime, TimeSpec mtime, ref FuseFileInfo fileInfo)
        => UTime(fileNamePtr, atime, mtime);
    
    public PosixResult Create(ReadOnlyNativeMemory<byte> fileNamePtr, int mode, ref FuseFileInfo fileInfo) => PosixResult.Success;
    
    public PosixResult IoCtl(ReadOnlyNativeMemory<byte> readOnlySpan, int cmd, nint arg, ref FuseFileInfo fileInfo, FuseIoctlFlags flags, nint data) => PosixResult.ENOSYS;

    public PosixResult ChMod(NativeMemory<byte> fileNamePtr, PosixFileMode mode) => PosixResult.ENOSYS;

    public PosixResult ChMod(NativeMemory<byte> fileNamePtr, PosixFileMode mode, ref FuseFileInfo fileInfo)
        => ChMod(fileNamePtr, mode);

    public PosixResult ChOwn(NativeMemory<byte> fileNamePtr, int uid, int gid) => PosixResult.ENOSYS;

    public PosixResult ChOwn(NativeMemory<byte> fileNamePtr, int uid, int gid, ref FuseFileInfo fileInfo)
        => ChOwn(fileNamePtr, uid, gid);

    public PosixResult FAllocate(NativeMemory<byte> fileNamePtr, FuseAllocateMode mode, long offset, long length, ref FuseFileInfo fileInfo) => PosixResult.Success;
}