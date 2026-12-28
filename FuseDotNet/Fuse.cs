#define CONSOLE_LOGGER

using FuseDotNet.Extensions;
using FuseDotNet.Logging;
using FuseDotNet.Native;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

#pragma warning disable IDE0079 // Remove unnecessary suppression

namespace FuseDotNet;

/// <summary>
/// Helper and extension methods to %Fuse.
/// </summary>
#if NET5_0_OR_GREATER
[SupportedOSPlatform("linux")]
[SupportedOSPlatform("freebsd")]
#endif
public static class Fuse
{
#if NETSTANDARD2_1_OR_GREATER || NETCOREAPP
    public static nint StringToCoTaskMemUTF8(string? arg)
        => Marshal.StringToCoTaskMemUTF8(arg);
#else
    public static unsafe nint StringToCoTaskMemUTF8(string? arg)
    {
        if (arg == null)
        {
            return 0;
        }

        var utf8bufferLength = Encoding.UTF8.GetByteCount(arg) + 1;
        var ptr = Marshal.AllocCoTaskMem(utf8bufferLength);
        var bytes = new Span<byte>((byte*)ptr, utf8bufferLength);

        fixed (char* argptr = arg)
        {
            var utf8ByteCount = Encoding.UTF8.GetBytes(argptr, arg.Length, (byte*)ptr, utf8bufferLength);
            bytes[utf8ByteCount] = 0;
        }

        return ptr;
    }
#endif

    public static void FreeCoTaskMemUTF8(nint ptr)
    {
        if (ptr != 0)
        {
            Marshal.FreeCoTaskMem(ptr);
        }
    }

    /// <summary>
    /// Copies the calling user's credentials and creation mask for the current filesystem request.
    /// </summary>
    /// <param name="context">A snapshot that can be used after the callback, or the default value on failure.</param>
    /// <returns>
    /// <see langword="false"/> outside a request on this thread, during initialization, destruction or
    /// delayed writeback, if libfuse supplies no context, or if the user, group and caller IDs are all zero.
    /// </returns>
    /// <remarks>
    /// Call on the callback thread before awaiting or scheduling work. Linux can omit all three IDs
    /// during file and directory release and hidden-file cleanup. A root request with a nonzero PID
    /// is available. Even on success, individual IDs can be unavailable across namespace boundaries.
    /// </remarks>
    public static bool TryGetContext(out FuseContext context)
        => RequestScope.TryGetContext(out context);

    /// <summary>
    /// Call %Fuse without file system operations. Useful for example to list available command line
    /// switches, version etc.
    /// </summary>
    /// <remarks>
    /// On Linux, a <see cref="DllNotFoundException"/> for <c>fuse3</c> also triggers lookup of
    /// <c>libfuse3.so.4</c> and <c>libfuse3.so.3</c>, even when thrown by a custom resolver.
    /// Set <c>AppContext.SetSwitch("FuseDotNet.DisableLibFuseFallback", true)</c> before first use
    /// to keep only the original import name.
    /// </remarks>
    /// <param name="args">Command line arguments to pass to fuse_main().</param>
    /// <returns>The exit status returned by libfuse.</returns>
    public static FuseMainResult CallMain(IEnumerable<string> args)
        => RunMain(args, null);

    private static FuseMainResult RunMain(IEnumerable<string> args, FuseOperations? operations)
    {
        var arguments = args as string[] ?? args.ToArray();
        // Keep argv[argc] NULL, including when there are no options.
        var argv = new nint[arguments.Length + 1];
        try
        {
            for (var i = 0; i < arguments.Length; i++)
            {
                argv[i] = StringToCoTaskMemUTF8(arguments[i]);
            }

            return LibFuse.Instance.Main(arguments.Length, argv, operations,
                operations is null ? 0 : Marshal.SizeOf(operations), 0);
        }
        finally
        {
            GC.KeepAlive(operations);
            Array.ForEach(argv, FreeCoTaskMemUTF8);
        }
    }

    /// <summary>
    /// Mount a new %Fuse Volume.
    /// This function block until the device is unmounted.
    /// </summary>
    /// <param name="operations">Instance of <see cref="IFuseOperations"/> that will be called for each request made by the kernel.</param>
    /// <param name="args">Command line arguments to pass to fuse_main().</param>
    /// <param name="logger"><see cref="ILogger"/> that will log all FuseDotNet debug information.</param>
    /// <exception cref="FuseMountException">If libfuse returns a failure status.</exception>
    public static void Mount(this IFuseOperations operations, IEnumerable<string> args, ILogger? logger = null)
    {
        logger ??= new NullLogger();

        var fuseOperationProxy = new FuseOperationProxy(operations, logger, LibFuse.Instance.GetContext);

        var fuseOperations = new FuseOperations
        {
            getattr = fuseOperationProxy.getattr,
            readlink = fuseOperationProxy.readlink,
            mknod = null, // fuseOperationProxy.mknod,
            mkdir = fuseOperationProxy.mkdir,
            unlink = fuseOperationProxy.unlink,
            rmdir = fuseOperationProxy.rmdir,
            symlink = fuseOperationProxy.symlink,
            rename = fuseOperationProxy.rename,
            link = fuseOperationProxy.link,
            chmod = fuseOperationProxy.chmod,
            chown = fuseOperationProxy.chown,
            truncate = fuseOperationProxy.truncate,
            open = fuseOperationProxy.open,
            read = fuseOperationProxy.read,
            write = fuseOperationProxy.write,
            statfs = fuseOperationProxy.statfs,
            flush = fuseOperationProxy.flush,
            release = fuseOperationProxy.release,
            fsync = fuseOperationProxy.fsync,
            setxattr = null, // fuseOperationProxy.setxattr,
            getxattr = null, // fuseOperationProxy.getxattr,
            listxattr = null, // fuseOperationProxy.listxattr,
            removexattr = null, // fuseOperationProxy.removexattr,
            opendir = fuseOperationProxy.opendir,
            readdir = fuseOperationProxy.readdir,
            releasedir = fuseOperationProxy.releasedir,
            fsyncdir = fuseOperationProxy.fsyncdir,
            init = fuseOperationProxy.init,
            destroy = fuseOperationProxy.destroy,
            access = fuseOperationProxy.access,
            create = fuseOperationProxy.create,
            @lock = null, // fuseOperationProxy.@lock,
            utimens = fuseOperationProxy.utimens,
            bmap = null, // fuseOperationProxy.bmap,
            ioctl = fuseOperationProxy.ioctl,
            poll = null, // fuseOperationProxy.poll,
            write_buf = null, // fuseOperationProxy.write_buf,
            read_buf = null, // fuseOperationProxy.read_buf,
            flock = null, // fuseOperationProxy.flock,
            fallocate = fuseOperationProxy.fallocate,
            copy_file_range = null, // fuseOperationProxy.copy_file_range
            lseek = null, // fuseOperationProxy.lseek
        };

        var status = RunMain(args, fuseOperations);
        if (status != FuseMainResult.Success)
        {
            throw new FuseMountException(status);
        }
    }

    public static void Unmount(string dir)
    {
        if (!TryUnmount(dir, out var result))
        {
            throw new PosixException(result);
        }
    }

    public static bool TryUnmount(string dir, out PosixResult result)
    {
        int rc;

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
        {
            rc = NativeMethods.umount(dir);
        }
        else if (FuseHelper.IsFreeBsd)
        {
            rc = NativeMethods.unmount(dir, 0);
        }
        else
        {
            throw new PlatformNotSupportedException();
        }

        if (rc == 0)
        {
            result = PosixResult.Success;
            return true;
        }

        result = Marshal.GetLastWin32Error();
        return false;
    }
}