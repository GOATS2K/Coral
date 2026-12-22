#!/usr/bin/env bash
# Builds one Coral Desktop package: a self-contained publish with the built-in server, Coral's libmpv and the ffmpeg
# programs (src/tools/libmpv-build), and their licenses.
#   package.sh <rid> <version> <libmpv folder> <output folder>
#     rid             win-x64 | linux-x64 | osx-arm64
#     version         2.0.0, or 2.0.0-beta.1 for a pre-release tag
#     libmpv folder   holds <rid>/ (the libmpv-<rid> artifact of libmpv.yml: the library, licenses/, programs/)
# Writes coral-desktop-<version>-windows-x64.zip | -linux-x64.AppImage | -macos-arm64.zip (Coral.app) to the output
# folder. The macOS app is ad hoc signed with no hardened runtime (what a release without keys publishes);
# sign-macos.sh signs it again for the pull request test and with a Developer ID.
set -euo pipefail

# The AppImage tools, pinned and checked like oasdiff in dotnet.yml: appimagetool, and the static type 2 runtime
# (libfuse is linked in, so users need no libfuse2). appimagetool gets the runtime file and never downloads one.
APPIMAGETOOL_URL=https://github.com/AppImage/appimagetool/releases/download/1.9.1/appimagetool-x86_64.AppImage
APPIMAGETOOL_SHA256=ed4ce84f0d9caff66f50bcca6ff6f35aae54ce8135408b3fa33abfc3cb384eb0
RUNTIME_URL=https://github.com/AppImage/type2-runtime/releases/download/20251108/runtime-x86_64
RUNTIME_SHA256=2fca8b443c92510f1483a883f60061ad09b46b978b2631c807cd873a47ec260d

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

# A pinned download, checked by its SHA-256, made executable.
download() {
    curl -fsSL -o "$3" "$1"
    echo "$2  $3" | sha256sum -c - >/dev/null || { echo "$1 does not have the pinned SHA-256." >&2; exit 1; }
    chmod +x "$3"
}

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

# Where the LGPL parts' sources and build scripts are (licenses/SOURCES.txt). CI passes the commit it built; the
# libraries come from that commit's src/tools/libmpv-build (CI's cache key is a hash of that folder).
source_repo=${CORAL_SOURCE_REPO:-GOATS2K/Coral}
source_commit=${CORAL_SOURCE_COMMIT:-$(git -C "$repo" rev-parse HEAD)}
sources_of() { grep -E '^[a-z0-9]+ +[^ ]+ +[0-9a-f]{40} ' "$1" | awk '{ printf "  %-11s %s, commit %s\n  %11s %s\n", $1, $2, $3, "", $4 }'; }
{
    echo "Sources of the LGPL parts of Coral Desktop $version ($rid)"
    echo
    echo "Built from https://github.com/$source_repo/tree/$source_commit"
    echo "The build scripts and their options are in that commit:"
    echo "  src/tools/libmpv-build: build.sh (the configure and meson options), versions.sh (the pinned sources),"
    echo "    audio-decoders.txt, and Dockerfile.windows and Dockerfile.linux (the toolchains)"
    echo "  src/clients/Coral.Desktop/Packaging: package.sh (this package)"
    echo
    echo "libmpv ($library, LGPL; licenses/libmpv): mpv and the libraries linked into it, from these sources."
    echo "The exact options are in licenses/libmpv/BUILDINFO.txt."
    sources_of "$stage/licenses/libmpv/BUILDINFO.txt"
    echo
    echo "ffmpeg and ffprobe (LGPL 2.1 or later; licenses/ffmpeg), from this source."
    echo "The exact configure options are in licenses/ffmpeg/BUILDINFO.txt."
    sources_of "$stage/licenses/ffmpeg/BUILDINFO.txt"
    if [ "$rid" = linux-x64 ]; then
        echo
        echo "libfuse (LGPL 2.1), linked statically into the AppImage runtime (licenses/appimage-runtime):"
        echo "  libfuse     3.15.0"
        echo "              https://github.com/libfuse/libfuse/releases/download/fuse-3.15.0/fuse-3.15.0.tar.xz"
        echo "              SHA-256 70589cfd5e1cff7ccd6ac91c86c01be340b227285c5e200baa284e401eea2ca0"
        echo "  The runtime and how it is built (with patches/libfuse/mount.c.diff), so it can be linked again with a"
        echo "  changed libfuse:"
        echo "  type2-runtime 20251108"
        echo "              https://github.com/AppImage/type2-runtime/tree/20251108"
        echo "              scripts/common/install-dependencies.sh, scripts/chroot/build.sh, src/runtime/Makefile"
        echo "  The runtime file itself: $RUNTIME_URL"
        echo "              SHA-256 $RUNTIME_SHA256"
    fi
} >"$stage/licenses/SOURCES.txt"
# The Windows build is made on Linux: check its icon and version resource.
if [ "$rid" = win-x64 ]; then python3 -I "$here/check-exe.py" "$stage/Coral.Desktop.exe" "$version"; fi

case "$rid" in
    win-x64)
        package=$out/coral-desktop-$version-$name.zip
        rm -f "$package"
        (cd "$work" && zip -qr9 "$package" Coral)
        ;;
    linux-x64)
        # AppDir: AppRun, the .desktop file and icon at the top, the app in usr/lib/coral.
        appdir=$work/AppDir
        mkdir -p "$appdir/usr/lib" "$appdir/usr/share/applications" "$appdir/usr/share/icons/hicolor/256x256/apps"
        mv "$stage" "$appdir/usr/lib/coral"
        cp -R "$here/linux/appimage-runtime" "$appdir/usr/lib/coral/licenses/appimage-runtime"
        cp "$here/linux/AppRun" "$appdir/AppRun"
        chmod +x "$appdir/AppRun"
        cp "$here/linux/coral.desktop" "$appdir/coral.desktop"
        cp "$here/linux/coral.desktop" "$appdir/usr/share/applications/coral.desktop"
        cp "$repo/src/clients/Coral.Desktop/Assets/logo.png" "$appdir/coral.png"
        cp "$appdir/coral.png" "$appdir/usr/share/icons/hicolor/256x256/apps/coral.png"
        ln -s coral.png "$appdir/.DirIcon"
        download "$APPIMAGETOOL_URL" "$APPIMAGETOOL_SHA256" "$work/appimagetool"
        download "$RUNTIME_URL" "$RUNTIME_SHA256" "$work/runtime-x86_64"
        package=$out/coral-desktop-$version-$name.AppImage
        rm -f "$package"
        # appimagetool is an AppImage too: extract-and-run, so the build needs no FUSE.
        APPIMAGE_EXTRACT_AND_RUN=1 ARCH=x86_64 "$work/appimagetool" --no-appstream \
            --runtime-file "$work/runtime-x86_64" "$appdir" "$package"
        chmod +x "$package"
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
case "$rid" in
    osx-arm64) unpacked=$(size "$work/app") ;;
    linux-x64) unpacked=$(size "$work/AppDir") ;;
    *) unpacked=$(size "$work/Coral") ;;
esac
echo "$(basename "$package"): $(size "$package"), $unpacked unpacked"
if [ -n "${GITHUB_STEP_SUMMARY:-}" ]; then
    printf '| Package | Download | Unpacked |\n|---|---|---|\n| %s | %s | %s |\n' \
        "$(basename "$package")" "$(size "$package")" "$unpacked" >>"$GITHUB_STEP_SUMMARY"
fi
