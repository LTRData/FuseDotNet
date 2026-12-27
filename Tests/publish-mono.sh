#!/bin/sh
set -eu
cd "$(dirname "$0")/.."

rid=${1:?Specify the runtime identifier for the Mono host}
for suite in CallbackTests OpenFlagsTests LiveTests; do
    dotnet publish "Tests/$suite/FuseDotNet.$suite.csproj" -c Debug -f netstandard2.1 \
        -p:TargetFrameworks=netstandard2.1 -r "$rid" --self-contained false \
        -p:UseAppHost=false -o "Tests/Debug/mono/$suite"
done
