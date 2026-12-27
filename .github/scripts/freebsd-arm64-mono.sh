#!/bin/sh
set -eu

test "$(uname -p)" = aarch64
test "$(uname -s)" = FreeBSD
export PORTSDIR="$PWD/Tests/Debug/ports"
# Keep the large work tree outside the directory synchronized with the runner.
export WRKDIRPREFIX=/var/tmp/mono-build
archive="$PWD/Tests/Debug/freebsd-arm64-mono.tar"
cd "$PORTSDIR/lang/mono6.8"

# Install build tools from packages. Only the Mono port is present in this tree.
export BATCH=yes NO_DEPENDS=yes
export OPTIONS_UNSET="X11 NLS"
export CFLAGS="-O1 -pipe"
case "$1" in
    configure)
        pkg install -y autoconf2.69 automake libtool gettext-tools p5-XML-Parser \
            bash bison gmake cmake-core python312
        df -h /var/tmp
        make configure
        ;;
    stage)
        # The ARM64 build produces SGen. The package list also expects Boehm,
        # debug symbols and documentation that the port does not generate here.
        make stage
        stage=$(make -V STAGEDIR)
        cd "$stage/usr/local"
        test -s lib/mono/4.5/Facades/netstandard.dll
        test -s lib/mono/4.5/mscorlib.dll
        bin/mono-sgen --version
        tar -cf "$archive" bin/mono bin/mono-sgen etc/mono lib/*.so* lib/mono/4.5 lib/mono/gac
        ;;
    *)
        exit 2
        ;;
esac
