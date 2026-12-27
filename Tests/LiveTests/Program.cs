using FuseDotNet;
using FuseDotNet.Extensions;
using LTRData.Extensions.Native.Memory;
using MirrorFs;
using System.Runtime.InteropServices;
#if NETCOREAPP
using System.Runtime.Versioning;

if ((!OperatingSystem.IsLinux() && !OperatingSystem.IsFreeBSD()) || args.Length != 3)
#else
if (!RuntimeInformation.IsOSPlatform(OSPlatform.Linux) || args.Length != 3)
#endif
{
    return 2;
}

Console.WriteLine($"Live server CLR {Environment.Version}, OS {RuntimeInformation.OSArchitecture}, process {RuntimeInformation.ProcessArchitecture}, pointer size {IntPtr.Size}, stat {FuseFileStat.NativeStructSize} bytes");
if (Environment.GetEnvironmentVariable("REQUIRE_I386_ON_X64") == "1"
    && (RuntimeInformation.OSArchitecture != Architecture.X64 || RuntimeInformation.ProcessArchitecture != Architecture.X86
        || IntPtr.Size != 4 || FuseFileStat.NativeStructSize != 96))
{
    Console.Error.WriteLine("Expected an i386 server on x64 with a 96-byte stat.");
    return 2;
}

if (Environment.GetEnvironmentVariable("ARM32_TIME_BITS") is { } timeBits)
{
    var expectedSize = timeBits switch
    {
        "32" => 104,
        "64" => 112,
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
return 0;

#if NETCOREAPP
[SupportedOSPlatform("linux")]
[SupportedOSPlatform("freebsd")]
#endif
internal sealed class DirectIoMirror(string root, bool allowMmap) : MirrorFsOperations(root), IFuseOperations
{
    public new void Init(ref FuseConnInfo info, ref FuseConfig config)
    {
        base.Init(ref info, ref config);
#if NETCOREAPP
        if (OperatingSystem.IsFreeBSD())
        {
            // FreeBSD supports shared mappings without Linux's opt-in capability.
            return;
        }
#endif

        var capability = FuseCapabilities.DirectIoAllowMmap;
        info.want &= ~capability;
        if (allowMmap)
        {
            info.want |= info.capable & capability;
        }

        Console.WriteLine($"DirectIoAllowMmap capable={info.capable.HasFlag(capability)} requested={info.want.HasFlag(capability)}");
    }

    public new PosixResult Open(ReadOnlyNativeMemory<byte> path, ref FuseFileInfo info)
    {
#if NETSTANDARD2_1
        // Mono cannot construct a FileStream from MirrorFs's native append descriptor.
        if (info.flags.HasFlag(PosixOpenFlags.Append))
        {
            return PosixResult.ENOTSUP;
        }
#endif
        info.options |= FuseFileInfoOptions.direct_io;
        return base.Open(path, ref info);
    }

#if NETSTANDARD2_1
    // MirrorFs.Create calls its own Open, bypassing the append check above.
    PosixResult IFuseOperations.Create(ReadOnlyNativeMemory<byte> path, int mode, ref FuseFileInfo info)
        => Open(path, ref info);

    PosixResult IFuseOperations.GetAttr(ReadOnlyNativeMemory<byte> path, out FuseFileStat stat, ref FuseFileInfo info)
    {
        if (info.Context is not FileStream stream)
        {
            return base.GetAttr(path, out stat, ref info);
        }

        // After ftruncate libfuse queries the open file. Its name may already
        // refer to another file. All fixtures are writable regular files.
        lock (stream)
        {
            stat = new()
            {
                st_mode = FileAttributes.Normal.ToPosixFileMode(),
                st_size = stream.Length
            };
        }

        return PosixResult.Success;
    }
#endif
}