// Set timestamps independently of the time ABI used by the libfuse headers.
#if defined(__linux__)
#undef _TIME_BITS
#define _TIME_BITS 64
#endif
#define _POSIX_C_SOURCE 200809L
#include <fcntl.h>
#include <stdint.h>
#include <sys/stat.h>
#include <time.h>

_Static_assert(sizeof(time_t) == 8, "The timestamp fixture requires 64-bit time_t");

int set_file_times(int fd, int64_t access, int64_t modification)
{
    const struct timespec times[] = { { access, 123456789 }, { modification, 987654321 } };
    return futimens(fd, times);
}

int set_future_mtime(const char *path, int64_t seconds)
{
    const struct timespec times[] = { { 0, UTIME_OMIT }, { seconds, 987654321 } };
    return utimensat(AT_FDCWD, path, times, 0);
}
