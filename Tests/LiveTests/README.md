# Linux live FUSE tests

Run as a regular user with a working `fusermount3`, a resolvable local account, access to
`/dev/fuse` and permission to mount and unmount. Install the .NET 11 SDK, both runtimes,
a C compiler, libfuse 3, util-linux and coreutils. Choose an executable, local filesystem
for `TMPDIR` (defaults to `/var/tmp` in this script).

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
mapping case still needs qualification. These are opt-in tests and require no changes to
the default MirrorFs configuration.
