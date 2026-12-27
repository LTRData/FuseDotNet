using System.Runtime.InteropServices;
using System.Runtime.Versioning;

#pragma warning disable IDE0079 // Remove unnecessary suppression
#pragma warning disable CA2101 // Specify marshaling for P/Invoke string arguments
#pragma warning disable SYSLIB1054 // Use 'LibraryImportAttribute' instead of 'DllImportAttribute' to generate P/Invoke marshalling code at compile time

namespace FuseDotNet.Native;

/// <summary>
/// Native API to the kernel Fuse driver.
/// </summary>
#if NET5_0_OR_GREATER
[SupportedOSPlatform("linux")]
[SupportedOSPlatform("freebsd")]
#endif
internal static class NativeMethods
{
#if NETSTANDARD2_1_OR_GREATER || NETCOREAPP
    public const UnmanagedType UnmanagedStringType = UnmanagedType.LPUTF8Str;
#else
    public const UnmanagedType UnmanagedStringType = UnmanagedType.LPStr;
#endif

    private const string LIB_FUSE = "fuse3";

    private const string LIB_C = "libc";

    [DllImport(LIB_FUSE, EntryPoint = "fuse_pkgversion", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern nint FusePackageVersion();

    [DllImport(LIB_FUSE, EntryPoint = "fuse_add_direntry", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern unsafe nuint FuseAddDirEntry(nint request, void* buffer, nuint size, byte* name, void* stat, long offset);

    /// <summary>
    /// Mount a new Fuse Volume.
    /// This function block until the device is unmounted.
    /// If the mount fails, it will directly return an error.
    /// </summary>
    /// <param name="argc"></param>
    /// <param name="argv">Array of pointers to UTF8 encoded arguments that describe the mount.</param>
    /// <param name="operations">Instance of <see cref="FuseOperations"/> that will be called for each request made by the kernel.</param>
    /// <param name="operationsSize"></param>
    /// <param name="userData"></param>
    /// <returns>The exit status from libfuse.</returns>
    [DllImport(LIB_FUSE, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern FuseMainResult fuse_main_real(int argc,
        [In, MarshalAs(UnmanagedType.LPArray)] nint[] argv,
        [In] FuseOperations? operations, nint operationsSize, nint userData);

    [DllImport(LIB_C, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, SetLastError = true)]
    internal static extern int unmount([In, MarshalAs(UnmanagedStringType)] string dir, int flags);

    [DllImport(LIB_C, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, SetLastError = true)]
    internal static extern int umount2([In, MarshalAs(UnmanagedStringType)] string dir, int flags);

    [DllImport(LIB_C, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, SetLastError = true)]
    internal static extern int umount([In, MarshalAs(UnmanagedStringType)] string dir);

    [DllImport(LIB_C, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, SetLastError = true)]
    internal static extern nint strlen(nint ptr);

    [DllImport(LIB_C, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, SetLastError = true)]
    internal static extern nint strerror(int errno);
}