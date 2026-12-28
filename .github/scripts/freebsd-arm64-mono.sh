#!/bin/sh
set -eu

test "$(uname -p)" = aarch64
test "$(uname -s)" = FreeBSD
export PORTSDIR="$PWD/Tests/Debug/ports"
# Keep the large work tree outside the directory synchronized with the runner.
export WRKDIRPREFIX=/var/tmp/mono-build
archive="$PWD/Tests/Debug/freebsd-arm64-mono.tar"
cd "$PORTSDIR/lang/mono6.8"

# Only the native runtime and its helpers need to build under emulation.
export BATCH=yes NO_DEPENDS=yes
export OPTIONS_UNSET="X11 NLS MONOLITE"
export CFLAGS="-O1 -pipe"
native_args="--with-csc=mcs --disable-mcs-build --disable-btls --disable-btls-lib"
case "$1" in
    configure)
        pkg install -y autoconf2.69 automake libtool gettext-tools p5-XML-Parser \
            bash bison gmake python312
        # Fetch the matching FreeBSD package with a separate catalogue. Extract
        # only portable IL from it, never the amd64 binaries or native libraries.
        packages=/var/tmp/mono-assemblies
        mkdir -p "$packages/db"
        pkg -o ABI=FreeBSD:15:amd64 -o PKG_DBDIR="$packages/db" \
            fetch -y -r FreeBSD-ports -o "$packages" mono6.8
        package=$(find "$packages" -type f -name "mono6.8-$(make -V PORTVERSION)_*.pkg")
        test -f "$package"
        tar -xf "$package" -C "$packages" '*/lib/mono/4.5/*.dll' '*/lib/mono/gac/*.dll'
        test -s "$packages/usr/local/lib/mono/4.5/mscorlib.dll"
        test -s "$packages/usr/local/lib/mono/4.5/Facades/netstandard.dll"
        make configure CONFIGURE_ARGS_aarch64="$native_args"
        ;;
    stage)
        # The port's post-install hook makes an MSBuild symlink even when the
        # managed build is disabled. Only the SGen runtime goes in our archive.
        stage=$(make -V '${STAGEDIR}')
        mkdir -p "$stage/usr/local/lib/mono/msbuild/Current"
        make stage CONFIGURE_ARGS_aarch64="$native_args"
        cd "$stage/usr/local"
        bin/mono-sgen --version
        tar -cf "$archive" bin/mono bin/mono-sgen etc/mono lib/*.so* \
            -C /var/tmp/mono-assemblies/usr/local lib/mono/4.5 lib/mono/gac
        ;;
    *)
        exit 2
        ;;
esac
