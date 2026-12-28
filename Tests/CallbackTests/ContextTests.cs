using FuseDotNet;
using FuseDotNet.Extensions;
using FuseDotNet.Logging;
using FuseDotNet.Native;

internal static partial class Program
{
    private static unsafe void CheckContext()
    {
        Equal(Native.ContextSize(), (nuint)sizeof(RequestScope.NativeContext), "native request context size");
        Equal(16, sizeof(FuseContext), "managed snapshot size");
        Equal(false, Fuse.TryGetContext(out var snapshot), "outside a callback");
        var calls = 0;
        var operations = new TestOperations();
        var proxy = new FuseOperationProxy(operations, new NullLogger(), () =>
        {
            calls++;
            return Native.TestContext(123);
        });
        Equal(0, Native.InvokeLink(proxy.link), "callback without lookup");
        Equal(0, calls, "no eager native context lookup");

        var found = false;
        operations.OnCallback = () => found = Fuse.TryGetContext(out snapshot);
        Equal(0, Native.InvokeLink(proxy.link), "request callback");
        Equal(true, found, "context available");
        Equal(1, calls, "one native lookup");
        _ = Native.TestContext(456);
        Equal(0xF1234567u, snapshot.Uid, "unsigned uid");
        Equal(0x87654321u, snapshot.Gid, "unsigned gid");
        Equal(123, snapshot.Pid, "snapshot survives native buffer reuse");
        Equal(FuseHelper.IsFreeBsd ? 0x17u : 0x12340017u, snapshot.Umask, "native mode_t width");
        Equal(false, Fuse.TryGetContext(out var outside), "after a callback");
        Equal(default, outside, "false clears the snapshot");

        var missing = new FuseOperationProxy(operations, new NullLogger(), () => 0);
        Equal(0, Native.InvokeLink(missing.link), "null native context");
        Equal(false, found, "no snapshot for null");
        Equal(default, snapshot, "null clears the snapshot");

        operations.OnCallback = () =>
        {
            found = Fuse.TryGetContext(out snapshot);
            throw new PosixException(PosixResult.EACCES);
        };
        Equal(-PosixResult.EACCES, Native.InvokeLink(proxy.link), "callback exception");
        Equal(true, found, "context available before throw");
        Equal(false, Fuse.TryGetContext(out _), "scope cleared after throw");

        // A nested lifecycle callback or delayed write must also hide any outer context.
        operations.OnCallback = () => found = Fuse.TryGetContext(out snapshot);
        using (var outer = new RequestScope(() => Native.TestContext(789)))
        {
            var conn = new FuseConnInfo();
            var config = new FuseConfig();
            _ = proxy.init(ref conn, (nint)(&config));
            Equal(false, found, "no caller for init");
            var info = new FuseFileInfo();
            Equal(-PosixResult.ENOSYS, proxy.write(0, 0, 0, 0, (nint)(&info)), "ordinary write");
            Equal(true, found, "ordinary write has a caller");
            info.options = FuseFileInfoOptions.write_page;
            Equal(-PosixResult.ENOSYS, proxy.write(0, 0, 0, 0, (nint)(&info)), "writeback");
            Equal(false, found, "delayed write has no caller");
            found = true;
            proxy.destroy(0);
            Equal(false, found, "no caller for destroy");
            Equal(true, Fuse.TryGetContext(out var restored), "outer request restored");
            Equal(789, restored.Pid, "restored caller");
        }

        // A non-null buffer and even a nonzero mask do not establish caller identity.
        using (var unavailable = new RequestScope(() => Native.TestContext(0, 0, 0)))
        {
            Equal(false, Fuse.TryGetContext(out snapshot), "missing caller IDs");
            Equal(default, snapshot, "missing IDs clear all fields including umask");
        }

        using (var user = new RequestScope(() => Native.TestContext(0, 42, 0)))
        {
            Equal(true, Fuse.TryGetContext(out var caller), "uid alone is available");
            Equal(42u, caller.Uid, "preserve uid without pid");
        }

        using (var group = new RequestScope(() => Native.TestContext(0, 0, 42)))
        {
            Equal(true, Fuse.TryGetContext(out var caller), "gid alone is available");
            Equal(42u, caller.Gid, "preserve gid without pid");
        }

        using (var root = new RequestScope(() => Native.TestContext(123, 0, 0)))
        {
            Equal(true, Fuse.TryGetContext(out var caller), "root with a real pid");
            Equal(0u, caller.Uid, "root user ID");
            Equal(0u, caller.Gid, "root group ID");
            Equal(123, caller.Pid, "root caller ID");

            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 1000; i++)
            {
                _ = Fuse.TryGetContext(out _);
            }

            Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before, "allocation-free context lookup");
        }

        CheckConcurrentContexts();
        Equal(false, Fuse.TryGetContext(out _), "all scopes closed");
    }

    private static void CheckConcurrentContexts()
    {
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var first = new RequestScope(() => Native.TestContext(1));
        var other = Task.Factory.StartNew(() =>
        {
            var inherited = Fuse.TryGetContext(out _);
            using var second = new RequestScope(() => Native.TestContext(2));
            entered.Set();
            _ = release.Wait(TimeSpan.FromSeconds(15));
            return (inherited, Fuse.TryGetContext(out var caller), caller.Pid);
        }, TaskCreationOptions.LongRunning);

        try
        {
            Equal(true, entered.Wait(TimeSpan.FromSeconds(15)), "overlapping callbacks");
            Equal(true, Fuse.TryGetContext(out var caller), "first caller");
            Equal(1, caller.Pid, "first thread retains its context");
        }
        finally
        {
            release.Set();
        }

        Equal((false, true, 2), other.GetAwaiter().GetResult(), "second thread gets only its own context");
    }
}