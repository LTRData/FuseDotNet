using FuseDotNet;
using FuseDotNet.Extensions;
using MirrorFs;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
#if NETCOREAPP
using System.Runtime.Versioning;

[SupportedOSPlatform("linux")]
[SupportedOSPlatform("freebsd")]
#endif
internal static class Program
{
    private static readonly bool LegacyLibc = Native.LibcTimeSize() == 4;
    private static int assertions;

    private static void Main(string[] args)
    {
        CheckErrorCodes();
        if (Environment.GetEnvironmentVariable("REQUIRE_LEGACY_GLIBC") == "1")
        {
            Equal(true, LegacyLibc, "glibc must lack time64 timestamp setters");
        }

        CheckFlags();
        CheckFileOptions();
        CheckModes();
        var root = Path.Combine(Path.GetTempPath(), $"fusedotnet-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            if (args is ["--no-time64-syscall"])
            {
                Equal(true, LegacyLibc, "time32 fallback requires a libc without time64 setters");
                CheckPathMetadata(root, time32Only: true);
                CheckHandleMetadata(root, time32Only: true);
                CheckTimestamps(root);
                Console.WriteLine("PASS: checked time32 fallback after utimensat_time64 returns ENOSYS");
                return;
            }

            CheckMixedWrites(root);
            CheckAllocation(root);
            CheckPathMetadata(root);
            CheckHandleMetadata(root);
            if (LegacyLibc)
            {
                Console.WriteLine("PASS: utimensat_time64 by path and by handle on older glibc");
            }

            CheckFutureOpen(root);
            CheckNativeHandle(root);
            CheckMirror(root);
            CheckRename(root);
            CheckTruncate(root);
            CheckNativeAppend(root);
            CheckConcurrentAppend(root);
            CheckLargeAppend(root);
            CheckOpenTimestamps(root);
            CheckWriteback(root);
            CheckTimestamps(root);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
        Console.WriteLine($"PASS: {assertions} native-flag, mode and MirrorFs assertions");
    }

    private static void CheckErrorCodes()
    {
        // Initialize the platform table first to expose circular initialization of PosixResult.
        var platform = RuntimeInformation.IsOSPlatform(OSPlatform.Linux) ? typeof(LinuxResult) : typeof(FreeBSDResult);
        RuntimeHelpers.RunClassConstructor(platform.TypeHandle);
        Native.ErrorCodes(out var notImplemented, out var notSupported, out var nameTooLong);
        Equal(notImplemented, (int)PosixResult.ENOSYS, "native ENOSYS");
        Equal(notSupported, (int)PosixResult.ENOTSUP, "native ENOTSUP");
        Equal(nameTooLong, (int)PosixResult.ENAMETOOLONG, "native ENAMETOOLONG");
    }

    private static void CheckFlags()
    {
        PosixOpenFlags[] values = [PosixOpenFlags.Read, PosixOpenFlags.Write, PosixOpenFlags.ReadWrite,
            PosixOpenFlags.AccessModes, PosixOpenFlags.NonBlocking, PosixOpenFlags.Append, PosixOpenFlags.Async,
            PosixOpenFlags.SynchronousWrites, PosixOpenFlags.NoFollowLinks, PosixOpenFlags.Create, PosixOpenFlags.Truncate,
            PosixOpenFlags.CreateNew, PosixOpenFlags.NoControllingTerminal, PosixOpenFlags.Direct,
            PosixOpenFlags.Directory, PosixOpenFlags.CloseOnExec, PosixOpenFlags.DataSync];
        for (var i = 0; i < values.Length; i++)
        {
            Equal(Native.open_flag_value((uint)i), (int)values[i], $"native flag {i}");
        }
        Func<PosixOpenFlags>[] bsdOnly = [() => PosixOpenFlags.SharedLock, () => PosixOpenFlags.ExclusiveLock,
            () => PosixOpenFlags.Execute, () => PosixOpenFlags.Search, () => PosixOpenFlags.TtyInit,
            () => PosixOpenFlags.Verify, () => PosixOpenFlags.ResolveBeneath];
        var isFreeBsd = RuntimeInformation.IsOSPlatform(OSPlatform.Create("FREEBSD"));
        for (var i = 0; i < bsdOnly.Length; i++)
        {
            if (isFreeBsd)
            {
                Equal(Native.open_flag_value((uint)(values.Length + i)), (int)bsdOnly[i](), "FreeBSD flag");
            }
            else
            {
                _ = Throws<PlatformNotSupportedException>(() => bsdOnly[i](), "unsupported flag is not zero or another native bit");
            }
        }
        Equal((nuint)Marshal.SizeOf<PosixOpenFlags>(), Native.flags_size(), "native flag width");
        string[] fields = ["flags", "fh", "lock_owner", "poll_events"];
        for (var i = 0; i < fields.Length; i++)
        {
            var offset = (nuint)Marshal.OffsetOf<FuseFileInfo>(fields[i]).ToInt32();
            if (i > 0 && Native.FileInfoSize() == 32)
            {
                offset -= 4; // Pre-3.17 i386 omits padding3. The proxy adapts this compact prefix.
            }
            Equal(Native.file_info_offset((uint)i), offset, fields[i]);
        }
        var info = new FuseFileInfo();
        info.options = FuseFileInfoOptions.direct_io;
        Equal(1, Native.GetDirectIo(ref info), "managed direct_io reaches native bitfield");
        Native.SetFlush(ref info);
        Equal(FuseFileInfoOptions.direct_io | FuseFileInfoOptions.flush, info.options, "native flush visible");
        var raw = Native.open_flag_value(2) | Native.open_flag_value(5) | unchecked((int)0x80000000);
        Native.set_flags(ref info, raw);
        Equal(raw, (int)info.flags, "native-to-managed unknown bits preserved");
        Equal(raw, Native.get_flags(ref info), "native storage unchanged");
        Equal(true, info.flags.HasFlag(PosixOpenFlags.Append), "append decoded");
        Equal(false, info.flags.HasFlag(PosixOpenFlags.Truncate), "append is not truncate");
        Equal(FileAccess.ReadWrite, info.flags.ToFileAccess(), "access bits decoded");
        Equal(raw, (int)(PosixOpenFlags)raw, "raw integer round trip");
        Equal((int)PosixOpenFlags.ReadWrite, (int)(info.flags & 3), "integer mask operator");
        Equal((int)PosixOpenFlags.ReadWrite, (int)(3 & info.flags), "reversed integer mask operator");
        Equal(raw & ~(int)PosixOpenFlags.Append, (int)(info.flags & ~PosixOpenFlags.Append), "clear one bit preserves others");
        Equal(true, (info.flags ^ PosixOpenFlags.Append) == (raw ^ (int)PosixOpenFlags.Append), "xor and integer equality");
        Equal(true, (PosixOpenFlags.ReadWrite | PosixOpenFlags.Append).HasFlag(PosixOpenFlags.ReadWrite | PosixOpenFlags.Append), "combined mask");
        Equal(false, PosixOpenFlags.DataSync.HasFlag(PosixOpenFlags.SynchronousWrites) && RuntimeInformation.IsOSPlatform(OSPlatform.Linux), "data sync is not full Linux sync");
        Equal(true, typeof(PosixOpenFlags).GetMember("DirSync").Length == 0, "no compatibility alias");
        Equal(FileShare.ReadWrite | FileShare.Delete, info.flags.ToFileShare(), "ordinary sharing");
        if (isFreeBsd)
        {
            Equal(FileShare.Read | FileShare.Delete, PosixOpenFlags.SharedLock.ToFileShare(), "shared lock");
            Equal(FileShare.Delete, PosixOpenFlags.ExclusiveLock.ToFileShare(), "exclusive lock");
        }
    }

    private static unsafe void CheckFileOptions()
    {
        var length = checked((int)Native.FileInfoSize());
        var buffer = new byte[length + 16];
        fixed (byte* start = buffer)
        {
            ref var info = ref *(FuseFileInfo*)(start + 8);
            for (var bit = 0; bit <= 8; bit++)
            {
                buffer.AsSpan().Fill(0xA5);
                // Keep an unknown high bit set and leave the padding and native tail poisoned.
                *(uint*)(start + 12) = 0x80000000;
                var before = buffer.ToArray();
                var option = (FuseFileInfoOptions)(1u << bit);
                if (Native.SetOption(ref info, (uint)bit) == 0)
                {
                    var copy = new FuseFileInfo();
                    _ = Throws<NotSupportedException>(() => copy.options = option, $"unsupported option {option}");
                    continue;
                }

                Equal(option, info.options, $"read native {option}");
                var native = buffer.ToArray();
                info.options = FuseFileInfoOptions.none;
                Equal(true, buffer.SequenceEqual(before), $"clear only {option}");
                info.options |= option;
                Equal(true, buffer.SequenceEqual(native), $"write only {option}");
            }
        }
    }

    private static void CheckModes()
    {
        for (var bits = 0; bits < 16; bits++)
        {
            PosixOpenFlags flags = 0;
            if ((bits & 1) != 0) flags |= PosixOpenFlags.Create;
            if ((bits & 2) != 0) flags |= PosixOpenFlags.CreateNew;
            if ((bits & 4) != 0) flags |= PosixOpenFlags.Truncate;
            if ((bits & 8) != 0) flags |= PosixOpenFlags.Append;
            var expected = (bits & 3) == 3 ? FileMode.CreateNew
                : (bits & 5) == 5 ? FileMode.Create
                : (bits & 1) != 0 ? FileMode.OpenOrCreate
                : (bits & 4) != 0 ? FileMode.Truncate : FileMode.Open;
            Equal(expected, flags.ToFileMode(), $"creation/append combination {bits}");
        }
        Equal(FileAccess.Read, PosixOpenFlags.Read.ToFileAccess(), "read access");
        Equal(FileAccess.Write, PosixOpenFlags.Write.ToFileAccess(), "write access");
        Equal(FileAccess.ReadWrite, PosixOpenFlags.ReadWrite.ToFileAccess(), "read/write access");
    }

    private static void CheckMirror(string root)
    {
        using var operations = new MirrorFsOperations(root);
        var path = Path.Combine(root, "file");
        File.WriteAllText(path, "seed");
        var info = Open(operations, "/file", PosixOpenFlags.Create | PosixOpenFlags.Write, create: true);
        Close(operations, ref info);
        Equal("seed", File.ReadAllText(path), "O_CREAT preserves contents");
        var exclusive = PosixOpenFlags.Create | PosixOpenFlags.CreateNew | PosixOpenFlags.Write;
        var conflict = Throws<PosixException>(() => Open(operations, "/file", exclusive, create: true), "exclusive create fails");
        Equal(PosixResult.EEXIST, conflict.NativeErrorCode, "native exclusive create error");
        Equal("seed", File.ReadAllText(path), "exclusive failure preserves contents");
        info = Open(operations, "/file", PosixOpenFlags.CreateNew | PosixOpenFlags.Write);
        Close(operations, ref info);
        Equal("seed", File.ReadAllText(path), "O_EXCL alone does not create or truncate");

        var missing = Throws<PosixException>(
            () => Open(operations, "/missing", PosixOpenFlags.Append | PosixOpenFlags.ReadWrite),
            "append without create fails for missing file");
        Equal(PosixResult.ENOENT, missing.NativeErrorCode, "missing append target");
        Equal(false, File.Exists(Path.Combine(root, "missing")), "append does not create implicitly");
        var existing = Throws<PosixException>(
            () => Open(operations, "/file", PosixOpenFlags.Create | PosixOpenFlags.CreateNew | PosixOpenFlags.Append | PosixOpenFlags.Write, create: true),
            "exclusive append create fails");
        Equal(PosixResult.EEXIST, existing.NativeErrorCode, "exclusive append target already exists");
        Equal("seed", File.ReadAllText(path), "exclusive append failure preserves contents");

        info = Open(operations, "/file", PosixOpenFlags.Truncate | PosixOpenFlags.Write);
        Close(operations, ref info);
        Equal(0L, new FileInfo(path).Length, "truncate clears existing file");
    }

    private static unsafe void CheckRename(string root)
    {
        using var operations = new MirrorFsOperations(root);
        File.WriteAllText(Path.Join(root, "from"), "source");
        File.WriteAllText(Path.Join(root, "to"), "target");
        // Mono cannot resolve ReadOnlySpan<byte>.GetPinnableReference().
        fixed (byte* from = &MemoryMarshal.GetReference("/from\0"u8), to = &MemoryMarshal.GetReference("/to\0"u8))
        {
            foreach (var flags in new[] { FuseRenameFlags.Exchange, FuseRenameFlags.NoReplace })
            {
                Equal(PosixResult.EINVAL, operations.Rename(new((nint)from, 5), new((nint)to, 3), flags), "unsupported rename");
                Equal("source", File.ReadAllText(Path.Join(root, "from")), "rename preserves source");
                Equal("target", File.ReadAllText(Path.Join(root, "to")), "rename preserves destination");
            }
        }
    }

    private static unsafe void CheckTruncate(string root)
    {
        using var operations = new MirrorFsOperations(root);
        var path = Path.Join(root, "resize");
        var moved = path + ".moved";
        File.WriteAllText(path, "original");
        var info = Open(operations, "/resize", PosixOpenFlags.ReadWrite);
        fixed (byte* ptr = &MemoryMarshal.GetReference("/resize\0"u8))
        {
            var name = FuseHelper.SpanFromIntPtr((nint)ptr);
            try
            {
                var atime = new DateTime(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc);
                var mtime = new DateTime(2002, 3, 4, 5, 6, 7, DateTimeKind.Utc);
                File.SetLastAccessTimeUtc(path, atime);
                File.SetLastWriteTimeUtc(path, mtime);
                File.SetAttributes(path, FileAttributes.ReadOnly);
                Equal(PosixResult.Success, operations.GetAttr(name, out var original), "path attributes");
                File.Move(path, moved);
                File.WriteAllText(path, "replacement");
                Equal(PosixResult.Success, operations.GetAttr(name, out var stat, ref info), "attributes after replacement");
                Equal(original.st_mode, stat.st_mode, "original read-only mode");
                Equal(atime, stat.st_atim.ToDateTime().UtcDateTime, "original access time");
                Equal(mtime, stat.st_mtim.ToDateTime().UtcDateTime, "original write time");
                Equal(PosixResult.Success, operations.ChMod(default, PosixFileMode.OwnerAll, ref info), "set owner permissions after replacement");
                Equal(PosixResult.Success, operations.Truncate(name, 5, ref info), "truncate open file");
                Equal("origi", File.ReadAllText(moved), "renamed file resized");
                Equal("replacement", File.ReadAllText(path), "replacement untouched");
                File.Delete(moved);
                Equal(PosixResult.Success, operations.Truncate(default, 2, ref info), "truncate after unlink");
                Equal("or", Read(operations, ref info), "open file still accessible");
                Equal(PosixResult.Success, operations.GetAttr(name, out stat, ref info), "attributes after unlink");
                Equal(2L, stat.st_size, "attributes of open file");
                Equal(PosixFileMode.Regular | PosixFileMode.OwnerAll, stat.st_mode, "updated mode after unlink");
                Write(operations, ref info, "abc", 2);
                Equal(PosixResult.Success, operations.GetAttr(default, out stat, ref info), "attributes after positioned write without a path");
                Equal(5L, stat.st_size, "open size includes positioned write");
            }
            finally
            {
                Close(operations, ref info);
            }

            Equal(PosixResult.EBADF, operations.Truncate(name, 0, ref info), "invalid handle");
            Equal("replacement", File.ReadAllText(path), "no path fallback");
            Equal(PosixResult.Success, operations.Truncate(name, 3), "path truncate");
            Equal("rep", File.ReadAllText(path), "resized by path");
        }
    }

    private static void CheckNativeAppend(string root)
    {
        using var operations = new MirrorFsOperations(root);
        var path = Path.Combine(root, "append");
        File.WriteAllText(path, "seed");
        var info = Open(operations, "/append", PosixOpenFlags.ReadWrite | PosixOpenFlags.Append);
        try
        {
            Equal("seed", Read(operations, ref info), "read/write append permits reading");
            Write(operations, ref info, "A", 0);
            File.AppendAllText(path, "B");
            Write(operations, ref info, "C", 0);
            Equal("seedABC", Read(operations, ref info), "every append uses current EOF despite stale offset and external growth");
        }
        finally
        {
            Close(operations, ref info);
        }
        Equal("seedABC", File.ReadAllText(path), "append preserves contents");

        info = Open(operations, "/new", PosixOpenFlags.Create | PosixOpenFlags.Append | PosixOpenFlags.ReadWrite, create: true);
        try
        {
            Write(operations, ref info, "new", 0);
        }
        finally
        {
            Close(operations, ref info);
        }
        Equal("new", File.ReadAllText(Path.Combine(root, "new")), "explicit append creation");

        info = Open(operations, "/append", PosixOpenFlags.Truncate | PosixOpenFlags.Append | PosixOpenFlags.ReadWrite);
        try
        {
            Write(operations, ref info, "after", 500);
        }
        finally
        {
            Close(operations, ref info);
        }
        Equal("after", File.ReadAllText(path), "truncate and append both honored");
    }

    private static void CheckConcurrentAppend(string root)
    {
        using var operations = new MirrorFsOperations(root);
        var path = Path.Combine(root, "concurrent");
        File.WriteAllText(path, "");
        var first = Open(operations, "/concurrent", PosixOpenFlags.Write | PosixOpenFlags.Append);
        var second = Open(operations, "/concurrent", PosixOpenFlags.Write | PosixOpenFlags.Append);
        try
        {
            Parallel.Invoke(
                () => { for (var i = 0; i < 256; i++) Write(operations, ref first, new string('A', 63) + "\n", 0); },
                () => { for (var i = 0; i < 256; i++) Write(operations, ref second, new string('B', 63) + "\n", 0); });
        }
        finally
        {
            Close(operations, ref first);
            Close(operations, ref second);
        }
        var lines = File.ReadAllLines(path);
        Equal(512, lines.Length, "concurrent append keeps every record");
        Equal(256, lines.Count(line => line == new string('A', 63)), "first writer records intact");
        Equal(256, lines.Count(line => line == new string('B', 63)), "second writer records intact");
    }

    private static void CheckMixedWrites(string root)
    {
        using var operations = new MirrorFsOperations(root);
        var path = Path.Join(root, "mixed");
        File.WriteAllText(path, "seed");
        var first = Open(operations, "/mixed", PosixOpenFlags.ReadWrite);
        try
        {
            var second = Open(operations, "/mixed", PosixOpenFlags.Write | PosixOpenFlags.Append);
            try
            {
                // Both writes must reach the backing file in order. A buffered
                // first write can otherwise overwrite the append during release.
                Write(operations, ref first, "W", 4);
                Write(operations, ref second, "Z", 0);
                Equal("seedWZ", File.ReadAllText(path), "positioned write visible to independent append");
            }
            finally
            {
                Close(operations, ref second);
            }
        }
        finally
        {
            Close(operations, ref first);
        }

        Equal("seedWZ", File.ReadAllText(path), "release preserves both writes");
    }

    private static void CheckAllocation(string root)
    {
        using var operations = new MirrorFsOperations(root);
        var path = Path.Join(root, "allocate");
        File.WriteAllText(path, "preserve");
        var info = Open(operations, "/allocate", PosixOpenFlags.Write);
        try
        {
            Equal(PosixResult.ENOTSUP, operations.FAllocate(default, FuseAllocateMode.KeepSize, 0, 2048, ref info), "unsupported allocation mode");
            var result = operations.FAllocate(default, 0, 0, 1, ref info);
            Equal("preserve", File.ReadAllText(path), "allocating within a file must not truncate it");
            if (result == PosixResult.ENOTSUP)
            {
                Console.WriteLine("SKIP: the backing filesystem does not support allocation");
                return;
            }

            Equal(PosixResult.Success, result, "allocate within existing file");
            Equal(PosixResult.Success, operations.FAllocate(default, 0, 1024, 1024, ref info), "allocate past EOF");
            Equal(2048L, new FileInfo(path).Length, "allocation extends to offset plus length");
            Equal("preserve", File.ReadAllText(path)[..8], "extension preserves original bytes");
            Equal(PosixResult.EINVAL, operations.FAllocate(default, 0, 0, 0, ref info), "invalid allocation length");
        }
        finally
        {
            Close(operations, ref info);
        }

        Equal(PosixResult.EBADF, operations.FAllocate(default, 0, 0, 1, ref info), "allocation after release");
    }

    private static (TimeSpec Access, TimeSpec Modification) MetadataTimes(bool time32Only)
        => time32Only
            ? (new(int.MaxValue - 1, 123456789), new(int.MaxValue, 987654321))
            : (new(2147483648L, 123456789), new(4102444800L, 987654321));

    private static void CheckPathMetadata(string root, bool time32Only = false)
    {
        using var operations = new MirrorFsOperations(root);
        var path = Path.Join(root, "mode");
        File.WriteAllText(path, "seed");
        const string name = "/mode";
        var ptr = Marshal.StringToCoTaskMemUTF8(name);
        try
        {
            var file = FuseHelper.SpanFromIntPtr(ptr);
            var (access, modification) = MetadataTimes(time32Only);
            const PosixFileMode permissions = PosixFileMode.OwnerAll | PosixFileMode.GroupReadExecute | PosixFileMode.OthersExecute;
            Equal(PosixResult.Success, operations.ChMod(new(ptr, name.Length), permissions), "chmod by path");
            Equal(PosixResult.Success, operations.UTime(file, access, modification), "set timestamps by path");
            if (time32Only)
            {
                // A failed call must also leave the other timestamp unchanged.
                Equal(LinuxResult.EOVERFLOW, operations.UTime(file, new(int.MaxValue + 1L, 0), default), "path time32 overflow");
                Equal(LinuxResult.EOVERFLOW, operations.UTime(file, default, new(int.MinValue - 1L, 0)), "path time32 underflow");
            }
            else if (LegacyLibc)
            {
                // Retrying EINVAL as time32 would incorrectly report EOVERFLOW.
                Equal(PosixResult.EINVAL, operations.UTime(file, new(4102444800L, 1000000000), default), "invalid path nanoseconds");
            }

            Equal(PosixResult.Success, operations.GetAttr(file, out var stat), "get path metadata");
            Equal(PosixFileMode.Regular | permissions, stat.st_mode, "exact permissions by path");
            Equal(access, stat.st_atim, "path access time with nanoseconds");
            Equal(modification, stat.st_mtim, "path modification time with nanoseconds");
            Equal(PosixResult.Success, operations.ChMod(new(ptr, name.Length), PosixFileMode.OwnerReadWrite), "restore mode by path");
            Equal(PosixResult.Success, operations.Truncate(file, 2), "truncate dated file by path");
            // Truncation leaves the future access time intact. Reset it before
            // using Mono's FileStream for an independent read of the backing file.
            Equal(PosixResult.Success, operations.UTime(file, new(0, Native.utime_now()), new(0, Native.utime_omit())), "reset access time");
            Equal("se", File.ReadAllText(path), "truncated contents");
        }
        finally
        {
            Marshal.FreeCoTaskMem(ptr);
        }
    }

    private static void CheckHandleMetadata(string root, bool time32Only = false)
    {
        using var operations = new MirrorFsOperations(root);
        var path = Path.Join(root, "metadata");
        File.WriteAllText(path, "original");
        var info = Open(operations, "/metadata", PosixOpenFlags.ReadWrite);
        try
        {
            File.Delete(path);
            File.WriteAllText(path, "replacement");
            var replacementTime = File.GetLastWriteTimeUtc(path);
            var (access, modification) = MetadataTimes(time32Only);
            Equal(PosixResult.Success, operations.ChMod(default, PosixFileMode.OwnerRead, ref info), "chmod after unlink");
            Equal(PosixResult.Success, operations.UTime(default, access, modification, ref info), "set times after unlink");
            if (time32Only)
            {
                Equal(LinuxResult.EOVERFLOW, operations.UTime(default, default, new(4102444800L, 0), ref info), "handle time32 overflow");
                Equal(LinuxResult.EOVERFLOW, operations.UTime(default, new(int.MinValue - 1L, 0), default, ref info), "handle time32 underflow");
            }
            else if (LegacyLibc)
            {
                Equal(PosixResult.EINVAL, operations.UTime(default, default, new(4102444800L, 1000000000), ref info), "invalid handle nanoseconds");
            }

            Equal(PosixResult.Success, operations.GetAttr(default, out var stat, ref info), "get metadata after unlink");
            Equal(PosixFileMode.Regular | PosixFileMode.OwnerRead, stat.st_mode, "owner-only read after unlink");
            Equal(access, stat.st_atim, "handle access time with nanoseconds");
            Equal(modification, stat.st_mtim, "handle modification time with nanoseconds");

            var omit = new TimeSpec(int.MaxValue + 1L, Native.utime_omit());
            var now = new TimeSpec(int.MinValue - 1L, Native.utime_now());
            var before = DateTime.UtcNow;
            Equal(PosixResult.Success, operations.UTime(default, omit, now, ref info), "handle UTIME_OMIT and UTIME_NOW");
            Equal(PosixResult.Success, operations.GetAttr(default, out stat, ref info), "updated handle metadata");
            Equal(access, stat.st_atim, "omitted handle timestamp");
            var actual = stat.st_mtim.ToDateTime().UtcDateTime;
            CheckCurrentTime(actual, before, DateTime.UtcNow);
            Equal(replacementTime, File.GetLastWriteTimeUtc(path), "replacement timestamp unchanged");
            Equal(false, File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly), "replacement mode unchanged");
        }
        finally
        {
            Close(operations, ref info);
        }

        Equal(PosixResult.EBADF, operations.ChMod(default, PosixFileMode.OwnerRead, ref info), "chmod after release");
        Equal(PosixResult.EBADF, operations.UTime(default, default, default, ref info), "set times after release");
    }

    private static void CheckFutureOpen(string root)
    {
        const long offset = (1L << 32) + 7;
        using var operations = new MirrorFsOperations(root);
        var path = Path.Join(root, "future");
        File.WriteAllText(path, "seed");

        foreach (var seconds in new[] { 2147483648L, 4102444800L })
        {
            Equal(0, Native.SetFutureMtime(path, seconds), "set future timestamp before open");
            var info = Open(operations, "/future", PosixOpenFlags.ReadWrite);
            try
            {
                Equal("seed", Read(operations, ref info), "read file dated beyond 2038");
                Equal(PosixResult.Success, operations.GetAttr(default, out var stat, ref info), "future file attributes");
                Equal(new TimeSpec(seconds, 987654321), stat.st_mtim, "open preserves future mtime");

                var append = Open(operations, "/future", PosixOpenFlags.Write | PosixOpenFlags.Append);
                try
                {
                    Write(operations, ref append, "A", 0);
                }
                finally
                {
                    Close(operations, ref append);
                }

                Equal("seedA", Read(operations, ref info), "native append after future open");
                Write(operations, ref info, "XY", offset);
                Equal("XY", Read(operations, ref info, offset), "positioned write beyond 4 GiB");
                Equal(PosixResult.Success, operations.Truncate(default, 4, ref info), "restore seed");
            }
            finally
            {
                Close(operations, ref info);
            }
        }
    }

    private static unsafe void CheckNativeHandle(string root)
    {
        using var operations = new MirrorFsOperations(root);
        var path = Path.Join(root, "handle");
        File.WriteAllText(path, "preserve");
        var invalid = Throws<PosixException>(() => Open(operations, "/handle", PosixOpenFlags.Read | PosixOpenFlags.Truncate),
            "reject destructive read-only open");
        Equal(PosixResult.EINVAL, invalid.NativeErrorCode, "read-only truncate rejected before open");

        var info = Open(operations, "/handle", PosixOpenFlags.Write);
        var handle = (SafeHandle)info.Context!;
        try
        {
            var value = (byte)0;
            Equal(PosixResult.EBADF, operations.Read(default, new((nint)(&value), 1), 0, out var length, ref info), "read from write-only descriptor");
            Equal(0, length, "failed read transfers no bytes");
        }
        finally
        {
            Close(operations, ref info);
        }

        Equal(true, handle.IsClosed, "release closes native handle");
        Equal("preserve", File.ReadAllText(path), "read-only failure preserves contents");
    }

    private static void CheckOpenTimestamps(string root)
    {
        using var operations = new MirrorFsOperations(root);
        var info = Open(operations, "/time64", PosixOpenFlags.Create | PosixOpenFlags.ReadWrite, create: true);
        var buffer = Marshal.AllocHGlobal(FuseFileStat.NativeStructSize);
        try
        {
            File.Delete(Path.Join(root, "time64"));
            var handle = (SafeHandle)info.Context!;
            foreach (var (access, modification) in new[]
            {
                (2147483646L, 2147483647L),
                (2147483648L, 1700000000L),
                (1700000000L, 4102444800L)
            })
            {
                Equal(0, Native.SetFileTimes(handle, access, modification), "set 64-bit timestamps on open file");
                Equal(PosixResult.Success, operations.GetAttr(default, out var stat, ref info), "open timestamp lookup");
                Equal(new TimeSpec(access, 123456789), stat.st_atim, "open access timestamp");
                Equal(new TimeSpec(modification, 987654321), stat.st_mtim, "open modification timestamp");
                var exceedsTime32 = access > int.MaxValue || modification > int.MaxValue;
                if (Native.TimeSize() == 4 && exceedsTime32)
                {
                    var error = Throws<PosixException>(() => stat.MarshalToNative(buffer), "timestamp exceeds native time32");
                    Equal(LinuxResult.EOVERFLOW, error.NativeErrorCode, "time32 overflow reaches FUSE");
                }
                else
                {
                    stat.MarshalToNative(buffer);
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
            Close(operations, ref info);
        }
    }

    private static void CheckLargeAppend(string root)
    {
        const long size = (1L << 32) + 7;
        using var operations = new MirrorFsOperations(root);
        var info = Open(operations, "/large", PosixOpenFlags.Create | PosixOpenFlags.Append | PosixOpenFlags.ReadWrite, create: true);
        try
        {
            File.Delete(Path.Join(root, "large"));
            Equal(PosixResult.Success, operations.Truncate(default, size, ref info), "extend sparse file beyond 4 GiB");
            Write(operations, ref info, "AB", 0);
            Equal(PosixResult.Success, operations.GetAttr(default, out var stat, ref info), "unlinked append file attributes");
            Equal(size + 2, stat.st_size, "64-bit append size");
            Equal("AB", Read(operations, ref info, size), "read appended bytes beyond 4 GiB");
        }
        finally
        {
            Close(operations, ref info);
        }
    }

    private static void CheckWriteback(string root)
    {
        using var operations = new MirrorFsOperations(root);
        var conn = new FuseConnInfo { want = FuseCapabilities.WritebackCache };
        var config = new FuseConfig();
        operations.Init(ref conn, ref config);
        var path = Path.Combine(root, "writeback");
        File.WriteAllText(path, "abcdef");
        var info = Open(operations, "/writeback", PosixOpenFlags.Write | PosixOpenFlags.Append);
        try
        {
            Equal("abcdef", Read(operations, ref info), "writeback permits reads on originally write-only handles");
            Write(operations, ref info, "X", 2);
        }
        finally { Close(operations, ref info); }
        Equal("abXdef", File.ReadAllText(path), "writeback respects supplied offset instead of appending again");
    }

    private static void CheckTimestamps(string root)
    {
        using var operations = new MirrorFsOperations(root);
        var path = Path.Combine(root, "timestamps");
        File.WriteAllText(path, "seed");
        var initialAtime = new DateTime(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc);
        var initialMtime = new DateTime(2002, 3, 4, 5, 6, 7, DateTimeKind.Utc);
        var explicitAtime = new DateTime(2003, 4, 5, 6, 7, 8, 123, DateTimeKind.Utc);
        var explicitMtime = new DateTime(2004, 5, 6, 7, 8, 9, 456, DateTimeKind.Utc);
        var now = new TimeSpec(int.MinValue - 1L, Native.utime_now());
        var omit = new TimeSpec(int.MaxValue + 1L, Native.utime_omit());
        TimeSpec[] atimes = [omit, now, new(explicitAtime)];
        TimeSpec[] mtimes = [omit, now, new(explicitMtime)];
        var ptr = Marshal.StringToCoTaskMemUTF8("/timestamps");
        try
        {
            for (var i = 0; i < atimes.Length; i++)
            {
                for (var j = 0; j < mtimes.Length; j++)
                {
                    File.SetLastAccessTimeUtc(path, initialAtime);
                    File.SetLastWriteTimeUtc(path, initialMtime);
                    var previousAtime = File.GetLastAccessTimeUtc(path);
                    var previousMtime = File.GetLastWriteTimeUtc(path);
                    var before = DateTime.UtcNow;
                    Equal(0, (int)operations.UTime(FuseHelper.SpanFromIntPtr(ptr), atimes[i], mtimes[j]), "timestamp update result");
                    var after = DateTime.UtcNow;
                    var actualAtime = File.GetLastAccessTimeUtc(path);
                    var actualMtime = File.GetLastWriteTimeUtc(path);
                    CheckFileTime(i, actualAtime, previousAtime, explicitAtime, before, after);
                    CheckFileTime(j, actualMtime, previousMtime, explicitMtime, before, after);
                    if (i == 1 && j == 1)
                    {
                        Equal(actualAtime, actualMtime, "both UTIME_NOW timestamps use the same current time");
                    }
                }
            }
        }
        finally { Marshal.FreeCoTaskMem(ptr); }
    }

    private static void CheckFileTime(int mode, DateTime actual, DateTime previous, DateTime explicitTime, DateTime before, DateTime after)
    {
        if (mode == 1)
        {
            CheckCurrentTime(actual, before, after);
        }
        else
        {
            Equal(mode == 0 ? previous : explicitTime, actual, "omitted timestamps preserved and explicit timestamps applied");
        }
    }

    private static void CheckCurrentTime(DateTime actual, DateTime before, DateTime after)
    {
        // The filesystem clock and DateTime.UtcNow can round differently in either direction.
        Equal(true, actual >= before.AddSeconds(-1) && actual <= after.AddSeconds(1),
            $"UTIME_NOW produced {actual:O} during {before:O} to {after:O} (one second tolerance)");
    }

    private static FuseFileInfo Open(MirrorFsOperations operations, string path, PosixOpenFlags flags, bool create = false)
    {
        var ptr = Marshal.StringToCoTaskMemUTF8(path);
        try
        {
            var info = new FuseFileInfo();
            Native.set_flags(ref info, flags);
            var name = FuseHelper.SpanFromIntPtr(ptr);
            var result = create ? operations.Create(name, 438, ref info) : operations.Open(name, ref info);
            Equal(0, (int)result, "open succeeds");
            return info;
        }
        finally { Marshal.FreeCoTaskMem(ptr); }
    }

    private static unsafe void Write(MirrorFsOperations operations, ref FuseFileInfo info, string text, long position)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        fixed (byte* ptr = bytes)
        {
            var result = operations.Write(default, new((nint)ptr, bytes.Length), position, out var written, ref info);
            Equal(0, (int)result, "write result");
            Equal(bytes.Length, written, "write length");
        }
    }

    private static unsafe string Read(MirrorFsOperations operations, ref FuseFileInfo info, long position = 0)
    {
        var bytes = new byte[1024];
        fixed (byte* ptr = bytes)
        {
            Equal(0, (int)operations.Read(default, new((nint)ptr, bytes.Length), position, out var length, ref info), "read result");
            return Encoding.UTF8.GetString(bytes, 0, length);
        }
    }

    private static void Close(MirrorFsOperations operations, ref FuseFileInfo info)
    {
        Equal(0, (int)operations.Release(default, ref info), "release result");
        Equal(true, info.Context is null, "release frees context");
    }

    private static T Throws<T>(Action action, string message) where T : Exception
    {
        try { action(); }
        catch (T ex)
        {
            _ = Interlocked.Increment(ref assertions);
            return ex;
        }

        throw new InvalidOperationException(message);
    }

    private static void Equal<T>(T expected, T actual, string message)
    {
        Interlocked.Increment(ref assertions);
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException($"{message}: expected {expected}, got {actual}");
        }
    }

    private static class Native
    {
        [DllImport("open_flags_tests", EntryPoint = "error_codes", CallingConvention = CallingConvention.Cdecl)]
        internal static extern void ErrorCodes(out int notImplemented, out int notSupported, out int nameTooLong);

        [DllImport("open_flags_tests", EntryPoint = "set_file_times", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int SetFileTimes(SafeHandle fd, long access, long modification);

        [DllImport("open_flags_tests", EntryPoint = "set_future_mtime", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int SetFutureMtime([MarshalAs(UnmanagedType.LPUTF8Str)] string path, long seconds);

        [DllImport("open_flags_tests", EntryPoint = "libc_time_size", CallingConvention = CallingConvention.Cdecl)]
        internal static extern nuint LibcTimeSize();

        [DllImport("open_flags_tests", EntryPoint = "time_size", CallingConvention = CallingConvention.Cdecl)]
        internal static extern nuint TimeSize();

        [DllImport("open_flags_tests", EntryPoint = "file_info_size", CallingConvention = CallingConvention.Cdecl)]
        internal static extern nuint FileInfoSize();
        [DllImport("open_flags_tests", EntryPoint = "set_option", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int SetOption(ref FuseFileInfo info, uint bit);
        [DllImport("open_flags_tests", EntryPoint = "get_direct_io", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int GetDirectIo(ref FuseFileInfo info);
        [DllImport("open_flags_tests", EntryPoint = "set_flush", CallingConvention = CallingConvention.Cdecl)]
        internal static extern void SetFlush(ref FuseFileInfo info);
        [DllImport("open_flags_tests", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int open_flag_value(uint index);
        [DllImport("open_flags_tests", CallingConvention = CallingConvention.Cdecl)]
        internal static extern void set_flags(ref FuseFileInfo info, int flags);
        [DllImport("open_flags_tests", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int get_flags(ref FuseFileInfo info);
        [DllImport("open_flags_tests", CallingConvention = CallingConvention.Cdecl)]
        internal static extern nuint flags_size();
        [DllImport("open_flags_tests", CallingConvention = CallingConvention.Cdecl)]
        internal static extern nuint file_info_offset(uint index);
        [DllImport("open_flags_tests", CallingConvention = CallingConvention.Cdecl)]
        internal static extern nint utime_now();
        [DllImport("open_flags_tests", CallingConvention = CallingConvention.Cdecl)]
        internal static extern nint utime_omit();
    }
}