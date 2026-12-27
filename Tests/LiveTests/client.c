#define _FILE_OFFSET_BITS 64
#include <assert.h>
#include <errno.h>
#include <fcntl.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/mman.h>
#include <sys/stat.h>
#include <unistd.h>

static off_t length(const char *path)
{
    struct stat st;
    assert(stat(path, &st) == 0);
    return st.st_size;
}

static void check_future_open(const char *source, const char *path, int64_t seconds)
{
    // Use a fresh name for each lookup to keep cached attributes out of the test.
    int backing = open(source, O_CREAT | O_EXCL | O_RDWR, 0600);
    assert(backing >= 0);
    assert(write(backing, "seed", 4) == 4);
    const struct timespec times[] = { { 0, UTIME_OMIT }, { seconds, 123456789 } };
    assert(futimens(backing, times) == 0);

    const char *bits = getenv("I386_TIME_BITS");
    int fd = open(path, O_RDWR);
    struct stat attr;
    if (bits && strcmp(bits, "64") == 0) {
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
        assert(close(fd) == 0);
        puts("PASS: i386 time64 open, precise mtime and I/O beyond 4 GiB");
    } else {
        assert(fd == -1 && errno == EOVERFLOW);
        assert(stat(path, &attr) == -1 && errno == EOVERFLOW);
        puts("PASS: i386 time32 lookup reports EOVERFLOW before open");
    }
    assert(close(backing) == 0);
    assert(unlink(source) == 0);
}

int main(int argc, char **argv)
{
    assert(argc == 2);
    int fd = open("mount/file", O_RDWR);
    assert(fd >= 0);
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

    const char *i386 = getenv("REQUIRE_I386_ON_X64");
    if (i386 && strcmp(i386, "1") == 0) {
        check_future_open("backing/time2038", "mount/time2038", INT32_MAX + 1LL);
        check_future_open("backing/time2100", "mount/time2100", 4102444800LL);
    }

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
