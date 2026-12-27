#!/bin/sh
set -eu
cd "$(dirname "$0")/../.."
for tool in cc fusermount3 mountpoint timeout truncate; do
    command -v "$tool" >/dev/null || { echo "Missing $tool" >&2; exit 1; }
done
target=${TEST_TARGET_FRAMEWORK:-net10.0}
dotnet=${DOTNET:-dotnet}
"$dotnet" build Tests/LiveTests/FuseDotNet.LiveTests.csproj -c Debug -f "$target" -p:TargetFrameworks="$target"
server="$PWD/Tests/Debug/$target/FuseDotNet.LiveTests.dll"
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
    if mountpoint -q "$work/mount"; then
        fusermount3 -u "$work/mount" || return 1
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
cc -Wall -Wextra -Werror Tests/LiveTests/client.c -o "$work/client"
cd "$work"
ulimit -c 0
mkdir mount backing
for mode in deny allow; do
    printf original > backing/file
    printf replacement > backing/replacement
    printf abcdef > backing/unlink
    printf M > backing/map
    truncate -s 4096 backing/map
    "$dotnet" "$server" "$work/backing" "$work/mount" "$mode" > server.log 2>&1 &
    pid=$!
    attempts=0
    until mountpoint -q mount; do
        if ! kill -0 "$pid" 2>/dev/null || [ "$attempts" -ge 100 ]; then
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
    if [ "$mode" = allow ] && grep -q 'capable=False' server.log; then
        if [ "${REQUIRE_DIRECT_IO_MMAP:-0}" = 1 ]; then
            echo "FAIL: kernel or libfuse does not advertise DirectIoAllowMmap" >&2
            exit 1
        fi
        echo "SKIP: kernel or libfuse does not advertise DirectIoAllowMmap"
    else
        timeout 20 ./client "$mode"
    fi
    fusermount3 -u mount
    wait "$pid"
    pid=
done
