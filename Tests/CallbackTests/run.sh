#!/bin/sh
set -eu
cd "$(dirname "$0")/../.."
# Keep loadable native helpers beside the test outputs, since /tmp may be noexec.
mkdir -p "$PWD/Tests/Debug"
native_dir=$(mktemp -d "$PWD/Tests/Debug/native.XXXXXX")
trap 'rm -rf "$native_dir"' EXIT HUP INT TERM

# FUSE_CFLAGS can select headers from a non-system libfuse installation.
cc -Wall -Wextra -Werror -D_FILE_OFFSET_BITS=64 -fPIC -shared \
    ${FUSE_CFLAGS:-$(pkg-config --cflags fuse3)} \
    Tests/CallbackTests/native.c -o "$native_dir/libcallback_tests.so"
target_framework=${TEST_TARGET_FRAMEWORK:-net10.0}
export LD_LIBRARY_PATH="$native_dir${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}"
if [ "$target_framework" = netstandard2.1 ]; then
    mono "${TEST_PUBLISH_DIR:?Set TEST_PUBLISH_DIR to the published Mono test directory}/FuseDotNet.CallbackTests.dll"
elif [ -n "${TEST_PUBLISH_DIR:-}" ]; then
    if [ -f "$TEST_PUBLISH_DIR/FuseDotNet.CallbackTests" ]; then
        "$TEST_PUBLISH_DIR/FuseDotNet.CallbackTests"
    else
        "${DOTNET:-dotnet}" "$TEST_PUBLISH_DIR/FuseDotNet.CallbackTests.dll"
    fi
else
    "${DOTNET:-dotnet}" run --project Tests/CallbackTests/FuseDotNet.CallbackTests.csproj \
        -c Debug -f "$target_framework" -p:TargetFrameworks="$target_framework"
fi
