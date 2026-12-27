using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace FuseDotNet.Native;

// glibc's 32-bit ABIs with 64-bit time_t and off_t share the same fields.
// ARM EABI aligns st_blocks to eight bytes, i386 aligns it to four.
internal static class Linux32Time64FileStat
{
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct Header
    {
        private long device;
        internal long Inode;
        private uint mode;
        private uint links;
        private uint uid;
        private uint gid;
        private long specialDevice;
        private long size;
        private int blockSize;

        internal void Initialize(in FuseFileStat stat)
        {
            device = stat.st_dev;
            Inode = stat.st_ino;
            mode = (uint)stat.st_mode;
            links = checked((uint)stat.st_nlink);
            uid = stat.st_uid;
            gid = stat.st_gid;
            specialDevice = stat.st_rdev;
            size = stat.st_size;
            blockSize = stat.st_blksize;
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct BlocksAndTimes
    {
        private long blocks;
        private TimeSpec accessTime;
        private TimeSpec modificationTime;
        private TimeSpec changeTime;

        internal void Initialize(in FuseFileStat stat)
        {
            blocks = stat.st_blocks;
            accessTime = stat.st_atim;
            modificationTime = stat.st_mtim;
            changeTime = stat.st_ctim;
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    internal struct X86
    {
        private Header header;
        private BlocksAndTimes tail;

        internal void Initialize(in FuseFileStat stat)
        {
            header.Initialize(stat);
            tail.Initialize(stat);
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    internal struct Arm
    {
        private Header header;
        private readonly int padding;
        private BlocksAndTimes tail;

        internal void Initialize(in FuseFileStat stat)
        {
            header.Initialize(stat);
            tail.Initialize(stat);
        }
    }

#if NET5_0_OR_GREATER
    [SupportedOSPlatform("linux")]
#endif
    internal static unsafe bool DetectTime32()
    {
        if (!BitConverter.IsLittleEndian || sizeof(LinuxX86FileStat) != 96 || sizeof(X86) != 108
            || sizeof(LinuxArm32FileStat) != 104 || sizeof(Arm) != 112)
        {
            throw new PlatformNotSupportedException("Unsupported 32-bit Linux stat layout.");
        }

        // libfuse's build flags determine its time ABI. fuse_add_direntry reads
        // st_ino without using the request. Use the largest layout for storage
        // and mark both legacy inode offsets and the shared time64 offset.
        var stat = default(Arm);
        ((Header*)&stat)->Inode = 64;
        ((LinuxX86FileStat*)&stat)->st_ino = 32;
        ((LinuxArm32FileStat*)&stat)->st_ino = 32;
        var entry = stackalloc long[4];
        entry[0] = 0;
        var name = stackalloc byte[2] { (byte)'.', 0 };
        var length = NativeMethods.FuseAddDirEntry(0, entry, 32, name, &stat, 1);
        if (length != 32 || entry[0] is not (32 or 64))
        {
            throw new PlatformNotSupportedException("Unrecognized 32-bit Linux libfuse stat layout.");
        }

        return entry[0] == 32;
    }
}