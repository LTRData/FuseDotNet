#define FUSE_USE_VERSION 31
#include <fuse.h>
#include <stddef.h>

// Cross-compile with the same headers as the x64 callback tests. Before
// libfuse 3.17, only i386 packs fh immediately after the first 12 bytes.
#if !defined(__linux__) || !(defined(__i386__) || defined(__arm__))
#error "Compile this test for Linux i386 or ARM32"
#endif

#if defined(__i386__) && FUSE_MINOR_VERSION < 17
#define HANDLE_OFFSET 12
_Static_assert(sizeof(struct fuse_file_info) == 32, "compact file info");
#else
#define HANDLE_OFFSET 16
#endif

_Static_assert(sizeof(void *) == 4, "32-bit pointers");
_Static_assert(sizeof(struct fuse_context) == 24, "context size");
_Static_assert(offsetof(struct fuse_context, uid) == 4, "request uid");
_Static_assert(offsetof(struct fuse_context, gid) == 8, "request gid");
_Static_assert(offsetof(struct fuse_context, pid) == 12, "request pid");
_Static_assert(offsetof(struct fuse_context, umask) == 20, "request umask");
_Static_assert(sizeof(off_t) == 8, "truncate size");
_Static_assert(offsetof(struct fuse_file_info, flags) == 0, "flags");
_Static_assert(offsetof(struct fuse_file_info, fh) == HANDLE_OFFSET, "file handle");
_Static_assert(offsetof(struct fuse_file_info, lock_owner) == HANDLE_OFFSET + 8, "lock owner");
_Static_assert(offsetof(struct fuse_file_info, poll_events) == HANDLE_OFFSET + 16, "poll events");
