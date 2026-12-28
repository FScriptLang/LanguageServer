#!/usr/bin/env bash
# Exercise the public package boundary without changing the release pins.
set -euo pipefail
cd "$(dirname "$0")/.."
engine=${FSCRIPT_SOURCE:-../FScript}
output="$PWD/.out/local-engine"
version="0.0.0-local.$(date -u +%Y%m%d%H%M%S).$$"
mkdir -p "$output/feed"
for project in Language Runtime; do
    dotnet pack "$engine/src/FScript.$project" -c Release --artifacts-path "$output/build" \
        -p:PackageVersion="$version" -o "$output/feed"
done
options=(-c Release --artifacts-path "$output/server-build" -p:FScriptVersion="$version" -p:RestoreAdditionalProjectSources="$output/feed")
dotnet publish src/FScript.LanguageServer "${options[@]}" --self-contained false -p:UseAppHost=false -o "$output/server"
FSCRIPT_RELEASE_SERVER_DIR="$output/server" FSCRIPT_RELEASE_VERSION=0.0.0 \
    dotnet test LanguageServer.sln "${options[@]}"
