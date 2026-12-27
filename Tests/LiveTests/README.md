# Live FUSE tests on Linux and FreeBSD

Each run mounts a test-only MirrorFs subclass in the foreground with a disposable backing
directory. The C client replaces an open file from outside the mount and unlinks another
through the mount. It verifies that each `ftruncate` affects the original open file, checks
the data read through the unlinked handle and tests a shared mapping with `direct_io` set.
The script unmounts and removes its test data on exit. A failed unmount leaves the directory
in place. Choose a writable, executable `TMPDIR` where the account can mount and unmount.

## Linux

Run as a regular user with a working `fusermount3`, a username the helper can resolve, access to
`/dev/fuse` and permission to mount and unmount. Install the .NET 11 SDK, both runtimes,
a C compiler, libfuse 3, util-linux and coreutils.

The script uses `/run/user/$(id -u)` for the disposable test directory when it is writable
and accessible, falling back to `/var/tmp`. A nonempty `TMPDIR` overrides both.

```sh
TEST_TARGET_FRAMEWORK=net10.0 sh Tests/LiveTests/run.sh
TEST_TARGET_FRAMEWORK=net11.0 sh Tests/LiveTests/run.sh
```

The first mount checks that shared mmap fails. The second
requests DirectIoAllowMmap when advertised and verifies a shared mapping can read the file.
Use a recent Linux kernel and libfuse 3.18.x to exercise both cases. A SKIP means the positive
mapping case still needs qualification. Set `REQUIRE_DIRECT_IO_MMAP=1` to fail when the
capability is unavailable. The [platform workflow](../../.github/workflows/platform-tests.yml)
requires both cases on Ubuntu 26.04 x64 and ARM64. Local runs remain opt-in and require no
changes to the default MirrorFs configuration.

## FreeBSD

The FreeBSD 15 amd64 CI guest uses the .NET 10 SDK, `fusefs-libs3`, `pkgconf` and the base
system compiler and mount tools. Load the kernel module as root if needed. Run the test as
an account with permission to use `/dev/fuse`, mount with `mount_fusefs` and unmount with
`umount`. The CI guest runs these commands as root.

```sh
kldload -n fusefs
TEST_TARGET_FRAMEWORK=net10.0 sh Tests/LiveTests/run.sh
```

FreeBSD uses one mount. Its [kernel regression test](https://github.com/freebsd/freebsd-src/blob/188a89823921121b43c933fdee8060a1775d8dab/tests/sys/fs/fusefs/write.cc#L1161-L1202)
expects a shared mapping to work when a file is opened with `direct_io`. The client must
read the expected byte through the mapping without negotiating Linux's `DirectIoAllowMmap`.
