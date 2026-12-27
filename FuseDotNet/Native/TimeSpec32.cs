using System.Runtime.InteropServices;

namespace FuseDotNet.Native;

// The original Linux i386 and ARM32 ABI stores both fields in 32 bits.
[StructLayout(LayoutKind.Sequential)]
internal readonly struct TimeSpec32
{
    internal readonly int Seconds;
    internal readonly int Nanoseconds;

    internal TimeSpec32(TimeSpec value)
    {
        if (value.tv_sec is < int.MinValue or > int.MaxValue && RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
        {
            throw new PosixException(LinuxResult.EOVERFLOW);
        }

        Seconds = checked((int)value.tv_sec);
        Nanoseconds = (int)value.tv_nsec;
    }

    internal TimeSpec ToTimeSpec() => new(Seconds, Nanoseconds);
}