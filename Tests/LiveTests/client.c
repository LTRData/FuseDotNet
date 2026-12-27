#define _FILE_OFFSET_BITS 64
#include <assert.h>
#include <errno.h>
#include <fcntl.h>
#include <stdio.h>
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

int main(int argc, char **argv)
{
    assert(argc == 2);
    int fd = open("mount/file", O_RDWR);
    assert(fd >= 0);
    assert(rename("backing/file", "backing/original") == 0);
    assert(rename("backing/replacement", "backing/file") == 0);
    assert(ftruncate(fd, 3) == 0);
    assert(length("backing/original") == 3);
    assert(length("backing/file") == 11);
    assert(close(fd) == 0);

    fd = open("mount/unlink", O_RDWR);
    assert(fd >= 0);
    assert(unlink("mount/unlink") == 0);
    assert(ftruncate(fd, 2) == 0);
    char bytes[8];
    assert(pread(fd, bytes, sizeof(bytes), 0) == 2);
    assert(memcmp(bytes, "ab", 2) == 0);
    assert(close(fd) == 0);
    puts("PASS: ftruncate after replacement and unlink");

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
