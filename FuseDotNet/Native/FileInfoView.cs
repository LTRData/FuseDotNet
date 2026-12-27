using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace FuseDotNet.Native;

/// <summary>Borrow file information directly except on the older i386 ABI.</summary>
/// <remarks>
/// Before libfuse 3.17 the i386 structure ended at byte 32. The managed prefix
/// is 36 bytes, so it cannot safely alias that shorter structure. Only that ABI
/// needs stack storage. The raw handle is borrowed, never duplicated or freed here.
/// </remarks>
#if NET5_0_OR_GREATER
[SupportedOSPlatform("linux")]
[SupportedOSPlatform("freebsd")]
#endif
internal readonly unsafe ref struct FileInfoView
{
    private readonly CompactInfo* compact;

    internal FuseFileInfo* Pointer { get; }

    internal ref FuseFileInfo Required
    {
        get
        {
            if (Pointer == null)
            {
                throw new System.ArgumentNullException(nameof(Pointer));
            }

            return ref *Pointer;
        }
    }

    internal FileInfoView(nint source, FuseFileInfo* scratch)
        : this(source, scratch, sizeof(nint) == 4 && FuseFileInfo.Layout.Compact)
    {
    }

    internal FileInfoView(nint source, FuseFileInfo* scratch, bool useCompactLayout)
    {
        if (source == 0 || !useCompactLayout)
        {
            compact = null;
            Pointer = (FuseFileInfo*)source;
            return;
        }

        compact = (CompactInfo*)source;
        Pointer = scratch;
        *scratch = new(compact->Flags, compact->Options, compact->Handle, compact->Owner, compact->Events);
    }

    public void Dispose()
    {
        if (compact != null)
        {
            compact->Options = Pointer->RawOptions;
            compact->Handle = Pointer->RawHandle;
            compact->Owner = Pointer->lock_owner;
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct CompactInfo
    {
        internal PosixOpenFlags Flags;
        internal uint Options;
        private uint padding;
        internal long Handle;
        internal ulong Owner;
        internal uint Events;
    }
}