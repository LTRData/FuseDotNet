// Set timestamps independently of the time ABI used by the libfuse headers.
#if defined(__linux__)
#define _GNU_SOURCE
#undef _TIME_BITS
#define _TIME_BITS 64
#include <sys/syscall.h>
#include <unistd.h>
#else
#define _POSIX_C_SOURCE 200809L
#endif
#include <fcntl.h>
#include <stddef.h>
#include <stdint.h>
#include <sys/stat.h>
#include <time.h>

#ifdef SYS_utimensat_time64
#include <errno.h>
#include <linux/time_types.h>
#include <stdio.h>

// Mono redirects only the two fixed syscall signatures in the test assembly.
// The native fixtures and libc's own calls still use the real syscall.
long fail_utimensat_time64(long number, int fd, const char *path, const struct __kernel_timespec *times, int flags)
{
    if (number != SYS_utimensat_time64 || !times || flags != 0 || (path ? fd != AT_FDCWD : fd < 0)) {
        errno = EINVAL;
        return -1;
    }

    fputs(path ? "ENOSYS: path\n" : "ENOSYS: handle\n", stderr);
    errno = ENOSYS;
    return -1;
}
#else
_Static_assert(sizeof(time_t) == 8, "The timestamp fixture requires time64 support");
#endif

// Unlike time_size() in native.c this reports the widest time ABI offered by libc.
size_t libc_time_size(void) { return sizeof(time_t); }

static int set_times(int fd, const char *path, int64_t access, long access_ns, int64_t modification)
{
#ifdef SYS_utimensat_time64
    // Older glibc ignores _TIME_BITS. Seed future dates independently of
    // MirrorFs using the kernel ABI. A NULL path targets the open descriptor.
    if (sizeof(time_t) == 4) {
        const struct __kernel_timespec times[] = { { access, access_ns }, { modification, 987654321 } };
        return syscall(SYS_utimensat_time64, fd, path, times, 0);
    }
#endif
    const struct timespec times[] = { { access, access_ns }, { modification, 987654321 } };
    return path ? utimensat(fd, path, times, 0) : futimens(fd, times);
}

int set_file_times(int fd, int64_t access, int64_t modification)
{
    return set_times(fd, NULL, access, 123456789, modification);
}

int set_future_mtime(const char *path, int64_t seconds)
{
    return set_times(AT_FDCWD, path, 0, UTIME_OMIT, seconds);
}
