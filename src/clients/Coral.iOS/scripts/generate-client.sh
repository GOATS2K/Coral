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

# SwiftPM's build folder and git clones live outside the repo, one per checkout. Sandboxes (kiruna's, an agent's)
# block writes to .git folders inside a repo. OPENAPI_BUILD overrides the folder.
key=$(pwd | shasum | cut -c1-12)
build=${OPENAPI_BUILD:-${TMPDIR:-/tmp}/coral-openapi-$key}
mkdir -p "$build"

cp "$spec" "$tmp/openapi.json"

# Fields the spec marks required that older servers don't send (the folder scan states of PR #340, a folder's
# albumsWithoutName of #489, an album's genres of #510, a stream's start of #460, an album's track and disc count).
# The generated decoder fails on a missing required field, so here they are optional: the app still reads an older
# server's answer, and the albums it saved on the phone before the field came. Schema.field, one per line.
optional='
AlbumDto.trackCount
AlbumDto.discCount
SimpleAlbumDto.trackCount
SimpleAlbumDto.discCount
MusicFolderDto.albumsWithoutName
MusicFolderDto.removing
MusicFolderDto.scanHeld
PlaylistDto.gone
ScanJobProgress.filesFound
ScanJobProgress.phase
ScanJobProgress.trigger
SimpleAlbumDto.genres
StreamDto.start
'
python3 -I - "$tmp/openapi.json" "$optional" <<'EOF'
import json, sys
path, names = sys.argv[1], sys.argv[2].split()
spec = json.load(open(path))
schemas = spec["components"]["schemas"]
for name in names:
    schema, field = name.split(".")
    required = schemas[schema].get("required", [])
    if field not in required:
        sys.exit(f"{name} is not required in the spec. Remove it from generate-client.sh.")
    required.remove(field)
json.dump(spec, open(path, "w"), indent=2)
EOF

swift run --package-path openapi --scratch-path "$build" \
    swift-openapi-generator generate "$tmp/openapi.json" \
    --config openapi/openapi-generator-config.yaml --output-directory "$tmp/out"

# Replace the old files only when the generator succeeded.
rm -rf "$out"
mkdir -p "$(dirname "$out")"
mv "$tmp/out" "$out"
