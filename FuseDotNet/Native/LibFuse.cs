using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

#pragma warning disable SYSLIB1054 // DllImport is shared by all target frameworks.

namespace FuseDotNet.Native;

/// <summary>One set of imports for the mount, ABI probes and callbacks.</summary>
#if NET5_0_OR_GREATER
[SupportedOSPlatform("linux")]
[SupportedOSPlatform("freebsd")]
#endif
internal sealed class LibFuse
{
    internal delegate FuseMainResult MainFunc(int argc, nint[] argv, FuseOperations? operations, nint operationsSize, nint userData);
    internal unsafe delegate nuint AddDirEntryFunc(nint request, void* buffer, nuint size, byte* name, void* stat, long offset);

    internal readonly nint PackageVersion;
    internal readonly MainFunc Main;
    internal readonly AddDirEntryFunc AddDirEntry;
    internal readonly Func<nint> GetContext;

    private LibFuse(nint packageVersion, MainFunc main, AddDirEntryFunc addDirEntry, Func<nint> getContext)
    {
        PackageVersion = packageVersion;
        Main = main;
        AddDirEntry = addDirEntry;
        GetContext = getContext;
    }

    private static readonly object sync = new();
    private static volatile LibFuse? instance;

    internal static LibFuse Instance => instance ?? Initialize();

    private static LibFuse Initialize()
    {
        // Serialize first use without caching failures or holding the lock during fuse_main_real.
        lock (sync)
        {
            return instance ??= Load();
        }
    }

    // A resolver that requires a private library can throw the same exception as
    // the runtime loader. Hosts can opt out of all additional Linux names.
    private static bool FallbackDisabled
        => AppContext.TryGetSwitch("FuseDotNet.DisableLibFuseFallback", out var disabled) && disabled;

    private static LibFuse Load()
    {
        // Give the host's resolver, dllmap and unversioned installation first choice.
        DllNotFoundException original;
        try
        {
            return DefaultImports.Bind();
        }
        catch (DllNotFoundException ex) when (RuntimeInformation.IsOSPlatform(OSPlatform.Linux) && !FallbackDisabled)
        {
            original = ex;
        }

        DllNotFoundException version4;
        try
        {
            return Linux4.Bind();
        }
        catch (DllNotFoundException ex)
        {
            version4 = ex;
        }

        try
        {
            return Linux3.Bind();
        }
        catch (DllNotFoundException ex)
        {
            throw new DllNotFoundException("Unable to load fuse3, libfuse3.so.4 or libfuse3.so.3.",
                new AggregateException(original, version4, ex));
        }
    }

    // Mono can resolve P/Invokes while compiling a method. Keep each candidate's
    // delegate construction in its own non-inlined factory to avoid loading both ABIs.
    private static class DefaultImports
    {
        private const string Library = "fuse3";

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static unsafe LibFuse Bind() => new(PackageVersion(), Main, AddDirEntry, GetContext);

        [DllImport(Library, EntryPoint = "fuse_pkgversion", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern nint PackageVersion();

        [DllImport(Library, EntryPoint = "fuse_main_real", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern FuseMainResult Main(int argc, [In, MarshalAs(UnmanagedType.LPArray)] nint[] argv,
            [In] FuseOperations? operations, nint operationsSize, nint userData);

        [DllImport(Library, EntryPoint = "fuse_add_direntry", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern unsafe nuint AddDirEntry(nint request, void* buffer, nuint size, byte* name, void* stat, long offset);

        [DllImport(Library, EntryPoint = "fuse_get_context", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern nint GetContext();
    }

    private static class Linux4
    {
        private const string Library = "libfuse3.so.4";

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static unsafe LibFuse Bind() => new(PackageVersion(), Main, AddDirEntry, GetContext);

        [DllImport(Library, EntryPoint = "fuse_pkgversion", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern nint PackageVersion();

        [DllImport(Library, EntryPoint = "fuse_main_real", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern FuseMainResult Main(int argc, [In, MarshalAs(UnmanagedType.LPArray)] nint[] argv,
            [In] FuseOperations? operations, nint operationsSize, nint userData);

        [DllImport(Library, EntryPoint = "fuse_add_direntry", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern unsafe nuint AddDirEntry(nint request, void* buffer, nuint size, byte* name, void* stat, long offset);

        [DllImport(Library, EntryPoint = "fuse_get_context", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern nint GetContext();
    }

    private static class Linux3
    {
        private const string Library = "libfuse3.so.3";

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static unsafe LibFuse Bind() => new(PackageVersion(), Main, AddDirEntry, GetContext);

        [DllImport(Library, EntryPoint = "fuse_pkgversion", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern nint PackageVersion();

        [DllImport(Library, EntryPoint = "fuse_main_real", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern FuseMainResult Main(int argc, [In, MarshalAs(UnmanagedType.LPArray)] nint[] argv,
            [In] FuseOperations? operations, nint operationsSize, nint userData);

        [DllImport(Library, EntryPoint = "fuse_add_direntry", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern unsafe nuint AddDirEntry(nint request, void* buffer, nuint size, byte* name, void* stat, long offset);

        [DllImport(Library, EntryPoint = "fuse_get_context", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern nint GetContext();
    }
}