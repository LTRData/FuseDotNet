#!/bin/sh
set -eu

case "$(apk --print-arch)" in
    x86) runtime=mono ;;
    armv7) runtime=dotnet10-runtime ;;
    *) echo "Expected Alpine x86 or armv7" >&2; exit 1 ;;
esac
apk add --no-cache gcc musl-dev linux-headers pkgconf fuse3 fuse3-dev "$runtime"
pkg-config --modversion fuse3
cp -R /src/Tests .
for suite in CallbackTests OpenFlagsTests; do
    TEST_PUBLISH_DIR="$PUBLISH_DIR/$suite" sh "Tests/$suite/run.sh"
done

# Stage a private loader and libraries. Only the server uses musl during the live test.
mkdir -p /export/lib
cp -L /lib/lib*.so* /usr/lib/*.so.* /usr/lib/libfuse3.so /export/lib/
if [ "$runtime" = mono ]; then
    mkdir -p /export/lib/mono/4.5/Facades /export/etc/mono /export/bin
    cp -L /lib/ld-musl-i386.so.1 /usr/lib/libmono-native.so /export/lib/
    cp /usr/bin/mono-sgen /export/bin/
    cp -L /usr/lib/mono/4.5/*.dll /export/lib/mono/4.5/
    cp -L /usr/lib/mono/4.5/Facades/netstandard.dll /export/lib/mono/4.5/Facades/
    sed 's|\$mono_libdir/||g' /etc/mono/config > /export/etc/mono/config
else
    mkdir -p /export/lib/icu
    cp /usr/share/icu/*/icudt*.dat /export/lib/icu/
    cp -R /usr/lib/dotnet /export/lib/
    # The .NET host checks its executable name even when run through ld.so.
    mv /export/lib/dotnet/dotnet /export/lib/dotnet/host-arm
    cp /lib/ld-musl-armhf.so.1 /export/lib/dotnet/dotnet
fi
