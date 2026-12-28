using FuseDotNet.Native;
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

#pragma warning disable 649,169

namespace FuseDotNet;

/// <summary>File-specific FUSE options, independent of the loaded library's bitfield order.</summary>
[Flags]
public enum FuseFileInfoOptions : uint
{
    none = 0x0,

    /** In case of a write operation indicates if this was caused by a
        writepage */
    write_page = 0x1,

    /** Can be filled in by open, to use direct I/O on this file.
           Introduced in version 2.4 */
    direct_io = 0x2,

    /** Can be filled in by open, to indicate, that cached file data
        need not be invalidated.  Introduced in version 2.4 */
    keep_cache = 0x4,

    /** Indicates a flush operation.  Set in flush operation, also
        maybe set in highlevel lock operation and lowlevel release
        operation.  Introduced in version 2.6 */
    flush = 0x8,

    /** Can be filled in by open, to indicate that the file is not
    seekable.  Introduced in version 2.8 */
    nonseekable = 0x10,

    /** Indicates that flock locks for this file should be
       released.  If set, lock_owner shall contain a valid value.
       May only be set in ->release().  Introduced in version
       2.9 */
    flock_release = 0x20,

    /** Can be filled in by opendir. It signals the kernel to
        enable caching of entries returned by readdir().  Has no
        effect when set in other contexts (in particular it does
        nothing when set by open()). */
    cache_readdir = 0x40,

    /** Can be filled in by open, to indicate that flush is not needed
	    on close. */
    noflush = 0x80,

    /// <summary>Allow parallel direct writes on this file (libfuse 3.14.1 or later).</summary>
    parallel_direct_writes = 0x100
}

/// <summary>File information borrowed from libfuse for the duration of a callback.</summary>
/// <remarks>Only the prefix through poll_events is exposed. Never retain a reference after return.</remarks>
#if NET5_0_OR_GREATER
[SupportedOSPlatform("linux")]
[SupportedOSPlatform("freebsd")]
#endif
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct FuseFileInfo
{
    /** Open flags. Available in open(), create() and release(). */
    public readonly PosixOpenFlags flags;

    private uint nativeOptions;
    private readonly uint padding2;
    private readonly uint padding3;

    internal FuseFileInfo(PosixOpenFlags flags, uint options, long handle, ulong owner, uint events)
    {
        this.flags = flags;
        nativeOptions = options;
        fh = handle;
        lock_owner = owner;
        poll_events = events;
    }

    internal readonly uint RawOptions => nativeOptions;
    internal readonly long RawHandle => fh;

    /// <summary>Per-file options. Unrecognized native bits are left untouched.</summary>
    /// <remarks>Configure libfuse lookup before first access. The native layout is initialized once.</remarks>
    /// <exception cref="TypeInitializationException">
    /// Native layout initialization failed. The runtime caches the failure even if a later
    /// <see cref="Fuse.CallMain"/> succeeds. Correct the configuration and restart the application.
    /// </exception>
    /// <exception cref="NotSupportedException">The loaded libfuse does not support a requested option.</exception>
    public FuseFileInfoOptions options
    {
        readonly get
        {
            var bits = nativeOptions & Layout.Mask;
            // 3.14.1–3.16 inserted parallel_direct_writes before flush instead of after noflush.
            return (FuseFileInfoOptions)(Layout.Shifted
                ? (bits & 7) | ((bits & 8) << 5) | ((bits & 0x1F0) >> 1)
                : bits);
        }
        set
        {
            var bits = (uint)value;
            if ((bits & ~Layout.Mask) != 0)
            {
                throw new NotSupportedException($"Unsupported file options for libfuse {Layout.Version}: {value}");
            }

            var mapped = Layout.Shifted
                ? (bits & 7) | ((bits & 0x100) >> 5) | ((bits & 0xF8) << 1)
                : bits;
            nativeOptions = (nativeOptions & ~Layout.Mask) | mapped;
        }
    }

    // fuse_version() omits the patch level, which is essential for distinguishing 3.14.0 and 3.14.1.
    internal static class Layout
    {
        internal static readonly Version Version;
        internal static readonly bool Shifted;
        internal static readonly uint Mask;
        internal static readonly bool Compact;

        private static Version GetVersion()
        {
            var text = Marshal.PtrToStringAnsi(LibFuse.Instance.PackageVersion);
            if (!System.Version.TryParse(text?.Split('-', '+')[0], out var version) || version.Major != 3 || (version.Minor == 14 && version.Build < 0))
            {
                throw new PlatformNotSupportedException($"Unrecognized libfuse package version '{text}'.");
            }

            return version;
        }

        static Layout()
        {
            var version = GetVersion();
            Version = version;
            Shifted = version >= new Version(3, 14, 1) && version.Minor < 17;
            Mask = version.Minor < 5 ? 0x3Fu
                : version.Minor < 11 ? 0x7Fu
                : version < new Version(3, 14, 1) ? 0xFFu
                : 0x1FFu;
            // On i386, 64-bit integers have four-byte alignment. Before 3.17 there
            // was no explicit padding3 and fh started at byte 12 instead of 16.
            Compact = RuntimeInformation.ProcessArchitecture == Architecture.X86 && version.Minor < 17;
        }
    }

    /** File handle.  May be filled in by filesystem in open().
        Available in all other file operations */
    private long fh;

    /** Lock owner id.  Available in locking operations and flush */
    public ulong lock_owner;

    /** Requested poll events.  Available in ->poll.  Only set on kernels
    which support it.  If unsupported, this field is set to zero. */
    public readonly uint poll_events;

    /// <summary>
    /// Gets or sets context that can be used to carry information between operation.
    /// The Context can carry whatever type like <c><see cref="FileStream"/></c>, <c>struct</c>, <c>int</c>,
    /// or internal reference that will help the implementation understand the request context of the event.
    /// </summary>
    public object? Context
    {
        readonly get
        {
            if (fh != 0)
            {
                var gch = (GCHandle)(nint)fh;
                if (gch.IsAllocated)
                {
                    return gch.Target;
                }
            }

            return null;
        }

        set
        {
            if (fh != 0)
            {
                ((GCHandle)(nint)fh).Free();
                fh = 0;
            }

            if (value != null)
            {
                fh = (nint)GCHandle.Alloc(value);
            }
        }
    }

    /// <summary>Returns a string that represents the current object.</summary>
    /// <returns>A string that represents the current object.</returns>
    public override readonly string ToString()
        => FormatProviders.FuseFormat($"{{Context = {Context}, Options = {options}, Flags = {flags}, FileHandle = 0x{fh:X}}}");
}