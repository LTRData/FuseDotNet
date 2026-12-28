using FuseDotNet;
using System;
using System.Linq;
using System.Runtime.Versioning;

namespace TempFs;

public static class Program
{
#if NET5_0_OR_GREATER
    [SupportedOSPlatform("linux")]
    [SupportedOSPlatform("freebsd")]
#endif
    public static int Main(params string[] args)
    {
        try
        {
            using var operations = new TempFsOperations();

            operations.Mount(args.Prepend("TempFs"));

            Console.WriteLine($"Fuse exit");

            return 0;
        }
        catch (Exception ex)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.Error.WriteLine(ex);
            Console.ResetColor();
            return ex switch
            {
                FuseMountException mount => (int)mount.Result,
                PosixException posix => posix.NativeErrorCode,
                _ => ex.HResult
            };
        }
    }
}