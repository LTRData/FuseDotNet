namespace FuseDotNet;

/// <summary>A copy of the caller information for one FUSE request.</summary>
/// <remarks>
/// Obtained with <see cref="Fuse.TryGetContext"/>. This is independent of the per-handle
/// state stored in <see cref="FuseFileInfo.Context"/>. The kernel can report zero IDs
/// across namespace boundaries.
/// </remarks>
public readonly struct FuseContext
{
    internal FuseContext(uint uid, uint gid, int pid, uint umask)
    {
        Uid = uid;
        Gid = gid;
        Pid = pid;
        Umask = umask;
    }

    /// <summary>The caller's user ID.</summary>
    public uint Uid { get; }

    /// <summary>The caller's group ID. Supplementary groups are not included.</summary>
    public uint Gid { get; }

    /// <summary>The requesting thread ID on Linux or process ID on FreeBSD.</summary>
    public int Pid { get; }

    /// <summary>
    /// The caller's creation mask when supplied by the request, otherwise zero.
    /// The kernel normally applies this mask to the requested mode before dispatch.
    /// </summary>
    public uint Umask { get; }
}