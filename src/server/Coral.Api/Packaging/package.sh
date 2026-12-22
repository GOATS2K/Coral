#!/usr/bin/env bash
# Builds one standalone server zip: a self-contained, single-file Coral.Api with the web app, Coral's own ffmpeg and
# ffprobe (src/tools/libmpv-build) next to it, and their licenses.
#   package.sh <rid> <version> <libmpv folder> <output folder>
#     rid             win-x64 | linux-x64 | linux-arm64 | osx-x64 | osx-arm64
#     version         2.0.0, or 2.0.0-beta.1 for a pre-release tag
#     libmpv folder   holds <rid>/programs/ (the libmpv-<rid> artifact of libmpv.yml)
# Writes coral-v<version>-<name>.zip (one folder of the same name inside) to the output folder. Run it on Linux or
# macOS: zip keeps the executable bits there. It needs .NET, bun (the web app) and zip.
set -euo pipefail

here=$(cd "$(dirname "$0")" && pwd)
repo=$(cd "$here/../../../.." && pwd)
rid=${1:?rid}
version=${2:?version}
libmpv=$(cd "${3:?libmpv folder}" && pwd)
out=$(mkdir -p "${4:?output folder}" && cd "$4" && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

case "$rid" in
    win-x64) name=windows-x64 exe=.exe ;;
    linux-x64) name=linux-amd64 exe="" ;;
    linux-arm64) name=linux-arm64 exe="" ;;
    osx-x64) name=macos-x64 exe="" ;;
    osx-arm64) name=macos-arm64 exe="" ;;
    *) echo "Unsupported RID '$rid': win-x64, linux-x64, linux-arm64, osx-x64 or osx-arm64." >&2; exit 1 ;;
esac
for file in programs/ffmpeg$exe programs/ffprobe$exe programs/licenses/BUILDINFO.txt; do
    [ -f "$libmpv/$rid/$file" ] || { echo "$libmpv/$rid/$file is missing: a server zip needs libmpv-build's programs." >&2; exit 1; }
done

folder=coral-v$version-$name
stage=$work/$folder
# CoralBundlePrograms: Coral.Api imports src/tools/libmpv-build/Programs.targets, which copies ffmpeg, ffprobe and
# licenses/ffmpeg next to it. The publish also builds the web app (bun install, bun run build).
dotnet publish "$repo/src/server/Coral.Api/Coral.Api.csproj" -c Release -r "$rid" --self-contained -o "$stage" \
    -p:Version="$version" -p:EnableCompressionInSingleFile=true -p:CoralBundlePrograms=true \
    -p:CoralLibmpvDir="$libmpv/" -p:SkipSwaggerGen=true -p:SkipEssentiaBuild=true
for file in Coral.Api$exe ffmpeg$exe ffprobe$exe licenses/ffmpeg/BUILDINFO.txt wwwroot/index.html; do
    [ -f "$stage/$file" ] || { echo "The publish has no $file." >&2; exit 1; }
done
# An artifact download loses the executable bits; zip keeps the ones set here.
chmod +x "$stage/Coral.Api$exe" "$stage/ffmpeg$exe" "$stage/ffprobe$exe"

# Where the LGPL programs' sources and build scripts are. CI passes the commit it built; the programs come from that
# commit's src/tools/libmpv-build (CI's cache key is a hash of that folder).
# shellcheck source=../../../tools/libmpv-build/sources.sh
. "$repo/src/tools/libmpv-build/sources.sh"
{
    sources_header "Sources of the LGPL parts of the Coral server $version ($rid)" \
        "${CORAL_SOURCE_REPO:-GOATS2K/Coral}" "${CORAL_SOURCE_COMMIT:-$(git -C "$repo" rev-parse HEAD)}" \
        "src/server/Coral.Api/Packaging: package.sh"
    echo
    sources_ffmpeg "$stage/licenses"
} >"$stage/licenses/SOURCES.txt"

package=$out/$folder.zip
rm -f "$package"
(cd "$work" && zip -qr9 "$package" "$folder")

size() { du -sh "$1" | cut -f1; }
echo "$(basename "$package"): $(size "$package"), $(size "$stage") unpacked"
if [ -n "${GITHUB_STEP_SUMMARY:-}" ]; then
    printf '| Server zip | Download | Unpacked |\n|---|---|---|\n| %s | %s | %s |\n' \
        "$(basename "$package")" "$(size "$package")" "$(size "$stage")" >>"$GITHUB_STEP_SUMMARY"
fi
