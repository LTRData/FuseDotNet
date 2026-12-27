using FuseDotNet;
using FuseDotNet.Logging;
using System.Runtime.Versioning;

namespace MirrorFs;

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
            Console.WriteLine($"Creating mirror file system with base path '{args[0]}'");
            using var operations = new MirrorFsOperations(args[0]);

            args = ["MirrorFs", .. args.Skip(1)];

            Console.WriteLine($"Starting fuse with arguments: '{string.Join("', '", args)}'");
            operations.Mount(args, new ConsoleLogger());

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