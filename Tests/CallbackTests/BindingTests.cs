using FuseDotNet;
using FuseDotNet.Native;
#if NETCOREAPP
using System.Runtime.InteropServices;
#endif

internal static partial class Program
{
    // One fresh x64 process per first use. These checks need no native test shim.
    private static void CheckBinding(string mode, string expectedVersion)
    {
#if NETCOREAPP
        if (mode == "missing")
        {
            Equal(false, Fuse.TryGetContext(out _), "outside a callback without libfuse");
            try
            {
                _ = Fuse.CallMain(["test", "--version"]);
                throw new InvalidOperationException("Unexpected libfuse installation");
            }
            catch (DllNotFoundException ex)
            {
                Equal(3, ((AggregateException)ex.InnerException!).InnerExceptions.Count, "all loader errors retained");
            }

            // Retry after installing a resolver. A found but incompatible library
            // must surface its missing symbol without trying the next candidate.
            NativeLibrary.SetDllImportResolver(typeof(Fuse).Assembly, (name, _, _) =>
                name == "fuse3" ? NativeLibrary.Load("libc.so.6") : 0);
            try
            {
                _ = Fuse.CallMain(["test", "--version"]);
                throw new InvalidOperationException("Expected a missing entry point");
            }
            catch (EntryPointNotFoundException)
            {
                Console.WriteLine("PASS: missing libraries, retry and missing symbol");
                return;
            }
        }

        if (mode == "resolver")
        {
            NativeLibrary.SetDllImportResolver(typeof(Fuse).Assembly, (name, _, _) =>
                name == "fuse3" ? NativeLibrary.Load("/extra/libfuse3.so.3") : 0);
        }
#endif
        switch (mode)
        {
            case "options":
                Equal(FuseFileInfoOptions.none, new FuseFileInfo().options, "options first");
                break;
            case "entry":
                CheckDirEntry();
                break;
            case "parallel":
                var bindings = new LibFuse[16];
                _ = Parallel.For(0, bindings.Length, i => bindings[i] = LibFuse.Instance);
                Equal(true, bindings.All(binding => binding == LibFuse.Instance), "shared first binding");
                break;
        }

        Equal(FuseMainResult.Success, Fuse.CallMain(["test", "--version"]), "version query");
        Equal(expectedVersion, FuseFileInfo.Layout.Version.ToString(), "selected libfuse");
        CheckDirEntry();
        var paths = File.ReadLines("/proc/self/maps").Where(line => line.Contains("/libfuse3.so"))
            .Select(line => line.Split(' ').Last()).Distinct().ToArray();
        Equal(1, paths.Length, $"loaded libraries {string.Join(", ", paths)}");
        Console.WriteLine($"PASS: {mode} selected {paths[0]} ({expectedVersion})");
    }

    private static unsafe void CheckDirEntry()
    {
        // Linux x64 struct stat has st_ino at offset 8.
        var stat = stackalloc long[32];
        new Span<long>(stat, 32).Clear();
        stat[1] = 173;
        var buffer = stackalloc long[4];
        var name = stackalloc byte[2] { (byte)'.', 0 };
        Equal((nuint)32, LibFuse.Instance.AddDirEntry(0, buffer, 32, name, stat, 1), "directory entry length");
        Equal(173L, buffer[0], "directory entry inode");
    }
}