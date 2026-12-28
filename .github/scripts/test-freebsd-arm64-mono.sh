#!/bin/sh
set -eu

test "$(uname -s)" = FreeBSD
test "$(uname -p)" = aarch64
tar -xf Tests/Debug/freebsd-arm64-mono.tar -C /usr/local
test -s /usr/local/lib/mono/4.5/Facades/netstandard.dll
mono --version
export TEST_TARGET_FRAMEWORK=netstandard2.1
for suite in CallbackTests OpenFlagsTests LiveTests; do
    echo "Running $suite on FreeBSD aarch64 with Mono"
    TEST_PUBLISH_DIR="Tests/Debug/mono/$suite" sh "Tests/$suite/run.sh"
done
