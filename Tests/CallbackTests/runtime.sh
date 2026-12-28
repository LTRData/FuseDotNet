#!/bin/sh
# Exercise the published programs without an SDK, compiler or libfuse development files.
set -eu
cd "$(dirname "$0")/../.."
work=$(mktemp -d "${TMPDIR:-/tmp}/fuse-runtime.XXXXXXXX")
trap 'rm -rf "$work"' EXIT
project=Tests/CallbackTests/FuseDotNet.CallbackTests.csproj
dotnet publish "$project" -c Debug -f net11.0 -p:TargetFrameworks=net11.0 \
    -r linux-x64 --self-contained -o "$work/dotnet"
dotnet publish "$project" -c Debug -f netstandard2.1 -p:TargetFrameworks=netstandard2.1 \
    -r linux-x64 --self-contained false -p:UseAppHost=false -o "$work/mono"

mkdir "$work/extra"
for release in bookworm trixie; do
    docker run --rm -i -v "$work/dotnet:/dotnet:ro" -v "$work/mono:/mono:ro" \
        -v "$work/extra:/extra" "debian:$release-slim" sh -es "$release" <<'CONTAINER'
export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 DEBIAN_FRONTEND=noninteractive
app=FuseDotNet.CallbackTests
/dotnet/$app --binding missing -
apt-get update -qq
apt-get install -y --no-install-recommends fuse3 mono-devel > /tmp/install.log
lib=/usr/lib/x86_64-linux-gnu/libfuse3.so
test ! -e "$lib"
test ! -d /usr/include/fuse3
version=$(dpkg-query -W -f='${Version}' fuse3 | cut -d- -f1)
ls -l "$lib".*
check_both() {
    /dotnet/$app --binding "$1" "$2"
    mono /mono/$app.dll --binding "$1" "$2"
}
for mode in main options entry parallel; do
    check_both "$mode" "$version"
done
check_both strict -
/dotnet/$app --binding resolver-fallback "$version"
/dotnet/$app --binding resolver-all -
if [ "$1" = bookworm ]; then
    cp "$lib.3" /extra/
    echo "$version" > /extra/version
else
    test -e "$lib.4"
    old=$(cat /extra/version)
    # A second SONAME is installed. The .4 candidate must win over .3.
    export LD_LIBRARY_PATH=/extra
    check_both main "$version"
    /dotnet/$app --binding resolver "$old"
    cp -r /mono /tmp/mapped
    echo '<configuration><dllmap dll="fuse3" target="/extra/libfuse3.so.3"/></configuration>' > /tmp/mapped/FuseDotNet.dll.config
    mono /tmp/mapped/$app.dll --binding main "$old"
    ln -s /extra/libfuse3.so.3 /tmp/libfuse3.so
    export LD_LIBRARY_PATH=/tmp:/extra
    check_both main "$old"
fi
CONTAINER
done
