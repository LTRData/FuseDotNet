#define _GNU_SOURCE
#define _FILE_OFFSET_BITS 64
#include <assert.h>
#include <errno.h>
#include <fcntl.h>
#include <pthread.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/mman.h>
#include <sys/stat.h>
#ifdef __linux__
#include <sys/syscall.h>
#endif
#include <unistd.h>

static void *check_context(void *unused)
{
    (void)unused;
    // Issue the request from a worker so Linux's thread ID differs from getpid().
#ifdef __linux__
    int expected_pid = (int)syscall(SYS_gettid);
    assert(expected_pid != getpid());
#else
    int expected_pid = getpid();
#endif
    mode_t previous = umask(0027);
    assert(mkdir("mount/caller", 0777) == 0);
    umask(previous);

    FILE *file = fopen("backing/caller/context", "r");
    assert(file != NULL);
    unsigned uid, gid, mask;
    int pid;
    assert(fscanf(file, "%u %u %d %u", &uid, &gid, &pid, &mask) == 4);
    assert(fclose(file) == 0);
    assert(uid == geteuid() && gid == getegid());
    assert(pid == expected_pid && mask == 0027);
    assert(unlink("backing/caller/context") == 0);
    assert(rmdir("backing/caller") == 0);
    puts("PASS: MkDir context matches client credentials, caller ID and umask");
    return NULL;
}

static off_t length(const char *path)
{
    struct stat st;
    assert(stat(path, &st) == 0);
    return st.st_size;
}

static void check_mixed_writes(void)
{
    int first = open("mount/mixed", O_RDWR);
    int second = open("mount/mixed", O_WRONLY | O_APPEND);
    assert(first >= 0 && second >= 0);
    assert(pwrite(first, "W", 1, 4) == 1);
    assert(write(second, "Z", 1) == 1);
    assert(close(second) == 0);
    assert(close(first) == 0);
}

#ifdef __linux__
static void check_allocation(void)
{
    int fd = open("mount/allocation", O_RDWR);
    assert(fd >= 0);
    assert(fallocate(fd, 0, 0, 1) == 0);
    assert(length("backing/allocation") == 8);
    assert(fallocate(fd, FALLOC_FL_KEEP_SIZE, 0, 2048) == -1 && errno == EOPNOTSUPP);
    assert(length("backing/allocation") == 8);
    assert(fallocate(fd, 0, 1024, 1024) == 0);
    assert(length("backing/allocation") == 2048);
    assert(close(fd) == 0);

    fd = open("backing/allocation", O_RDONLY);
    char bytes[8];
    assert(fd >= 0 && read(fd, bytes, sizeof(bytes)) == 8);
    assert(memcmp(bytes, "preserve", 8) == 0);
    assert(close(fd) == 0);
    puts("PASS: fallocate still works after an unsupported mode and preserves existing data");
}
#endif

static void check_backing_times(int backing, const struct timespec times[2])
{
    struct stat attr;
    assert(fstat(backing, &attr) == 0);
    assert(attr.st_atim.tv_sec == times[0].tv_sec && attr.st_atim.tv_nsec == times[0].tv_nsec);
    assert(attr.st_mtim.tv_sec == times[1].tv_sec && attr.st_mtim.tv_nsec == times[1].tv_nsec);
}

static void check_future_open(const char *source, const char *path, int64_t seconds, int time32)
{
    // Use a fresh name for each lookup to keep cached attributes out of the test.
    int backing = open(source, O_CREAT | O_EXCL | O_RDWR, 0600);
    assert(backing >= 0);
    assert(write(backing, "seed", 4) == 4);
    const struct timespec times[] = { { 0, UTIME_OMIT }, { seconds, 123456789 } };
    assert(futimens(backing, times) == 0);

    int fd = open(path, O_RDWR);
    struct stat attr;
    if (!time32) {
        assert(fd >= 0);
        char bytes[8];
        assert(pread(fd, bytes, sizeof(bytes), 0) == 4 && memcmp(bytes, "seed", 4) == 0);
        assert(fstat(fd, &attr) == 0);
        assert(attr.st_mtim.tv_sec == seconds && attr.st_mtim.tv_nsec == 123456789);
        assert(fstat(backing, &attr) == 0);
        assert(attr.st_mtim.tv_sec == seconds && attr.st_mtim.tv_nsec == 123456789);

        const off_t offset = (1LL << 32) + 7;
        assert(pwrite(fd, "Z", 1, offset) == 1);
        assert(pread(fd, bytes, sizeof(bytes), offset) == 1 && bytes[0] == 'Z');
        assert(ftruncate(fd, offset) == 0 && length(source) == offset);

        // Check the backing file directly so cached mount attributes cannot
        // hide a truncated timestamp or an update that never reached MirrorFs.
        const struct timespec by_path[] = { { seconds, 123456789 }, { seconds + 1, 987654321 } };
        assert(utimensat(AT_FDCWD, path, by_path, 0) == 0);
        check_backing_times(backing, by_path);
        const struct timespec by_fd[] = { by_path[1], by_path[0] };
        assert(futimens(fd, by_fd) == 0);
        check_backing_times(backing, by_fd);
        puts("PASS: time64 utimensat and futimens preserve seconds and nanoseconds");
        assert(close(fd) == 0);
        puts("PASS: time64 open, precise mtime and I/O beyond 4 GiB");
    } else {
        assert(fd == -1 && errno == EOVERFLOW);
        assert(stat(path, &attr) == -1 && errno == EOVERFLOW);
        puts("PASS: time32 lookup reports EOVERFLOW before open");
    }
    assert(close(backing) == 0);
    assert(unlink(source) == 0);
}

int main(int argc, char **argv)
{
    assert(argc == 2);
    pthread_t worker;
    assert(pthread_create(&worker, NULL, check_context, NULL) == 0);
    assert(pthread_join(worker, NULL) == 0);
#ifdef __linux__
    // Exercise RELEASEDIR as well as RELEASE of the open file unlinked below.
    int directory = open("mount", O_RDONLY | O_DIRECTORY);
    assert(directory >= 0);
    assert(close(directory) == 0);

    // ENOSYS would make Linux report success and suppress future open calls.
    assert(open("mount/unsupported", O_RDONLY) == -1 && errno == EOPNOTSUPP);
#endif
    int fd = open("mount/file", O_RDWR);
    assert(fd >= 0);
    char first;
    assert(pread(fd, &first, 1, 0) == 1 && first == 'o');
    struct stat mode;
    assert(chmod("mount/file", 0700) == 0);
    assert(stat("backing/file", &mode) == 0 && (mode.st_mode & 07777) == 0700);
    assert(stat("mount/file", &mode) == 0 && (mode.st_mode & 07777) == 0700);
    assert(fchmod(fd, 0751) == 0);
    assert(stat("backing/file", &mode) == 0 && (mode.st_mode & 07777) == 0751);
    assert(fstat(fd, &mode) == 0 && (mode.st_mode & 07777) == 0751);
    puts("PASS: chmod and fchmod report exact backing permissions");
    assert(rename("backing/file", "backing/original") == 0);
    assert(rename("backing/replacement", "backing/file") == 0);
    assert(ftruncate(fd, 3) == 0);
    struct stat attr;
    assert(fstat(fd, &attr) == 0 && attr.st_size == 3);
    assert(length("backing/original") == 3);
    assert(length("backing/file") == 11);
    assert(close(fd) == 0);

    fd = open("mount/unlink", O_RDWR);
    assert(fd >= 0);
    assert(unlink("mount/unlink") == 0);
    assert(ftruncate(fd, 2) == 0);
    assert(fstat(fd, &attr) == 0 && attr.st_size == 2);
    char bytes[8];
    assert(pread(fd, bytes, sizeof(bytes), 0) == 2);
    assert(memcmp(bytes, "ab", 2) == 0);
    assert(close(fd) == 0);
    puts("PASS: ftruncate and fstat after replacement and unlink");

    check_mixed_writes();
#ifdef __linux__
    check_allocation();
#endif

    // The host client is 64-bit even when the mounted server uses time32.
    const char *i386 = getenv("REQUIRE_I386_ON_X64");
    const char *bits = getenv("ARM32_TIME_BITS");
    if (i386 && strcmp(i386, "1") == 0) {
        bits = getenv("I386_TIME_BITS");
        if (!bits)
            bits = "32";
    }
    int time32 = bits && strcmp(bits, "32") == 0;
    check_future_open("backing/time2038", "mount/time2038", INT32_MAX + 1LL, time32);
    check_future_open("backing/time2100", "mount/time2100", 4102444800LL, time32);

    fd = open("mount/append", O_RDWR | O_APPEND);
    assert(fd >= 0);
    assert(write(fd, "A", 1) == 1);
    if (strcmp(argv[1], "freebsd") == 0) {
        // FreeBSD fusefs supplies the append offset and forwards only the
        // access mode. Keep all writes visible to the kernel through the mount.
        assert(lseek(fd, 0, SEEK_SET) == 0);
        assert(write(fd, "B", 1) == 1);
        assert(pread(fd, bytes, sizeof(bytes), 0) == 6);
        assert(memcmp(bytes, "seedAB", 6) == 0);
        puts("PASS: append uses the mounted file's end after seek");
    } else {
        int external = open("backing/append", O_RDWR | O_APPEND);
        assert(external >= 0);
        assert(write(external, "B", 1) == 1);
        assert(write(fd, "C", 1) == 1);
        assert(pread(external, bytes, sizeof(bytes), 0) == 7);
        assert(memcmp(bytes, "seedABC", 7) == 0);
        assert(close(external) == 0);
        puts("PASS: native append preserves an external writer's data");
    }
    assert(close(fd) == 0);

    fd = open("mount/map", O_RDWR);
    assert(fd >= 0);
    char *map = mmap(NULL, 4096, PROT_READ | PROT_WRITE, MAP_SHARED, fd, 0);
    if (strcmp(argv[1], "allow") == 0 || strcmp(argv[1], "freebsd") == 0) {
        if (map == MAP_FAILED)
            perror("mmap");
        assert(map != MAP_FAILED);
        assert(map[0] == 'M');
        assert(munmap(map, 4096) == 0);
        puts("PASS: shared direct I/O mapping readable");
    } else {
        assert(strcmp(argv[1], "deny") == 0);
        assert(map == MAP_FAILED && errno == ENODEV);
        puts("PASS: shared direct I/O mapping rejected");
    }
    assert(close(fd) == 0);
    return 0;
}
