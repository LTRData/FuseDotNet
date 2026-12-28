#define _GNU_SOURCE
#define FUSE_USE_VERSION 31
#include <fuse.h>
#include <errno.h>
#include <fcntl.h>
#include <stddef.h>
#include <sys/stat.h>

void error_codes(int *not_implemented, int *not_supported, int *name_too_long)
{
    *not_implemented = ENOSYS;
    *not_supported = ENOTSUP;
    *name_too_long = ENAMETOOLONG;
}

int open_flag_value(unsigned int index)
{
    const int values[] = { O_RDONLY, O_WRONLY, O_RDWR, O_ACCMODE, O_NONBLOCK,
        O_APPEND, O_ASYNC, O_SYNC, O_NOFOLLOW, O_CREAT, O_TRUNC, O_EXCL,
        O_NOCTTY, O_DIRECT, O_DIRECTORY, O_CLOEXEC, O_DSYNC,
#ifdef __FreeBSD__
        O_SHLOCK, O_EXLOCK, O_EXEC, O_SEARCH, O_TTY_INIT, O_VERIFY, O_RESOLVE_BENEATH
#else
        -1, -1, -1, -1, -1, -1, -1
#endif
    };
    return index < sizeof(values) / sizeof(values[0]) ? values[index] : -1;
}

size_t time_size(void) { return sizeof(time_t); }
size_t file_info_size(void) { return sizeof(struct fuse_file_info); }

// C bit-fields cannot be addressed with offsetof. Set one named member at a time.
int set_option(struct fuse_file_info *info, unsigned int bit)
{
    switch (bit) {
    case 0: info->writepage = 1; break;
    case 1: info->direct_io = 1; break;
    case 2: info->keep_cache = 1; break;
    case 3: info->flush = 1; break;
    case 4: info->nonseekable = 1; break;
    case 5: info->flock_release = 1; break;
#if FUSE_MINOR_VERSION >= 5
    case 6: info->cache_readdir = 1; break;
#endif
#if FUSE_MINOR_VERSION >= 11
    case 7: info->noflush = 1; break;
#endif
#ifdef HAVE_PARALLEL_DIRECT_WRITES
    case 8: info->parallel_direct_writes = 1; break;
#endif
    default: return 0;
    }
    return 1;
}

int get_direct_io(const struct fuse_file_info *info) { return info->direct_io; }
void set_flush(struct fuse_file_info *info) { info->flush = 1; }

void set_flags(struct fuse_file_info *info, int flags) { info->flags = flags; }
int get_flags(const struct fuse_file_info *info) { return info->flags; }
size_t flags_size(void) { return sizeof(((struct fuse_file_info *)0)->flags); }
size_t file_info_offset(unsigned int index)
{
    const size_t offsets[] = { offsetof(struct fuse_file_info, flags), offsetof(struct fuse_file_info, fh),
        offsetof(struct fuse_file_info, lock_owner), offsetof(struct fuse_file_info, poll_events) };
    return index < sizeof(offsets) / sizeof(offsets[0]) ? offsets[index] : (size_t)-1;
}

long utime_now(void) { return UTIME_NOW; }
long utime_omit(void) { return UTIME_OMIT; }
