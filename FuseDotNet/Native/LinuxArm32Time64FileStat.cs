using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace FuseDotNet.Native;

// glibc's ARM EABI with 64-bit time_t and off_t. The inode moved to the
// beginning of stat and each timespec now includes four bytes of tail padding.
[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal struct LinuxArm32Time64FileStat
{
    private long device;
    private long inode;
    private uint mode;
    private uint links;
    private uint uid;
    private uint gid;
    private long specialDevice;
    private long size;
    private int blockSize;
    private readonly int padding;
    private long blocks;
    private TimeSpec accessTime;
    private TimeSpec modificationTime;
    private TimeSpec changeTime;

    internal void Initialize(in FuseFileStat stat)
    {
        device = stat.st_dev;
        inode = stat.st_ino;
        mode = (uint)stat.st_mode;
        links = checked((uint)stat.st_nlink);
        uid = stat.st_uid;
        gid = stat.st_gid;
        specialDevice = stat.st_rdev;
        size = stat.st_size;
        blockSize = stat.st_blksize;
        blocks = stat.st_blocks;
        accessTime = stat.st_atim;
        modificationTime = stat.st_mtim;
        changeTime = stat.st_ctim;
    }

#if NET5_0_OR_GREATER
    [SupportedOSPlatform("linux")]
#endif
    internal static unsafe bool DetectTime32()
    {
        if (!BitConverter.IsLittleEndian || sizeof(LinuxArm32FileStat) != 104 || sizeof(LinuxArm32Time64FileStat) != 112)
        {
            throw new PlatformNotSupportedException("Unsupported Linux ARM32 stat layout.");
        }

        // The build flags of libfuse determine its time ABI. fuse_add_direntry
        // copies st_ino into the first uint64_t of fuse_dirent without using
        // the request. Give the two possible inode offsets distinct values.
        var stat = default(LinuxArm32Time64FileStat);
        stat.inode = 64;
        ((LinuxArm32FileStat*)&stat)->st_ino = 32;
        var entry = stackalloc long[4];
        entry[0] = 0;
        var name = stackalloc byte[2] { (byte)'.', 0 };
        var length = NativeMethods.FuseAddDirEntry(0, entry, 32, name, &stat, 1);
        if (length != 32 || entry[0] is not (32 or 64))
        {
            throw new PlatformNotSupportedException("Unrecognized Linux ARM32 libfuse stat layout.");
        }

        return entry[0] == 32;
    }
}