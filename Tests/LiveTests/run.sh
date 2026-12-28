#!/bin/sh
set -eu
cd "$(dirname "$0")/../.."
case $(uname -s) in
    Linux)
        tools="fusermount3 mountpoint"
        modes="deny allow"
        is_mounted() { mountpoint -q "$work/mount"; }
        unmount_test() { fusermount3 -u "$work/mount"; }
        ;;
    FreeBSD)
        tools="mount mount_fusefs umount"
        modes=freebsd
        # Non-verbose mount reads the mount table without querying the server.
        is_mounted() { mount -t fusefs | grep -Fq " on $work/mount (fusefs"; }
        unmount_test() { umount "$work/mount"; }
        ;;
    *)
        echo "Live tests require Linux or FreeBSD" >&2
        exit 1
        ;;
esac
for tool in cc timeout truncate $tools; do
    command -v "$tool" >/dev/null || { echo "Missing $tool" >&2; exit 1; }
done
target=${TEST_TARGET_FRAMEWORK:-net10.0}
# Assemble the foreground server command before changing to the mount workspace.
if [ "$target" = netstandard2.1 ]; then
    publish=$(cd -P "${TEST_PUBLISH_DIR:?Set TEST_PUBLISH_DIR to the published Mono server directory}" && pwd)
    mono_root=${MONO_ARMHF_PATH:-${MONO_I386_PATH:-}}
    if [ -n "$mono_root" ]; then
        # Use the private runtime only for the server. The helper and client run on the host.
        mono_root=$(cd -P "$mono_root" && pwd)
        libs="$mono_root/lib"
        if [ -n "${MONO_ARMHF_PATH:-}" ]; then
            set -- "$libs/ld-linux-armhf.so.3"
            if [ -n "${QEMU_ARM:-}" ]; then
                set -- "$QEMU_ARM" "$@"
            fi
        elif [ "${REQUIRE_MUSL_TIME64:-0}" = 1 ]; then
            set -- "$libs/ld-musl-i386.so.1"
        else
            set -- "$libs/ld-linux.so.2"
        fi
        set -- env "MONO_PATH=$libs/mono/4.5:$libs/mono/4.5/Facades" "MONO_CFG_DIR=$mono_root/etc" \
            "$@" --library-path "$libs" "$mono_root/bin/mono-sgen"
    else
        set -- mono
    fi
    set -- "$@" "$publish/FuseDotNet.LiveTests.dll"
elif [ -n "${ARMHF_LIBRARY_PATH:-}" ]; then
    publish=$(cd -P "${TEST_PUBLISH_DIR:?Set TEST_PUBLISH_DIR to the published linux-arm server directory}" && pwd)
    libs=$(cd -P "$ARMHF_LIBRARY_PATH" && pwd)
    if [ "${REQUIRE_MUSL_TIME64:-0}" = 1 ]; then
        # The Alpine runtime uses a framework-dependent DLL and resolves its
        # hostfxr relative to the executable (the private loader named dotnet).
        export DOTNET_ROOT="$libs/dotnet" ICU_DATA="$libs/icu/"
        set -- "$DOTNET_ROOT/dotnet" --library-path "$libs" "$DOTNET_ROOT/host-arm" "$publish/FuseDotNet.LiveTests.dll"
    else
        # When invoked through ld.so, the .NET app host looks for its DLL beside the loader.
        loader="$publish/ld-linux-armhf.so.3"
        cp "$libs/ld-linux-armhf.so.3" "$loader"
        set -- "$loader" --library-path "$libs" "$publish/FuseDotNet.LiveTests"
    fi
    if [ -n "${QEMU_ARM:-}" ]; then
        set -- "$QEMU_ARM" "$@"
    fi
elif [ -n "${TEST_PUBLISH_DIR:-}" ]; then
    publish=$(cd -P "$TEST_PUBLISH_DIR" && pwd)
    set -- "${DOTNET:-dotnet}" "$publish/FuseDotNet.LiveTests.dll"
else
    dotnet=${DOTNET:-dotnet}
    "$dotnet" build Tests/LiveTests/FuseDotNet.LiveTests.csproj -c Debug -f "$target" -p:TargetFrameworks="$target"
    set -- "$dotnet" "$PWD/Tests/Debug/$target/FuseDotNet.LiveTests.dll"
fi
# Some fusermount3 profiles allow mounts under /run/user but restrict /var/tmp.
work_root=${TMPDIR:-}
if [ -z "$work_root" ]; then
    work_root="/run/user/$(id -u)"
    if [ ! -d "$work_root" ] || [ ! -w "$work_root" ] || [ ! -x "$work_root" ]; then
        work_root=/var/tmp
    fi
fi
work=$(mktemp -d "$work_root/fusedotnet-live.XXXXXXXX")
cleanup() {
    if is_mounted; then
        unmount_test || return 1
    fi
    if [ -n "${pid:-}" ]; then
        wait "$pid" || true
    fi
    # Never descend through a mount point during cleanup.
    if [ -d "$work/mount" ]; then rmdir "$work/mount" || return 1; fi
    rm -rf "$work"
}
trap cleanup EXIT
trap 'exit 1' INT TERM
cc -Wall -Wextra -Werror -pthread Tests/LiveTests/client.c -o "$work/client"
cd -P "$work"
work=$PWD
ulimit -c 0
mkdir mount backing
for mode in $modes; do
    echo "Live mount ($target, $mode)"
    printf original > backing/file
    printf seed > backing/unsupported
    printf replacement > backing/replacement
    printf abcdef > backing/unlink
    printf seed > backing/append
    printf seed > backing/mixed
    printf preserve > backing/allocation
    printf M > backing/map
    truncate -s 4096 backing/map
    "$@" "$work/backing" "$work/mount" "$mode" > server.log 2>&1 &
    pid=$!
    attempts=0
    limit=100
    # The Alpine .NET runtime can take longer to start under user-mode emulation.
    if [ -n "${QEMU_ARM:-}" ] && [ "${REQUIRE_MUSL_TIME64:-0}" = 1 ]; then limit=1200; fi
    until is_mounted; do
        if ! kill -0 "$pid" 2>/dev/null || [ "$attempts" -ge "$limit" ]; then
            cat server.log
            kill "$pid" 2>/dev/null || true
            exit 1
        fi
        attempts=$((attempts + 1))
        sleep 0.1
    done
    # Wait for the init callback before checking what the kernel advertised.
    timeout 10 stat mount/map >/dev/null
    cat server.log
    ran_client=0
    if [ "$mode" = allow ] && grep -q 'capable=False' server.log; then
        if [ "${REQUIRE_DIRECT_IO_MMAP:-0}" = 1 ]; then
            echo "FAIL: kernel or libfuse does not advertise DirectIoAllowMmap" >&2
            exit 1
        fi
        echo "SKIP: kernel or libfuse does not advertise DirectIoAllowMmap"
    else
        timeout 20 ./client "$mode"
        ran_client=1
    fi
    if [ "$mode" = freebsd ]; then
        # Exercise the same runtime as the server. Keep umount for cleanup on failure.
        timeout 10 "$@" --unmount "$work/mount"
        if is_mounted; then
            echo "FAIL: Fuse.Unmount left the test filesystem mounted" >&2
            exit 1
        fi
        echo "PASS: Fuse.Unmount removed the FreeBSD mount"
    else
        unmount_test
    fi
    wait "$pid"
    pid=
    # Release can run after close returns. Check after both handles are gone.
    if [ "$ran_client" = 1 ]; then
        if [ "$mode" != freebsd ]; then
            # Linux omits credentials on release. libfuse also uses this
            # context to unlink the hidden file after its final close.
            for operation in ReleaseDir "Hidden Release" "Hidden Unlink"; do
                if ! grep -Fxq "$operation caller=False" server.log; then
                    cat server.log
                    echo "FAIL: expected $operation without caller credentials" >&2
                    exit 1
                fi
            done
            echo "PASS: no caller for ReleaseDir, Release and hidden-file cleanup"
        fi
        printf seedWZ | cmp - backing/mixed
        echo "PASS: positioned write and append through separate handles survived release"
    fi
    echo "PASS: unmounted and server exited ($mode)"
done
