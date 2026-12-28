using FuseDotNet.Extensions;
using System;
using System.Runtime.InteropServices;

namespace FuseDotNet.Native;

// libfuse reuses thread-local storage after dispatch. Only call its accessor
// while handling a request on this thread. Never flow it with ExecutionContext.
internal readonly ref struct RequestScope
{
    [ThreadStatic]
    private static Func<nint>? current;

    private readonly Func<nint>? previous;

    internal RequestScope(Func<nint>? getContext)
    {
        previous = current;
        current = getContext;
    }

    public void Dispose() => current = previous;

    internal static unsafe bool TryGetContext(out FuseContext context)
    {
        var native = (NativeContext*)(current?.Invoke() ?? 0);
        // Linux omits credentials on release. libfuse can reuse that context to
        // remove an open-but-unlinked file. A root request can still have a PID.
        if (native == null || (native->Uid == 0 && native->Gid == 0 && native->Pid == 0))
        {
            context = default;
            return false;
        }

        context = new(native->Uid, native->Gid, native->Pid,
            FuseHelper.IsFreeBsd ? native->Umask.FreeBsd : native->Umask.Linux);
        return true;
    }

    // struct fuse_context in fuse.h. Natural pointer alignment accounts for
    // the padding before private_data on 64-bit platforms.
    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeContext
    {
        private nint fuse;
        internal uint Uid;
        internal uint Gid;
        internal int Pid;
        private nint privateData;
        internal Mode Umask;
    }

    // FreeBSD's mode_t occupies only the first two bytes of this slot.
    [StructLayout(LayoutKind.Explicit)]
    internal struct Mode
    {
        [FieldOffset(0)] internal uint Linux;
        [FieldOffset(0)] internal ushort FreeBsd;
    }
}