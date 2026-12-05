#!/bin/sh
# Regenerates Coral/API/Generated from the backend's OpenAPI spec. Run after API changes, like coral-app's
# `bun generate-client`. The generator version is pinned in openapi/Package.swift.
set -eu
cd "$(dirname "$0")/.."

# SPEC overrides the spec, e.g. to build against a backend branch before it's merged.
spec=${SPEC:-../../server/Coral.Api/openapi.json}
out=Coral/API/Generated
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT

cp "$spec" "$tmp/openapi.json"

rm -rf "$out"
mkdir -p "$out"
swift run --package-path openapi swift-openapi-generator generate "$tmp/openapi.json" \
    --config openapi/openapi-generator-config.yaml --output-directory "$out"
