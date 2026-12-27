#!/bin/sh
set -eu
cd "$(dirname "$0")/../.."
# Keep loadable native helpers beside the test outputs, since /tmp may be noexec.
mkdir -p "$PWD/Tests/Debug"
native_dir=$(mktemp -d "$PWD/Tests/Debug/native.XXXXXX")
trap 'rm -rf "$native_dir"' EXIT HUP INT TERM

# FUSE_CFLAGS can select headers from a non-system libfuse installation.
# The minor version alone cannot distinguish the 3.14.0 and 3.14.1 bitfields.
cflags=${FUSE_CFLAGS:-$(pkg-config --cflags fuse3)}
if printf '%s\n' '#define FUSE_USE_VERSION 31' '#include <fuse.h>' \
    'struct fuse_file_info fi = { .parallel_direct_writes = 1 };' \
    | cc -D_FILE_OFFSET_BITS=64 $cflags -x c -fsyntax-only - 2>/dev/null; then
    cflags="$cflags -DHAVE_PARALLEL_DIRECT_WRITES"
fi
target_framework=${TEST_TARGET_FRAMEWORK:-net10.0}
cc -Wall -Wextra -Werror -D_FILE_OFFSET_BITS=64 -fPIC -shared \
    $cflags Tests/OpenFlagsTests/native.c Tests/OpenFlagsTests/time64.c -o "$native_dir/libopen_flags_tests.so"
export LD_LIBRARY_PATH="$native_dir${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}"
if [ "$target_framework" = netstandard2.1 ]; then
    assembly="${TEST_PUBLISH_DIR:?Set TEST_PUBLISH_DIR to the published Mono test directory}/FuseDotNet.OpenFlagsTests.dll"
    mono "$assembly"
    if [ "${REQUIRE_LEGACY_GLIBC:-0}" = 1 ]; then
        # Simulate a pre-time64 kernel only for the fallback checks. The full
        # suite needs the real syscall to create its future-dated fixtures.
        strace -f -qq -e trace=utimensat_time64 -e inject=utimensat_time64:error=ENOSYS \
            -o "$native_dir/time64.trace" mono "$assembly" --no-time64-syscall
        grep -q 'ENOSYS.*(INJECTED)' "$native_dir/time64.trace"
    fi
elif [ -n "${TEST_PUBLISH_DIR:-}" ]; then
    "$TEST_PUBLISH_DIR/FuseDotNet.OpenFlagsTests"
else
    "${DOTNET:-dotnet}" run --project Tests/OpenFlagsTests/FuseDotNet.OpenFlagsTests.csproj \
        -c Debug -f "$target_framework" -p:TargetFrameworks="$target_framework"
fi
