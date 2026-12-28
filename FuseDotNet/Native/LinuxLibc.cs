using System;
using System.Runtime.InteropServices;

namespace FuseDotNet.Native;

// Also compiled into MirrorFs so it can select libc entry points independently of libfuse.
internal static class LinuxLibc
{
    internal static bool IsMusl { get; } = RuntimeInformation.IsOSPlatform(OSPlatform.Linux)
        && (IntPtr.Size == 4 ? HasMuslTime64() : !HasGlibc());

    [DllImport("libc", EntryPoint = "gnu_get_libc_version", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern nint GnuGetLibcVersion();

    private static bool HasGlibc()
    {
        try
        {
            _ = GnuGetLibcVersion();
            return true;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }

    [DllImport("libc", EntryPoint = "__fstat_time64", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern unsafe int MuslFStat(int fd, void* stat);

    private static unsafe bool HasMuslTime64()
    {
        // On 32-bit musl 1.2+, sys/stat.h redirects fstat to __fstat_time64.
        // Only symbol presence matters. Use an invalid descriptor and provide
        // space for the larger of the i386 (144) and ARM (152) stat layouts.
        try
        {
            var buffer = stackalloc long[19];
            _ = MuslFStat(-1, buffer);
            return true;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }
}