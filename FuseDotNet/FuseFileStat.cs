using FuseDotNet.Extensions;
using FuseDotNet.Native;
using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

#pragma warning disable IDE1006 // Naming Styles

namespace FuseDotNet;

public struct FuseFileStat
{
    unsafe static FuseFileStat()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux) && RuntimeInformation.ProcessArchitecture == Architecture.X64)
        {
            pMarshalToNative = (nint pNative, in FuseFileStat stat) => ((LinuxX64FileStat*)pNative)->Initialize(stat);
            NativeStructSize = sizeof(LinuxX64FileStat);
        }
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux) && RuntimeInformation.ProcessArchitecture == Architecture.Arm64)
        {
            pMarshalToNative = (nint pNative, in FuseFileStat stat) => ((LinuxArm64FileStat*)pNative)->Initialize(stat);
            NativeStructSize = sizeof(LinuxArm64FileStat);
        }
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux) && RuntimeInformation.ProcessArchitecture == Architecture.X86)
        {
            var layout = Linux32Time64FileStat.DetectLayout();
            UsesTime32 = layout == Linux32Time64FileStat.Layout.Time32;
            if (layout == Linux32Time64FileStat.Layout.MuslTime64)
            {
                pMarshalToNative = (nint pNative, in FuseFileStat stat) => ((Linux32Time64FileStat.MuslX86*)pNative)->Initialize(stat);
                NativeStructSize = sizeof(Linux32Time64FileStat.MuslX86);
            }
            else if (UsesTime32)
            {
                pMarshalToNative = (nint pNative, in FuseFileStat stat) => ((LinuxX86FileStat*)pNative)->Initialize(stat);
                NativeStructSize = sizeof(LinuxX86FileStat);
            }
            else
            {
                pMarshalToNative = (nint pNative, in FuseFileStat stat) => ((Linux32Time64FileStat.X86*)pNative)->Initialize(stat);
                NativeStructSize = sizeof(Linux32Time64FileStat.X86);
            }
        }
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux) && RuntimeInformation.ProcessArchitecture == Architecture.Arm)
        {
            var layout = Linux32Time64FileStat.DetectLayout();
            UsesTime32 = layout == Linux32Time64FileStat.Layout.Time32;
            if (layout == Linux32Time64FileStat.Layout.MuslTime64)
            {
                pMarshalToNative = (nint pNative, in FuseFileStat stat) => ((Linux32Time64FileStat.MuslArm*)pNative)->Initialize(stat);
                NativeStructSize = sizeof(Linux32Time64FileStat.MuslArm);
            }
            else if (UsesTime32)
            {
                pMarshalToNative = (nint pNative, in FuseFileStat stat) => ((LinuxArm32FileStat*)pNative)->Initialize(stat);
                NativeStructSize = sizeof(LinuxArm32FileStat);
            }
            else
            {
                pMarshalToNative = (nint pNative, in FuseFileStat stat) => ((Linux32Time64FileStat.Arm*)pNative)->Initialize(stat);
                NativeStructSize = sizeof(Linux32Time64FileStat.Arm);
            }
        }
        else if (FuseHelper.IsFreeBsd && RuntimeInformation.ProcessArchitecture is Architecture.X64 or Architecture.Arm64)
        {
            pMarshalToNative = (nint pNative, in FuseFileStat stat) => ((FreeBSDX64FileStat*)pNative)->Initialize(stat);
            NativeStructSize = sizeof(FreeBSDX64FileStat);
        }
        else
        {
            throw new PlatformNotSupportedException($"Current process architecture {RuntimeInformation.ProcessArchitecture} on {RuntimeInformation.OSDescription} not supported by FuseDotNet library");
        }
    }

    private unsafe delegate void fMarshalToNative(nint pNative, in FuseFileStat stat);

    private static readonly fMarshalToNative pMarshalToNative;

    internal static bool UsesTime32 { get; }

    public static int NativeStructSize { get; }

    public readonly unsafe void MarshalToNative(nint pNative) => pMarshalToNative(pNative, this);

    public long st_size { get; set; }
    public long st_nlink { get; set; }
    public PosixFileMode st_mode { get; set; }
    public long st_gen { get; set; }
    public TimeSpec st_birthtim { get; set; }
    public TimeSpec st_atim { get; set; }
    public TimeSpec st_ctim { get; set; }
    public TimeSpec st_mtim { get; set; }
    public long st_ino { get; set; }
    public long st_dev { get; set; }
    public long st_rdev { get; set; }
    public uint st_uid { get; set; }
    public uint st_gid { get; set; }
    public int st_blksize { get; set; }
    public long st_blocks { get; set; }

    public override readonly string ToString() => $"{{ Size = {st_size}, Mode = {st_mode}, Inode = {st_ino}, Uid = {st_uid}, Gid = {st_gid} }}";
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct FreeBSDX64FileStat
{
    public void Initialize(in FuseFileStat stat)
    {
        st_dev = stat.st_dev;
        st_ino = stat.st_ino;
        st_nlink = stat.st_nlink;
        st_mode = stat.st_mode;
        st_uid = stat.st_uid;
        st_gid = stat.st_gid;
        st_rdev = stat.st_rdev;
        st_atim = stat.st_atim;
        st_mtim = stat.st_mtim;
        st_ctim = stat.st_ctim;
        st_birthtim = stat.st_birthtim;
        st_size = stat.st_size;
        st_blocks = stat.st_blocks;
        st_blksize = stat.st_blksize;
        st_gen = stat.st_gen;
    }

    public override readonly string ToString() => $"{{ st_ino = {st_ino}, st_mode = [{st_mode}], st_size = {st_size} }}";

    unsafe static FreeBSDX64FileStat()
    {
        if (sizeof(FreeBSDX64FileStat) != 224)
        {
            throw new PlatformNotSupportedException($"Invalid size {sizeof(FreeBSDX64FileStat)} of stat structure, expected 224 (wrong structure pack settings?)");
        }
    }

    public long st_dev { get; set; }            /* inode's device */
    public long st_ino { get; set; }            /* inode's number */
    public long st_nlink { get; set; }          /* number of hard links */
    public PosixFileMode st_mode { get; set; }  /* inode protection mode */
    private readonly short st_padding0;
    public uint st_uid { get; set; }            /* user ID of the file's owner */
    public uint st_gid { get; set; }            /* group ID of the file's group */
    private readonly int st_padding1;
    public long st_rdev { get; set; }           /* device type */
    public TimeSpec st_atim { get; set; }       /* time of last access */
    public TimeSpec st_mtim { get; set; }       /* time of last data modification */
    public TimeSpec st_ctim { get; set; }       /* time of last file status change */
    public TimeSpec st_birthtim { get; set; }   /* time of file creation */
    public long st_size { get; set; }           /* file size, in bytes */
    public long st_blocks { get; set; }         /* blocks allocated for file */
    public int st_blksize { get; set; }         /* optimal blocksize for I/O */
    public uint st_flags;                       /* user defined flags for file */
    public long st_gen { get; set; }            /* file generation number */
    private unsafe fixed long st_spare[10];
}

[StructLayout(LayoutKind.Sequential, Pack = 8)]
public struct LinuxX64FileStat
{
    public void Initialize(in FuseFileStat stat)
    {
        st_dev = stat.st_dev;
        st_ino = stat.st_ino;
        st_nlink = stat.st_nlink;
        st_mode = stat.st_mode;
        st_uid = stat.st_uid;
        st_gid = stat.st_gid;
        st_rdev = stat.st_rdev;
        st_atim = stat.st_atim;
        st_mtim = stat.st_mtim;
        st_ctim = stat.st_ctim;
        st_size = stat.st_size;
        st_blocks = stat.st_blocks;
        st_blksize = stat.st_blksize;
    }

    public override readonly string ToString() => $"{{ st_ino = {st_ino}, st_mode = [{st_mode}], st_size = {st_size} }}";

    unsafe static LinuxX64FileStat()
    {
        if (sizeof(LinuxX64FileStat) != 144)
        {
            throw new PlatformNotSupportedException($"Invalid size {sizeof(LinuxX64FileStat)} of stat structure, expected 144 (wrong structure pack settings?)");
        }
    }

    public long st_dev;

    public long st_ino;

    public long st_nlink;

    public PosixFileMode st_mode;

    public uint st_uid;

    public uint st_gid;

    private readonly int pad0;

    public long st_rdev;

    public long st_size;

    public int st_blksize;

    public long st_blocks;

    public TimeSpec st_atim;

    public TimeSpec st_mtim;

    public TimeSpec st_ctim;

    private unsafe fixed long __glibc_reserved[3];
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct LinuxArm64FileStat
{
    public void Initialize(in FuseFileStat stat)
    {
        checked
        {
            st_dev = stat.st_dev;
            st_ino = stat.st_ino;
            st_nlink = (uint)stat.st_nlink;
            st_mode = stat.st_mode;
            st_uid = stat.st_uid;
            st_gid = stat.st_gid;
            st_rdev = stat.st_rdev;
            st_atim = stat.st_atim;
            st_mtim = stat.st_mtim;
            st_ctim = stat.st_ctim;
            st_size = stat.st_size;
            st_blocks = stat.st_blocks;
            st_blksize = stat.st_blksize;
        }
    }

    public override readonly string ToString() => $"{{ st_ino = {st_ino}, st_mode = [{st_mode}], st_size = {st_size} }}";

    unsafe static LinuxArm64FileStat()
    {
        if (sizeof(LinuxArm64FileStat) != 128)
        {
            throw new PlatformNotSupportedException($"Invalid size {sizeof(LinuxArm64FileStat)} of stat structure, expected 128 (wrong structure pack settings?)");
        }
    }

    public long st_dev;

    public long st_ino;

    public PosixFileMode st_mode;

    public uint st_nlink;

    public uint st_uid;

    public uint st_gid;

    public long st_rdev;

    private readonly long pad1;

    public long st_size;

    public int st_blksize;

    private readonly int pad2;

    public long st_blocks;

    public TimeSpec st_atim;

    public TimeSpec st_mtim;

    public TimeSpec st_ctim;

    private unsafe fixed int __glibc_reserved[2];
}

/// <summary>Linux i386 stat layout with 64-bit file offsets and 32-bit timestamps.</summary>
/// <remarks>Use <see cref="FuseFileStat.MarshalToNative"/> to select the loaded libfuse time ABI.</remarks>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct LinuxX86FileStat
{
    public void Initialize(in FuseFileStat stat)
    {
        InitializeFields(stat);
        st_atim = stat.st_atim;
        st_mtim = stat.st_mtim;
        st_ctim = stat.st_ctim;
    }

    internal void InitializeFields(in FuseFileStat stat)
    {
        st_dev = stat.st_dev;
        st_ino = stat.st_ino;
        st_nlink = checked((int)stat.st_nlink);
        st_mode = stat.st_mode;
        st_uid = stat.st_uid;
        st_gid = stat.st_gid;
        st_rdev = stat.st_rdev;
        st_size = stat.st_size;
        st_blocks = stat.st_blocks;
        st_blksize = stat.st_blksize;
    }

    public override readonly string ToString() => $"{{ st_ino = {st_ino}, st_mode = [{st_mode}], st_size = {st_size} }}";

    unsafe static LinuxX86FileStat()
    {
        if (sizeof(LinuxX86FileStat) != 96)
        {
            throw new PlatformNotSupportedException($"Invalid size {sizeof(LinuxX86FileStat)} of stat structure, expected 96 (wrong structure pack settings?)");
        }
    }

    public long st_dev;

    private readonly long pad1;

    public PosixFileMode st_mode;

    public int st_nlink;

    public uint st_uid;

    public uint st_gid;

    public long st_rdev;

    private readonly int pad2;

    public long st_size;

    public int st_blksize;

    public long st_blocks;

    private TimeSpec32 accessTime;
    private TimeSpec32 modificationTime;
    private TimeSpec32 changeTime;

    /// <summary>Last access time in the native 32-bit time range.</summary>
    public TimeSpec st_atim
    {
        readonly get => accessTime.ToTimeSpec();
        set => accessTime = new(value);
    }

    /// <summary>Last modification time in the native 32-bit time range.</summary>
    public TimeSpec st_mtim
    {
        readonly get => modificationTime.ToTimeSpec();
        set => modificationTime = new(value);
    }

    /// <summary>Last status change time in the native 32-bit time range.</summary>
    public TimeSpec st_ctim
    {
        readonly get => changeTime.ToTimeSpec();
        set => changeTime = new(value);
    }

    public long st_ino;
}

/// <summary>Linux ARM32 stat layout with 64-bit file offsets and 32-bit timestamps.</summary>
/// <remarks>Use <see cref="FuseFileStat.MarshalToNative"/> to select the loaded libfuse time ABI.</remarks>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct LinuxArm32FileStat
{
    public void Initialize(in FuseFileStat stat)
    {
        InitializeFields(stat);
        st_atim = stat.st_atim;
        st_mtim = stat.st_mtim;
        st_ctim = stat.st_ctim;
    }

    internal void InitializeFields(in FuseFileStat stat)
    {
        st_dev = stat.st_dev;
        st_ino = stat.st_ino;
        st_nlink = checked((int)stat.st_nlink);
        st_mode = stat.st_mode;
        st_uid = stat.st_uid;
        st_gid = stat.st_gid;
        st_rdev = stat.st_rdev;
        st_size = stat.st_size;
        st_blocks = stat.st_blocks;
        st_blksize = stat.st_blksize;
    }

    public override readonly string ToString() => $"{{ st_ino = {st_ino}, st_mode = [{st_mode}], st_size = {st_size} }}";

    unsafe static LinuxArm32FileStat()
    {
        if (sizeof(LinuxArm32FileStat) != 104)
        {
            throw new PlatformNotSupportedException($"Invalid size {sizeof(LinuxArm32FileStat)} of stat structure, expected 104 (wrong structure pack settings?)");
        }
    }

    public long st_dev;

    private readonly long pad1;

    public PosixFileMode st_mode;

    private readonly short pad2;

    public int st_nlink;

    public uint st_uid;

    public uint st_gid;

    public long st_rdev;

    private readonly long pad3;

    public long st_size;

    public int st_blksize;

    private readonly int pad4;

    public long st_blocks;

    private TimeSpec32 accessTime;
    private TimeSpec32 modificationTime;
    private TimeSpec32 changeTime;

    /// <summary>Last access time in the native 32-bit time range.</summary>
    public TimeSpec st_atim
    {
        readonly get => accessTime.ToTimeSpec();
        set => accessTime = new(value);
    }

    /// <summary>Last modification time in the native 32-bit time range.</summary>
    public TimeSpec st_mtim
    {
        readonly get => modificationTime.ToTimeSpec();
        set => modificationTime = new(value);
    }

    /// <summary>Last status change time in the native 32-bit time range.</summary>
    public TimeSpec st_ctim
    {
        readonly get => changeTime.ToTimeSpec();
        set => changeTime = new(value);
    }

    public long st_ino;
}

/// <summary>Unix timestamp with 64-bit seconds, including on 32-bit processes.</summary>
/// <remarks>FuseDotNet converts this value to the time layout used by the loaded libfuse.</remarks>
/// <param name="seconds">Whole seconds since the Unix epoch.</param>
/// <param name="nanoseconds">Fractional nanoseconds or a native UTIME_NOW or UTIME_OMIT value.</param>
[StructLayout(LayoutKind.Sequential, Size = 16)]
public readonly struct TimeSpec(long seconds, nint nanoseconds) : IEquatable<TimeSpec>, IComparable<TimeSpec>
{
    // Linux and FreeBSD use different UTIME_NOW/UTIME_OMIT sentinel values.
    private static readonly nint utimeNow = RuntimeInformation.IsOSPlatform(OSPlatform.Linux) ? (1 << 30) - 1 : -1;
    private static readonly nint utimeOmit = RuntimeInformation.IsOSPlatform(OSPlatform.Linux) ? (1 << 30) - 2 : -2;

    /// <summary>Whole seconds since the Unix epoch.</summary>
    public readonly long tv_sec = seconds;

    /// <summary>Nanoseconds within the second, or a native timestamp sentinel.</summary>
    public readonly nint tv_nsec = nanoseconds;

    /// <summary>Creates a timestamp from Unix milliseconds.</summary>
    public TimeSpec(long msec)
        : this(msec / 1000, (nint)((msec % 1000) * 1000000))
    {
        if (tv_nsec < 0)
        {
            tv_sec--;
            tv_nsec += 1000000000;
        }
    }

    /// <summary>Whether this timestamp requests leaving the existing time unchanged.</summary>
    public bool IsOmit => tv_nsec == utimeOmit;

    /// <summary>Whether this timestamp requests the current time, ignoring tv_sec.</summary>
    public bool IsPseudoNow => tv_nsec == utimeNow;

    public long total_msec => (tv_sec * 1000) + (tv_nsec / 1000000);

    public TimeSpec(DateTimeOffset dateTime)
        : this(dateTime.ToUnixTimeMilliseconds())
    {
    }

#if NET5_0_OR_GREATER
    [SupportedOSPlatform("linux")]
    [SupportedOSPlatform("freebsd")]
#endif
    public static TimeSpec Now(out TimeSpec timespec) => timespec = Now();

#if NET5_0_OR_GREATER
    [SupportedOSPlatform("linux")]
    [SupportedOSPlatform("freebsd")]
#endif
    public static TimeSpec Now() => new(DateTimeOffset.UtcNow);

    /// <summary>
    /// Converts a timestamp, resolving UTIME_NOW to the current UTC time.
    /// Check <see cref="IsOmit"/> first: UTIME_OMIT requests no update and is not a date.
    /// </summary>
    public DateTimeOffset ToDateTime() => IsPseudoNow ? DateTimeOffset.UtcNow : DateTimeOffset.FromUnixTimeMilliseconds(total_msec);

    public override string ToString() => ToDateTime().ToString();

    public override int GetHashCode() => HashCode.Combine(tv_sec, tv_nsec);

    public int CompareTo(TimeSpec other)
        => tv_sec != other.tv_sec ? tv_sec.CompareTo(other.tv_sec) : ((long)tv_nsec).CompareTo((long)other.tv_nsec);

    public bool Equals(TimeSpec other) => other.tv_sec == tv_sec && other.tv_nsec == tv_nsec;

    public override bool Equals(object? obj) => obj is TimeSpec other && Equals(other);

    public static bool operator ==(TimeSpec left, TimeSpec right) => left.Equals(right);

    public static bool operator !=(TimeSpec left, TimeSpec right) => !(left == right);

    public static bool operator <(TimeSpec left, TimeSpec right) => left.CompareTo(right) < 0;

    public static bool operator <=(TimeSpec left, TimeSpec right) => left.CompareTo(right) <= 0;

    public static bool operator >(TimeSpec left, TimeSpec right) => left.CompareTo(right) > 0;

    public static bool operator >=(TimeSpec left, TimeSpec right) => left.CompareTo(right) >= 0;

    public static implicit operator TimeSpec(DateTimeOffset dateTime) => new(dateTime);

    public static implicit operator TimeSpec(DateTime dateTime) => new(dateTime);
}