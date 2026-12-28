#define FUSE_USE_VERSION 31
#include <fuse.h>
#include <stddef.h>
#include <stdint.h>
#include <string.h>
#include <sys/stat.h>
#include <sys/statvfs.h>

size_t stat_size(void) { return sizeof(struct stat); }
size_t statvfs_size(void) { return sizeof(struct statvfs); }

size_t context_size(void) { return sizeof(struct fuse_context); }

// Model libfuse's reusable, thread-local buffer. Poison padding so a four-byte
// read of FreeBSD's two-byte mode_t would change the result.
const struct fuse_context *test_context(int pid)
{
    static _Thread_local struct fuse_context context;
    memset(&context, 0xA5, sizeof(context));
    context.uid = pid == 0 ? 0 : 0xF1234567u;
    context.gid = pid == 0 ? 0 : 0x87654321u;
    context.pid = pid;
    context.umask = (mode_t)0x12340017u;
    return &context;
}

int invoke_statfs(int (*callback)(const char *, struct statvfs *))
{
    struct statvfs stat = { 0 };
    int result = callback("/", &stat);
    if (result != 0)
        return result;
    return stat.f_bsize == 4096 && stat.f_blocks == 0x100000002ULL && stat.f_namemax == 255 ? 0 : -999;
}

uint32_t capability(unsigned int bit)
{
    switch (bit) {
#ifdef FUSE_CAP_HANDLE_KILLPRIV_V2
    case 21: return FUSE_CAP_HANDLE_KILLPRIV_V2;
#endif
#ifdef FUSE_CAP_EXPIRE_ONLY
    case 26: return FUSE_CAP_EXPIRE_ONLY;
#endif
#ifdef FUSE_CAP_SETXATTR_EXT
    case 27: return FUSE_CAP_SETXATTR_EXT;
#endif
#ifdef FUSE_CAP_DIRECT_IO_ALLOW_MMAP
    case 28: return FUSE_CAP_DIRECT_IO_ALLOW_MMAP;
#endif
#ifdef FUSE_CAP_PASSTHROUGH
    case 29: return FUSE_CAP_PASSTHROUGH;
#endif
#ifdef FUSE_CAP_NO_EXPORT_SUPPORT
    case 30: return FUSE_CAP_NO_EXPORT_SUPPORT;
#endif
#ifdef FUSE_CAP_OVER_IO_URING
    case 31: return FUSE_CAP_OVER_IO_URING;
#endif
    default: return 0;
    }
}

void set_capable(struct fuse_conn_info *conn, uint32_t bits) { conn->capable = bits; }
uint32_t get_want(const struct fuse_conn_info *conn) { return conn->want; }

size_t config_size(void) { return sizeof(struct fuse_config); }
size_t config_prefix_size(void)
{
    return offsetof(struct fuse_config, auto_cache) + sizeof(((struct fuse_config *)0)->auto_cache);
}

size_t config_offset(unsigned int index)
{
#define FIELD(name) offsetof(struct fuse_config, name)
    const size_t offsets[] = {
        FIELD(set_gid), FIELD(gid), FIELD(set_uid), FIELD(uid), FIELD(set_mode), FIELD(umask),
        FIELD(entry_timeout), FIELD(negative_timeout), FIELD(attr_timeout), FIELD(intr),
        FIELD(intr_signal), FIELD(remember), FIELD(hard_remove), FIELD(use_ino),
        FIELD(readdir_ino), FIELD(direct_io), FIELD(kernel_cache), FIELD(auto_cache)
    };
#undef FIELD
    return index < sizeof(offsets) / sizeof(offsets[0]) ? offsets[index] : (size_t)-1;
}

int invoke_link(int (*callback)(const char *, const char *))
{
    return callback("/existing", "/new");
}

int invoke_rename(int (*callback)(const char *, const char *, unsigned int), unsigned int flags)
{
    return callback("/from", "/to", flags);
}

void *invoke_init(void *(*callback)(struct fuse_conn_info *, struct fuse_config *),
                  struct fuse_conn_info *conn, struct fuse_config *config)
{
    return callback(conn, config);
}

// Exercise the actual high-level operation table and native argument widths.
int invoke_metadata(const struct fuse_operations *ops, int which, struct fuse_file_info *fi, int omit_path)
{
    struct stat attr = { 0 };
    const struct timespec times[2] = { { .tv_sec = 10 }, { .tv_sec = 20 } };
    const char *path = omit_path ? NULL : "/file";
    switch (which) {
    case 0: {
        int result = ops->getattr(path, &attr, fi);
        if (result != 0)
            return result;
        if (attr.st_size != 0x100000002LL || attr.st_blocks != 0x100000003LL)
            return -998;
        if (attr.st_ino != 0x100000004ULL || attr.st_blksize != 4096 ||
            attr.st_atim.tv_sec != -2 || attr.st_atim.tv_nsec != 250000000 ||
            (int64_t)attr.st_mtim.tv_sec != (sizeof(time_t) == 8 ? 4102444800LL : 1700000000LL) ||
            attr.st_mtim.tv_nsec != 123456789 || attr.st_ctim.tv_sec != 42 || attr.st_ctim.tv_nsec != 987654321)
            return -999;
        return 0;
    }
    case 1: return ops->chmod(path, 0644, fi);
    case 2: return ops->chown(path, 100, 200, fi);
    case 3: return ops->truncate(path, 0x100000002LL, fi);
    case 4: return ops->utimens(path, times, fi);
    default: return -999;
    }
}

long utime_now(void) { return UTIME_NOW; }
long utime_omit(void) { return UTIME_OMIT; }
size_t timespec_size(void) { return sizeof(struct timespec); }
size_t time_size(void) { return sizeof(time_t); }
size_t timespec_offset(unsigned int index)
{
    const size_t offsets[] = { offsetof(struct timespec, tv_sec), offsetof(struct timespec, tv_nsec) };
    return index < sizeof(offsets) / sizeof(offsets[0]) ? offsets[index] : (size_t)-1;
}

int invoke_utimens(int (*callback)(const char *, const struct timespec[2], struct fuse_file_info *),
                   int64_t atime_sec, long atime_nsec, int64_t mtime_sec, long mtime_nsec,
                   struct fuse_file_info *info)
{
    const struct timespec times[2] = {
        { .tv_sec = atime_sec, .tv_nsec = atime_nsec },
        { .tv_sec = mtime_sec, .tv_nsec = mtime_nsec }
    };
    return callback("/file", times, info);
}
