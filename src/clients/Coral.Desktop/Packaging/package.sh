#!/usr/bin/env bash
# Builds one Coral Desktop package: a self-contained publish with the built-in server, Coral's libmpv and the ffmpeg
# programs (src/tools/libmpv-build), and their licenses.
#   package.sh <rid> <version> <libmpv folder> <output folder>
#     rid             win-x64 | linux-x64 | osx-arm64
#     version         2.0.0, or 2.0.0-beta.1 for a pre-release tag
#     libmpv folder   holds <rid>/ (the libmpv-<rid> artifact of libmpv.yml: the library, licenses/, programs/)
# Writes coral-desktop-<version>-windows-x64.zip | -linux-x64.tar.gz | -macos-arm64.zip (Coral.app) to the output
# folder. The macOS app is ad hoc signed with no hardened runtime (what a release without keys publishes);
# sign-macos.sh signs it again for the pull request test and with a Developer ID.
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
    win-x64) name=windows-x64 library=libmpv-2.dll exe=.exe ;;
    linux-x64) name=linux-x64 library=libmpv.so.2 exe="" ;;
    osx-arm64) name=macos-arm64 library=libmpv.2.dylib exe="" ;;
    *) echo "Unsupported RID '$rid': win-x64, linux-x64 or osx-arm64." >&2; exit 1 ;;
esac
for file in "$library" programs/ffmpeg$exe programs/ffprobe$exe; do
    [ -f "$libmpv/$rid/$file" ] || { echo "$libmpv/$rid/$file is missing: a package needs libmpv-build's output." >&2; exit 1; }
done

python3 -I "$here/icons.py" "$work/icons"
icon=()
[ "$rid" = win-x64 ] && icon=(-p:CoralAppIcon="$work/icons/Coral.ico")

stage=$work/Coral
# Single-file and trimming stay off: the server loads its plugins, EF Core models and native libraries by reflection.
dotnet publish "$repo/src/clients/Coral.Desktop/Coral.Desktop.csproj" -c Release -r "$rid" --self-contained \
    -o "$stage" -p:Version="$version" -p:CoralLibmpvDir="$libmpv/" ${icon[@]+"${icon[@]}"} \
    -p:SkipSwaggerGen=true -p:SkipFrontendBuild=true -p:SkipEssentiaBuild=true
for file in "$library" ffmpeg$exe ffprobe$exe licenses/libmpv/BUILDINFO.txt licenses/ffmpeg/BUILDINFO.txt; do
    [ -f "$stage/$file" ] || { echo "The publish has no $file." >&2; exit 1; }
done
chmod +x "$stage/ffmpeg$exe" "$stage/ffprobe$exe"
# The Windows build is made on Linux: check its icon and version resource.
if [ "$rid" = win-x64 ]; then python3 -I "$here/check-exe.py" "$stage/Coral.Desktop.exe" "$version"; fi

case "$rid" in
    win-x64)
        package=$out/coral-desktop-$version-$name.zip
        rm -f "$package"
        (cd "$work" && zip -qr9 "$package" Coral)
        ;;
    linux-x64)
        package=$out/coral-desktop-$version-$name.tar.gz
        tar -C "$work" -czf "$package" Coral
        ;;
    osx-arm64)
        app=$work/app/Coral.app
        mkdir -p "$app/Contents/Resources"
        mv "$stage" "$app/Contents/MacOS"
        cp "$work/icons/Coral.icns" "$app/Contents/Resources/"
        # CFBundleVersion is numbers only: 2.0.0-beta.1 is 2.0.0 there. About shows the full version.
        sed "s/@VERSION@/${version%%-*}/g" "$here/Info.plist" >"$app/Contents/Info.plist"
        "$here/sign-macos.sh" sign "$app" adhoc
        "$here/sign-macos.sh" verify "$app" adhoc
        package=$out/coral-desktop-$version-$name.zip
        rm -f "$package"
        ditto -c -k --keepParent "$app" "$package"
        ;;
esac

size() { du -sh "$1" | cut -f1; }
unpacked=$([ "$rid" = osx-arm64 ] && size "$work/app" || size "$work/Coral")
echo "$(basename "$package"): $(size "$package"), $unpacked unpacked"
if [ -n "${GITHUB_STEP_SUMMARY:-}" ]; then
    printf '| Package | Download | Unpacked |\n|---|---|---|\n| %s | %s | %s |\n' \
        "$(basename "$package")" "$(size "$package")" "$unpacked" >>"$GITHUB_STEP_SUMMARY"
fi
