using FuseDotNet;
using LTRData.Extensions.Native.Memory;
using MirrorFs;
using System.Runtime.InteropServices;
#if NETCOREAPP
using System.Runtime.Versioning;
#endif

if (!RuntimeInformation.IsOSPlatform(OSPlatform.Linux) && !RuntimeInformation.IsOSPlatform(OSPlatform.Create("FREEBSD")))
{
    return 2;
}

if (args is ["--unmount", var mountPoint] && RuntimeInformation.IsOSPlatform(OSPlatform.Create("FREEBSD")))
{
    Fuse.Unmount(mountPoint);
    return 0;
}

if (args.Length != 3)
{
    return 2;
}

Console.WriteLine($"Live server CLR {Environment.Version}, OS {RuntimeInformation.OSArchitecture}, process {RuntimeInformation.ProcessArchitecture}, pointer size {IntPtr.Size}, stat {FuseFileStat.NativeStructSize} bytes");
var musl = Environment.GetEnvironmentVariable("REQUIRE_MUSL_TIME64") == "1";
if (Environment.GetEnvironmentVariable("REQUIRE_I386_ON_X64") == "1")
{
    var expectedSize = Environment.GetEnvironmentVariable("I386_TIME_BITS") switch
    {
        null or "32" => 96,
        "64" => musl ? 144 : 108,
        _ => throw new ArgumentException("Expected 32 or 64 for I386_TIME_BITS.")
    };

    if (RuntimeInformation.OSArchitecture != Architecture.X64 || RuntimeInformation.ProcessArchitecture != Architecture.X86
        || IntPtr.Size != 4 || FuseFileStat.NativeStructSize != expectedSize)
    {
        Console.Error.WriteLine($"Expected an i386 server on x64 with a {expectedSize}-byte stat.");
        return 2;
    }
}

if (Environment.GetEnvironmentVariable("ARM32_TIME_BITS") is { } timeBits)
{
    var expectedSize = timeBits switch
    {
        "32" => 104,
        "64" => musl ? 152 : 112,
        _ => throw new ArgumentException("Expected 32 or 64 for ARM32_TIME_BITS.")
    };

    if (RuntimeInformation.ProcessArchitecture != Architecture.Arm || IntPtr.Size != 4 || FuseFileStat.NativeStructSize != expectedSize)
    {
        Console.Error.WriteLine($"Expected an ARM32 server with the time{timeBits} libfuse layout.");
        return 2;
    }
}

using var operations = new DirectIoMirror(args[0], args[2] == "allow");
operations.Mount(["live-test", "-f", "-s", args[1]]);
if (operations.HadLifecycleContext || Fuse.TryGetContext(out _))
{
    throw new InvalidOperationException("Request context leaked outside a filesystem request.");
}

return 0;

#if NETCOREAPP
[SupportedOSPlatform("linux")]
[SupportedOSPlatform("freebsd")]
#endif
internal sealed class DirectIoMirror(string root, bool allowMmap) : MirrorFsOperations(root), IFuseOperations
{
    public bool HadLifecycleContext { get; private set; }

    public new void Init(ref FuseConnInfo info, ref FuseConfig config)
    {
        HadLifecycleContext |= Fuse.TryGetContext(out _);
        base.Init(ref info, ref config);
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
        {
            // FreeBSD supports shared mappings without Linux's opt-in capability.
            return;
        }

        var capability = FuseCapabilities.DirectIoAllowMmap;
        info.want &= ~capability;
        if (allowMmap)
        {
            info.want |= info.capable & capability;
        }

        Console.WriteLine($"DirectIoAllowMmap capable={info.capable.HasFlag(capability)} requested={info.want.HasFlag(capability)}");
    }

    public new void Dispose()
    {
        HadLifecycleContext |= Fuse.TryGetContext(out _);
        base.Dispose();
    }

    public new PosixResult MkDir(ReadOnlyNativeMemory<byte> path, PosixFileMode mode)
    {
        if (!Fuse.TryGetContext(out var caller))
        {
            return PosixResult.EIO;
        }

        var directory = Directory.CreateDirectory(GetPath(path));
        File.WriteAllText(Path.Join(directory.FullName, "context"),
            $"{caller.Uid} {caller.Gid} {caller.Pid} {caller.Umask}");
        return PosixResult.Success;
    }

    // Release can finish after close returns. The script checks the log after unmount.
    public new PosixResult Release(ReadOnlyNativeMemory<byte> path, ref FuseFileInfo info)
    {
        if (path.Span.StartsWith("/.fuse_hidden"u8))
        {
            Console.WriteLine($"Hidden Release caller={Fuse.TryGetContext(out _)}");
        }

        return base.Release(path, ref info);
    }

    public new PosixResult ReleaseDir(ReadOnlyNativeMemory<byte> path, ref FuseFileInfo info)
    {
        Console.WriteLine($"ReleaseDir caller={Fuse.TryGetContext(out _)}");
        return base.ReleaseDir(path, ref info);
    }

    public new PosixResult Unlink(ReadOnlyNativeMemory<byte> path)
    {
        if (path.Span.StartsWith("/.fuse_hidden"u8))
        {
            Console.WriteLine($"Hidden Unlink caller={Fuse.TryGetContext(out _)}");
        }

        return base.Unlink(path);
    }

    public new PosixResult Open(ReadOnlyNativeMemory<byte> path, ref FuseFileInfo info)
    {
        if (path.Span.SequenceEqual("/unsupported"u8))
        {
            // Exercise the same exception as a known option on an older libfuse.
            info.options |= (FuseFileInfoOptions)0x80000000u;
        }

        info.options |= FuseFileInfoOptions.direct_io;
        return base.Open(path, ref info);
    }
}