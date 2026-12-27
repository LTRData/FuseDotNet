using FuseDotNet;
using LTRData.Extensions.Native.Memory;
using MirrorFs;
using System.Runtime.Versioning;

if (!OperatingSystem.IsLinux() || args.Length != 3)
{
    return 2;
}

using var operations = new DirectIoMirror(args[0], args[2] == "allow");
operations.Mount(["live-test", "-f", "-s", args[1]]);
return 0;

[SupportedOSPlatform("linux")]
internal sealed class DirectIoMirror(string root, bool allowMmap) : MirrorFsOperations(root), IFuseOperations
{
    public new void Init(ref FuseConnInfo info, ref FuseConfig config)
    {
        base.Init(ref info, ref config);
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
        info.options |= FuseFileInfoOptions.direct_io;
        return base.Open(path, ref info);
    }
}