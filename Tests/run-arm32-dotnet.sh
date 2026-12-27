#!/bin/sh
set -eu
cd "$(dirname "$0")/.."

# The private libfuse jobs also run Mono with TEST_TARGET_FRAMEWORK=netstandard2.1.
for framework in net10.0 net11.0; do
    for suite in "$@"; do
        echo "Running $suite on $framework"
        TEST_TARGET_FRAMEWORK="$framework" TEST_PUBLISH_DIR="Tests/Debug/arm/$framework/$suite" \
            sh "Tests/$suite/run.sh"
    done
done
