using FuseDotNet;
using FuseDotNet.Extensions;
using FuseDotNet.Logging;
using FuseDotNet.Native;
using LTRData.Extensions.Native.Memory;
using System.Runtime.InteropServices;
#if NETCOREAPP
using System.Runtime.Versioning;

[SupportedOSPlatform("linux")]
[SupportedOSPlatform("freebsd")]
#endif
internal static partial class Program
{
    private static int assertions;

    private static unsafe void Main(string[] args)
    {
        if (args is ["--binding", var mode, var version])
        {
            CheckBinding(mode, version);
            return;
        }

        Console.WriteLine($"OS {RuntimeInformation.OSArchitecture}, process {RuntimeInformation.ProcessArchitecture}, pointer size {IntPtr.Size}");
        if (Environment.GetEnvironmentVariable("REQUIRE_I386_ON_X64") == "1")
        {
            Equal(Architecture.X64, RuntimeInformation.OSArchitecture, "x64 host");
            Equal(Architecture.X86, RuntimeInformation.ProcessArchitecture, "i386 process");
            Equal(4, IntPtr.Size, "32-bit pointers");
        }

        // Check the buffer sizes before a callback writes into either native structure.
        var timeBits = 8 * (int)Native.TimeSize();
        Console.WriteLine($"Native time_t {timeBits} bits, stat {Native.StatSize()} bytes, timespec {Native.timespec_size()} bytes");
        if (Environment.GetEnvironmentVariable("I386_TIME_BITS") is { } i386Bits)
        {
            Equal(Architecture.X86, RuntimeInformation.ProcessArchitecture, "i386 time ABI process");
            Equal(i386Bits, timeBits.ToString(), "expected i386 time ABI");
        }

        if (Environment.GetEnvironmentVariable("ARM32_TIME_BITS") is { } expectedBits)
        {
            Equal(Architecture.Arm, RuntimeInformation.ProcessArchitecture, "ARM32 process");
            Equal(4, IntPtr.Size, "32-bit pointers");
            Equal(expectedBits, timeBits.ToString(), "expected ARM32 time ABI");
        }

        if (Environment.GetEnvironmentVariable("REQUIRE_MUSL_TIME64") == "1")
        {
            Equal(4, IntPtr.Size, "musl 32-bit process");
            Equal(64, timeBits, "musl time64");
            Equal((nuint)(RuntimeInformation.ProcessArchitecture == Architecture.X86 ? 144 : 152), Native.StatSize(), "musl stat with appended times");
        }

        Equal(Native.StatSize(), (nuint)FuseFileStat.NativeStructSize, "native stat size");
        Equal(Native.StatVfsSize(), (nuint)FuseVfsStat.NativeStructSize, "native statvfs size");
        Equal(timeBits == 32, FuseFileStat.UsesTime32, "libfuse and shim time ABI");

        string[] fields = ["set_gid", "gid", "set_uid", "uid", "set_mode", "umask",
            "entry_timeout", "negative_timeout", "attr_timeout", "intr", "intr_signal",
            "remember", "hard_remove", "use_ino", "readdir_ino", "direct_io", "kernel_cache", "auto_cache"];

        Equal((nuint)Marshal.SizeOf<FuseConfig>(), Native.config_prefix_size(), "configuration prefix size");
        for (var i = 0; i < fields.Length; i++)
        {
            Equal((nuint)Marshal.OffsetOf<FuseConfig>(fields[i]).ToInt32(), Native.config_offset((uint)i), fields[i]);
        }

        var operations = new TestOperations();
        var proxy = new FuseOperationProxy(operations, new NullLogger(), null);
        Equal(0, Native.InvokeLink(proxy.link), "hard link result");
        Equal("/existing", operations.LinkSource, "hard link source");
        Equal("/new", operations.LinkTarget, "hard link destination");
        var info = new FuseFileInfo();
        Equal(-PosixResult.ENOTSUP, proxy.open(0, (nint)(&info)), "unsupported option fails only this open");
        Equal(PosixResult.ENOSYS, new NotImplementedException().ToPosixResult(), "missing callback remains ENOSYS");
        Equal(0, Native.InvokeStatFs(proxy.statfs), "statfs field offsets and 64-bit block count");
        Equal(-(int)PosixResult.EEXIST, Native.invoke_rename(proxy.rename, 1), "no-replace result");
        Equal("destination", operations.Files["/to"], "no-replace preserves destination");
        Equal(FuseRenameFlags.NoReplace, operations.LastFlags, "no-replace flag forwarded");
        Equal(0, Native.invoke_rename(proxy.rename, 2), "exchange result");
        Equal("destination", operations.Files["/from"], "exchange source");
        Equal("source", operations.Files["/to"], "exchange destination");
        Equal(FuseRenameFlags.Exchange, operations.LastFlags, "exchange flag forwarded");
        Equal(0, Native.invoke_rename(proxy.rename, 0), "ordinary rename");
        Equal("destination", operations.Files["/to"], "ordinary rename moves exchanged file");
        Equal(3, operations.RenameCalls, "rename dispatch count");
        foreach (var flags in new uint[] { 3, 4, 0x80000000 })
        {
            Equal(-(int)PosixResult.EINVAL, Native.invoke_rename(proxy.rename, flags), "invalid flags rejected");
        }
        Equal(3, operations.RenameCalls, "invalid flags never dispatched");
        operations.ThrowOnRename = true;
        Equal(-(int)PosixResult.EACCES, Native.invoke_rename(proxy.rename, 0), "exception translated at native boundary");

        CheckContext();
        CheckMainResults();
        CheckCapabilities();
        CheckInit(new TestOperations());
        CheckUTime();
        CheckFileInfoDispatch();
        CheckCompactLayout();
        Console.WriteLine($"PASS: {assertions} callback and native-layout assertions");
    }

    private static unsafe void CheckCompactLayout()
    {
        // Model the pre-3.17 i386 ABI on every host and guard the end at byte 32.
        var raw = stackalloc uint[9] { 2, 0, 0xDEADBEEF, 0, 0, 123, 0, 456, 0x12345678 };
        var context = new object();
        FuseFileInfo scratch;
        using (var view = new FileInfoView((nint)raw, &scratch, useCompactLayout: true))
        {
            Equal(2, (int)view.Pointer->flags, "compact flags");
            Equal(456u, view.Pointer->poll_events, "compact events");
            Equal(123UL, view.Pointer->lock_owner, "compact owner");
            view.Pointer->lock_owner = 42;
            view.Pointer->options = FuseFileInfoOptions.direct_io;
            view.Pointer->Context = context;
        }

        using (var view = new FileInfoView((nint)raw, &scratch, useCompactLayout: true))
        {
            Equal(context, view.Pointer->Context, "compact handle survives callback");
            view.Pointer->Context = null;
        }

        Equal(2u, raw[1], "compact options");
        Equal(0xDEADBEEFu, raw[2], "compact padding");
        Equal(0u, raw[3] | raw[4], "compact handle freed");
        Equal(42u, raw[5], "compact lock owner write-back");
        Equal(0x12345678u, raw[8], "compact tail guard");
    }

    private static unsafe void CheckFileInfoDispatch()
    {
        using var operations = new TestOperations();
        var proxy = new FuseOperationProxy(operations, new NullLogger(), null);
        var table = new FuseOperations
        {
            getattr = proxy.getattr,
            chmod = proxy.chmod,
            chown = proxy.chown,
            truncate = proxy.truncate,
            utimens = proxy.utimens
        };
        var info = new FuseFileInfo { Context = operations };
        var handleOffset = FuseFileInfo.Layout.Compact ? 12 : 16;
        var raw = stackalloc byte[64];
        new Span<byte>(raw, 64).Clear();
        Marshal.WriteInt64((nint)raw, handleOffset, info.RawHandle);
        try
        {
            string[] names = ["GetAttr", "ChMod", "ChOwn", "Truncate", "UTime"];
            var calls = 0;
            for (var index = 0; index < names.Length; index++)
            {
                foreach (var pointer in new nint[] { 0, (nint)raw })
                {
                    foreach (var fail in new[] { false, true })
                    {
                        operations.ThrowOnMetadata = fail;
                        var expected = fail ? -(int)PosixResult.EACCES : 0;
                        var omitPath = pointer != 0 && !fail;
                        Equal(expected, Native.InvokeMetadata(table, index, pointer, omitPath ? 1 : 0), names[index]);
                        Equal(++calls, operations.MetadataCalls, "one callback even on failure");
                        Equal(names[index], operations.LastOperation, "correct operation");
                        Equal(pointer != 0, operations.SawFileInfo, "correct overload");
                        Equal(omitPath ? "" : "/file", operations.LastPath, "optional path");
                        Equal(pointer == 0 ? 0L : calls, Marshal.ReadInt64((nint)raw, handleOffset + 8), "native write-back");
                        Marshal.WriteInt64((nint)raw, handleOffset + 8, 0);
                    }
                }
            }

            operations.ThrowOnMetadata = false;
            if (FuseFileStat.UsesTime32)
            {
                operations.FileSeconds = (long)int.MaxValue + 1;
                Equal(-LinuxResult.EOVERFLOW, Native.InvokeMetadata(table, 0, 0, 0), "unrepresentable time32 timestamp");
                operations.FileSeconds = (long)int.MinValue - 1;
                Equal(-LinuxResult.EOVERFLOW, Native.InvokeMetadata(table, 0, 0, 0), "timestamp below time32 range");
            }

            for (var i = 0; i < 100; i++)
            {
                _ = proxy.truncate(0, 0x100000002, (nint)raw);
            }

            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 1000; i++)
            {
                _ = proxy.truncate(0, 0x100000002, (nint)raw);
            }
            Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before, "allocation-free handle dispatch");
        }
        finally
        {
            info.Context = null;
        }
    }

    private static void CheckUTime()
    {
        var type = FuseFileStat.UsesTime32 ? typeof(TimeSpec32) : typeof(TimeSpec);
        Equal(Native.timespec_size(), (nuint)Marshal.SizeOf(type), "native timespec size");
        Equal(Native.timespec_offset(0), (nuint)Marshal.OffsetOf(type, FuseFileStat.UsesTime32 ? nameof(TimeSpec32.Seconds) : nameof(TimeSpec.tv_sec)).ToInt32(), "tv_sec offset");
        Equal(Native.timespec_offset(1), (nuint)Marshal.OffsetOf(type, FuseFileStat.UsesTime32 ? nameof(TimeSpec32.Nanoseconds) : nameof(TimeSpec.tv_nsec)).ToInt32(), "tv_nsec offset");

        var first = new TimeSpec(100, 1);
        var second = new TimeSpec(100, 2);
        Equal(true, first < second && second > first, "order by nanoseconds within one millisecond");
        Equal(2, new SortedSet<TimeSpec> { first, second, first }.Count, "ordering agrees with equality");
        Equal(true, new TimeSpec(long.MinValue, 999999999) < new TimeSpec(long.MaxValue, 0), "order without millisecond overflow");

        var current = TimeSpec.Now(out var timestamp);
        Equal(current, timestamp, "current timestamp returned and stored");
        Equal(true, current.tv_sec > 0 && current.tv_nsec is >= 0 and < 1000000000, "valid current time");

        var now = Native.utime_now();
        var omit = Native.utime_omit();
        nint[] nanoseconds = [now, omit, 123456789];
        var operations = new TestOperations();
        var proxy = new FuseOperationProxy(operations, new NullLogger(), null);
        var info = new FuseFileInfo();
        var calls = 0;

        // tv_sec has no meaning for UTIME_NOW/UTIME_OMIT, even outside DateTime's range.
        long[] seconds = FuseFileStat.UsesTime32
            ? [0, int.MinValue, int.MaxValue]
            : [0, long.MinValue, long.MaxValue];
        foreach (var ignoredSeconds in seconds)
        {
            foreach (var atimeNsec in nanoseconds)
            {
                foreach (var mtimeNsec in nanoseconds)
                {
                    var atimeSec = atimeNsec == now || atimeNsec == omit ? ignoredSeconds : 1700000000;
                    var mtimeSec = mtimeNsec == now || mtimeNsec == omit ? ignoredSeconds : ModificationSeconds;
                    Equal(0, Native.invoke_utimens(proxy.utimens, atimeSec, atimeNsec, mtimeSec, mtimeNsec, ref info), "utimens result");
                    Equal(++calls, operations.UTimeCalls, "utimens dispatched exactly once");
                    Equal("/file", operations.LastUTimePath, "utimens path");
                    CheckTimeSpec(operations.LastAtime, atimeSec, atimeNsec, now, omit);
                    CheckTimeSpec(operations.LastMtime, mtimeSec, mtimeNsec, now, omit);
                }
            }
        }
    }

    private static long ModificationSeconds => FuseFileStat.UsesTime32 ? 1700000000 : 4102444800L;

    private static void CheckTimeSpec(TimeSpec actual, long seconds, nint nanoseconds, nint now, nint omit)
    {
        Equal(seconds, actual.tv_sec, "native seconds preserved");
        Equal(nanoseconds, actual.tv_nsec, "native nanoseconds preserved");
        Equal(nanoseconds == now, actual.IsPseudoNow, "native UTIME_NOW recognized");
        Equal(nanoseconds == omit, actual.IsOmit, "native UTIME_OMIT recognized");
        if (nanoseconds == now)
        {
            var before = DateTimeOffset.UtcNow;
            var converted = actual.ToDateTime();
            Equal(true, converted >= before && converted <= DateTimeOffset.UtcNow, "UTIME_NOW ignores seconds and resolves to now");
        }
        else if (nanoseconds != omit)
        {
            var expected = DateTimeOffset.FromUnixTimeMilliseconds((seconds * 1000) + ((long)nanoseconds / 1000000));
            Equal(expected, actual.ToDateTime(), "explicit timestamp keeps millisecond conversion");
        }
    }

    private static void CheckMainResults()
    {
        FuseMainResult[] statuses =
        [
            FuseMainResult.Success, FuseMainResult.InvalidArguments, FuseMainResult.NoMountPoint,
            FuseMainResult.SetupFailed, FuseMainResult.MountFailed, FuseMainResult.DaemonizeFailed,
            FuseMainResult.SignalHandlersFailed, FuseMainResult.RuntimeError, FuseMainResult.LoopError
        ];
        for (var i = 0; i < statuses.Length; i++)
        {
            Equal(i, (int)statuses[i], "libfuse exit code");
            if (i != 0)
            {
                var error = new FuseMountException(statuses[i]);
                Equal(statuses[i], error.Result, "typed exit code");
                Equal(true, error.Message.Contains($"code {i}:"), "numeric exit code");
                Equal(true, error.Message.Contains("standard error"), "native diagnostic hint");
                Equal(false, error.Message.Contains("Unknown"), "recognized error");
            }
        }

        var unknown = new FuseMountException((FuseMainResult)1234);
        Equal(1234, (int)unknown.Result, "unknown status preserved");
        Equal(true, unknown.Message.Contains("1234: Unknown"), "unknown status message");
        Equal(PosixResult.EIO, unknown.ToPosixResult(), "mount status cannot become a callback errno");
        Equal(PosixResult.EACCES, new PosixException(PosixResult.EACCES).ToPosixResult(), "POSIX errors unchanged");

        // All failure cases stop before fuse_mount, even on a host with /dev/fuse.
        Equal(FuseMainResult.Success, Fuse.CallMain(["test", "--version"]), "version query");
        Equal(FuseMainResult.InvalidArguments, Fuse.CallMain(["test", "-f", "/dev/null/invalid"]), "bad mount point");
        Equal(FuseMainResult.NoMountPoint, Fuse.CallMain(["test", "-f"]), "missing mount point");
        using var operations = new TestOperations();
        try
        {
            operations.Mount(["test", "-f", "--no-such-option", Path.GetTempPath()]);
            throw new InvalidOperationException("Mount should have rejected the option");
        }
        catch (FuseMountException ex)
        {
            Equal(FuseMainResult.SetupFailed, ex.Result, "Mount reports the libfuse setup status");
        }

        using var service = new FuseService(new TestOperations(), ["test", "-f"]);
        Exception? failure = null;
        var stopped = false;
        service.Error += (_, args) => failure = args.Exception;
        service.Stopped += (_, _) => stopped = true;
        service.Start();
        Equal(true, service.WaitForExit(TimeSpan.FromSeconds(10)), "failed service exits");
        Equal(true, failure is FuseMountException { Result: FuseMainResult.NoMountPoint }, "typed service error");
        Equal(false, stopped, "failure does not report a normal stop");
    }

    private static void CheckCapabilities()
    {
        (uint Bit, FuseCapabilities Flag)[] values =
        [
            (21, FuseCapabilities.HandleKillPrivV2),
            (26, FuseCapabilities.ExpireOnly),
            (27, FuseCapabilities.SetXAttrExt),
            (28, FuseCapabilities.DirectIoAllowMmap),
            (29, FuseCapabilities.Passthrough),
            (30, FuseCapabilities.NoExportSupport),
            (31, FuseCapabilities.OverIoUring),
        ];

        foreach (var (bit, flag) in values)
        {
            Equal(1u << (int)bit, (uint)flag, flag.ToString());
            var native = Native.Capability(bit);
            if (native != 0)
            {
                Equal(native, (uint)flag, $"native {flag}");
            }
        }
    }

    private static unsafe void CheckInit(TestOperations operations)
    {
        var buffer = Enumerable.Repeat((byte)0xA5, checked((int)Native.config_size() + 16)).ToArray();
        var proxy = new FuseOperationProxy(operations, new NullLogger(), null);
        var conn = new FuseConnInfo { max_write = 123 };
        Native.SetCapable(ref conn, (1u << 28) | (1u << 31));
        fixed (byte* bufferPtr = buffer)
        {
            var ptr = bufferPtr + 8;
            *(FuseConfig*)ptr = new() { entry_timeout = 1.25, attr_timeout = 2.5, auto_cache = 1 };
            var before = buffer.ToArray();
            Equal((nint)0, Native.invoke_init(proxy.init, ref conn, (nint)ptr), "init private data");
            Equal(777u, conn.max_write, "connection write-back");
            Equal(0x90000000u, Native.GetWant(ref conn), "only advertised bits requested, including bit 31");
            Equal(1, operations.InitCalls, "configured init dispatched exactly once");
            Equal(1.25, operations.InitialEntryTimeout, "existing native configuration received");
            Equal(1, ((FuseConfig*)ptr)->hard_remove, "hard_remove write-back");
            Equal(0.5, ((FuseConfig*)ptr)->attr_timeout, "timeout write-back");
            Equal(1, ((FuseConfig*)ptr)->auto_cache, "unmodified prefix field preserved");
            Equal(true, buffer.AsSpan(0, 8).SequenceEqual(before.AsSpan(0, 8)), "leading guard unchanged");
            var tail = 8 + Marshal.SizeOf<FuseConfig>();
            Equal(true, buffer.AsSpan(tail).SequenceEqual(before.AsSpan(tail)), "unrepresented native tail and guard unchanged");
        }
    }

    private static void Equal<T>(T expected, T actual, string message)
    {
        assertions++;
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException($"{message}: expected {expected}, got {actual}");
        }
    }

    private static class Native
    {
        [DllImport("callback_tests", EntryPoint = "context_size", CallingConvention = CallingConvention.Cdecl)]
        internal static extern nuint ContextSize();
        [DllImport("callback_tests", EntryPoint = "test_context", CallingConvention = CallingConvention.Cdecl)]
        internal static extern nint TestContext(int pid, uint uid = 0xF1234567u, uint gid = 0x87654321u);
        [DllImport("callback_tests", EntryPoint = "stat_size", CallingConvention = CallingConvention.Cdecl)]
        internal static extern nuint StatSize();
        [DllImport("callback_tests", EntryPoint = "statvfs_size", CallingConvention = CallingConvention.Cdecl)]
        internal static extern nuint StatVfsSize();
        [DllImport("callback_tests", EntryPoint = "invoke_link", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int InvokeLink(FuseOperations.fuse_f_link callback);
        [DllImport("callback_tests", EntryPoint = "invoke_statfs", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int InvokeStatFs(FuseOperations.fuse_f_statfs callback);
        [DllImport("callback_tests", EntryPoint = "capability", CallingConvention = CallingConvention.Cdecl)]
        internal static extern uint Capability(uint bit);
        [DllImport("callback_tests", EntryPoint = "set_capable", CallingConvention = CallingConvention.Cdecl)]
        internal static extern void SetCapable(ref FuseConnInfo info, uint bits);
        [DllImport("callback_tests", EntryPoint = "get_want", CallingConvention = CallingConvention.Cdecl)]
        internal static extern uint GetWant(ref FuseConnInfo info);
        [DllImport("callback_tests", CallingConvention = CallingConvention.Cdecl)]
        internal static extern nuint config_size();
        [DllImport("callback_tests", EntryPoint = "invoke_metadata", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int InvokeMetadata([In] FuseOperations table, int which, nint info, int omitPath);
        [DllImport("callback_tests", CallingConvention = CallingConvention.Cdecl)]
        internal static extern nuint config_prefix_size();
        [DllImport("callback_tests", CallingConvention = CallingConvention.Cdecl)]
        internal static extern nuint config_offset(uint index);
        [DllImport("callback_tests", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int invoke_rename(FuseOperations.fuse_f_rename callback, uint flags);
        [DllImport("callback_tests", CallingConvention = CallingConvention.Cdecl)]
        internal static extern nint invoke_init(FuseOperations.fuse_f_init callback, ref FuseConnInfo conn, nint config);
        [DllImport("callback_tests", CallingConvention = CallingConvention.Cdecl)]
        internal static extern nint utime_now();
        [DllImport("callback_tests", CallingConvention = CallingConvention.Cdecl)]
        internal static extern nint utime_omit();
        [DllImport("callback_tests", CallingConvention = CallingConvention.Cdecl)]
        internal static extern nuint timespec_size();
        [DllImport("callback_tests", EntryPoint = "time_size", CallingConvention = CallingConvention.Cdecl)]
        internal static extern nuint TimeSize();
        [DllImport("callback_tests", CallingConvention = CallingConvention.Cdecl)]
        internal static extern nuint timespec_offset(uint index);
        [DllImport("callback_tests", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int invoke_utimens(FuseOperations.fuse_f_utimens callback, long atimeSec, nint atimeNsec, long mtimeSec, nint mtimeNsec, ref FuseFileInfo info);
    }

    private sealed class TestOperations : IFuseOperations
    {
        public Action? OnCallback;
        public int RenameCalls;
        public int InitCalls;
        public FuseRenameFlags LastFlags;
        public double InitialEntryTimeout;
        public bool ThrowOnRename;

        public PosixResult Rename(ReadOnlyNativeMemory<byte> from, ReadOnlyNativeMemory<byte> to, FuseRenameFlags flags)
        {
            RenameCalls++;
            LastFlags = flags;
            if (ThrowOnRename)
            {
                throw new PosixException(PosixResult.EACCES);
            }
            var source = FuseHelper.GetString(from);
            var destination = FuseHelper.GetString(to);
            if (flags == FuseRenameFlags.NoReplace && Files.ContainsKey(destination))
            {
                return PosixResult.EEXIST;
            }
            if (flags == FuseRenameFlags.Exchange)
            {
                (Files[source], Files[destination]) = (Files[destination], Files[source]);
            }
            else
            {
                Files[destination] = Files[source];
                Files.Remove(source);
            }
            return PosixResult.Success;
        }

        public void Init(ref FuseConnInfo conn, ref FuseConfig config)
        {
            OnCallback?.Invoke();
            InitCalls++;
            InitialEntryTimeout = config.entry_timeout;
            conn.max_write = 777;
            conn.want |= conn.capable & (FuseCapabilities.DirectIoAllowMmap | FuseCapabilities.OverIoUring | FuseCapabilities.Passthrough);
            config.hard_remove = 1;
            config.attr_timeout = 0.5;
        }

        public int MetadataCalls;
        public bool ThrowOnMetadata;
        public bool SawFileInfo;
        public string LastOperation = "";
        public string LastPath = "";

        private PosixResult Record(string operation, ReadOnlyNativeMemory<byte> path, bool supplied = false)
        {
            MetadataCalls++;
            LastOperation = operation;
            LastPath = FuseHelper.GetString(path);
            SawFileInfo = supplied;
            return ThrowOnMetadata ? throw new PosixException(PosixResult.EACCES) : PosixResult.Success;
        }

        private PosixResult Record(string operation, ReadOnlyNativeMemory<byte> path, ref FuseFileInfo info)
        {
            if (info.Context != this)
            {
                return PosixResult.EBADF;
            }

            info.lock_owner = (ulong)MetadataCalls + 1;
            return Record(operation, path, supplied: true);
        }

        public int UTimeCalls;
        public string LastUTimePath = "";
        public TimeSpec LastAtime;
        public TimeSpec LastMtime;
        public Dictionary<string, string> Files = new() { ["/from"] = "source", ["/to"] = "destination" };

        public void Dispose() => OnCallback?.Invoke();
        public PosixResult OpenDir(ReadOnlyNativeMemory<byte> path, ref FuseFileInfo info) => PosixResult.ENOSYS;

        public long FileSeconds = ModificationSeconds;

        private FuseFileStat Attributes => new()
        {
            st_size = 0x100000002,
            st_blocks = 0x100000003,
            st_ino = 0x100000004,
            st_blksize = 4096,
            st_atim = new(-1750),
            st_mtim = new(FileSeconds, 123456789),
            st_ctim = new(42, 987654321)
        };

        public PosixResult GetAttr(ReadOnlyNativeMemory<byte> path, out FuseFileStat stat)
        {
            stat = Attributes;
            return Record(nameof(GetAttr), path);
        }

        public PosixResult GetAttr(ReadOnlyNativeMemory<byte> path, out FuseFileStat stat, ref FuseFileInfo info)
        {
            stat = Attributes;
            return Record(nameof(GetAttr), path, ref info);
        }

        public PosixResult Read(ReadOnlyNativeMemory<byte> path, NativeMemory<byte> buffer, long position, out int length, ref FuseFileInfo info) { length = 0; return PosixResult.ENOSYS; }
        public PosixResult ReadDir(ReadOnlyNativeMemory<byte> path, out IEnumerable<FuseDirEntry> entries, ref FuseFileInfo info, long offset, FuseReadDirFlags flags) { entries = []; return PosixResult.ENOSYS; }
        public PosixResult Open(ReadOnlyNativeMemory<byte> path, ref FuseFileInfo info)
        {
            info.options |= (FuseFileInfoOptions)0x80000000u;
            return PosixResult.Success;
        }
        public PosixResult Access(ReadOnlyNativeMemory<byte> path, PosixAccessMode mask) => PosixResult.ENOSYS;
        public PosixResult StatFs(ReadOnlyNativeMemory<byte> path, out FuseVfsStat stat)
        {
            stat = new() { f_bsize = 4096, f_blocks = 0x100000002, f_namemax = 255 };
            return PosixResult.Success;
        }
        public PosixResult FSyncDir(ReadOnlyNativeMemory<byte> path, bool data, ref FuseFileInfo info) => PosixResult.ENOSYS;
        public PosixResult ReadLink(ReadOnlyNativeMemory<byte> path, NativeMemory<byte> target) => PosixResult.ENOSYS;
        public PosixResult ReleaseDir(ReadOnlyNativeMemory<byte> path, ref FuseFileInfo info) => PosixResult.ENOSYS;
        public string LinkSource = "";
        public string LinkTarget = "";

        public PosixResult Link(ReadOnlyNativeMemory<byte> from, ReadOnlyNativeMemory<byte> to)
        {
            OnCallback?.Invoke();
            LinkSource = FuseHelper.GetString(from);
            LinkTarget = FuseHelper.GetString(to);
            return PosixResult.Success;
        }
        public PosixResult MkDir(ReadOnlyNativeMemory<byte> path, PosixFileMode mode) => PosixResult.ENOSYS;
        public PosixResult Release(ReadOnlyNativeMemory<byte> path, ref FuseFileInfo info) => PosixResult.ENOSYS;
        public PosixResult RmDir(ReadOnlyNativeMemory<byte> path) => PosixResult.ENOSYS;
        public PosixResult FSync(ReadOnlyNativeMemory<byte> path, bool data, ref FuseFileInfo info) => PosixResult.ENOSYS;
        public PosixResult Unlink(ReadOnlyNativeMemory<byte> path) => PosixResult.ENOSYS;
        public PosixResult Write(ReadOnlyNativeMemory<byte> path, ReadOnlyNativeMemory<byte> buffer, long position, out int length, ref FuseFileInfo info)
        {
            OnCallback?.Invoke();
            length = 0;
            return PosixResult.ENOSYS;
        }
        public PosixResult SymLink(ReadOnlyNativeMemory<byte> from, ReadOnlyNativeMemory<byte> to) => PosixResult.ENOSYS;
        public PosixResult Flush(ReadOnlyNativeMemory<byte> path, ref FuseFileInfo info) => PosixResult.ENOSYS;
        public PosixResult Truncate(ReadOnlyNativeMemory<byte> path, long size)
            => size == 0x100000002 ? Record(nameof(Truncate), path) : PosixResult.EINVAL;

        public PosixResult Truncate(ReadOnlyNativeMemory<byte> path, long size, ref FuseFileInfo info)
            => size == 0x100000002 ? Record(nameof(Truncate), path, ref info) : PosixResult.EINVAL;

        public PosixResult UTime(ReadOnlyNativeMemory<byte> path, TimeSpec atime, TimeSpec mtime)
            => Record(nameof(UTime), path);

        public PosixResult UTime(ReadOnlyNativeMemory<byte> path, TimeSpec atime, TimeSpec mtime, ref FuseFileInfo info)
        {
            if (info.Context is not null)
            {
                return Record(nameof(UTime), path, ref info);
            }

            UTimeCalls++;
            LastUTimePath = FuseHelper.GetString(path);
            LastAtime = atime;
            LastMtime = mtime;
            return PosixResult.Success;
        }
        public PosixResult Create(ReadOnlyNativeMemory<byte> path, int mode, ref FuseFileInfo info) => PosixResult.ENOSYS;
        public PosixResult IoCtl(ReadOnlyNativeMemory<byte> path, int cmd, nint arg, ref FuseFileInfo info, FuseIoctlFlags flags, nint data) => PosixResult.ENOSYS;
        public PosixResult ChMod(NativeMemory<byte> path, PosixFileMode mode)
            => (int)mode == 420 ? Record(nameof(ChMod), path) : PosixResult.EINVAL;

        public PosixResult ChMod(NativeMemory<byte> path, PosixFileMode mode, ref FuseFileInfo info)
            => (int)mode == 420 ? Record(nameof(ChMod), path, ref info) : PosixResult.EINVAL;

        public PosixResult ChOwn(NativeMemory<byte> path, int uid, int gid)
            => uid == 100 && gid == 200 ? Record(nameof(ChOwn), path) : PosixResult.EINVAL;

        public PosixResult ChOwn(NativeMemory<byte> path, int uid, int gid, ref FuseFileInfo info)
            => uid == 100 && gid == 200 ? Record(nameof(ChOwn), path, ref info) : PosixResult.EINVAL;

        public PosixResult FAllocate(NativeMemory<byte> path, FuseAllocateMode mode, long offset, long length, ref FuseFileInfo info) => PosixResult.ENOSYS;
    }
}