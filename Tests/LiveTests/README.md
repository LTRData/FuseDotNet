# Linux live FUSE tests

Run as a regular user with a working `fusermount3`, a username the helper can resolve, access to
`/dev/fuse` and permission to mount and unmount. Install the .NET 11 SDK, both runtimes,
a C compiler, libfuse 3, util-linux and coreutils.

The script uses `/run/user/$(id -u)` for the disposable test directory when it is writable
and accessible, falling back to `/var/tmp`. A nonempty `TMPDIR` overrides both. Choose a
directory where the test client can execute and `fusermount3` can mount and unmount.

```sh
TEST_TARGET_FRAMEWORK=net10.0 sh Tests/LiveTests/run.sh
TEST_TARGET_FRAMEWORK=net11.0 sh Tests/LiveTests/run.sh
```

Each run mounts a test-only MirrorFs subclass in the foreground with a disposable backing
directory. The C client replaces an open file from outside the mount and unlinks another
through the mount. It checks which file changes after each ftruncate. The script unmounts
and removes its test data on exit. A failed unmount leaves the directory in place.

The test sets direct_io on open. The first mount checks that shared mmap fails. The second
requests DirectIoAllowMmap when advertised and verifies a shared mapping can read the file.
Use a recent Linux kernel and libfuse 3.18.x to exercise both cases. A SKIP means the positive
mapping case still needs qualification. Set `REQUIRE_DIRECT_IO_MMAP=1` to fail when the
capability is unavailable. The [platform workflow](../../.github/workflows/platform-tests.yml)
requires both cases on Ubuntu 26.04 x64 and ARM64. Local runs remain opt-in and require no
changes to the default MirrorFs configuration.
