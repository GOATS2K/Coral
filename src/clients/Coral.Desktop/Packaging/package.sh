#!/usr/bin/env bash
# Builds one Coral Desktop package: a self-contained publish with the built-in server, Coral's libmpv and the ffmpeg
# programs (src/tools/libmpv-build), and their licenses, made into Velopack packages that update themselves.
#   package.sh <rid> <version> <libmpv folder> <output folder> [<test public key>]
#     rid             win-x64 | linux-x64 | osx-arm64
#     version         2.0.0, or 2.0.0-beta.1 for a pre-release tag
#     libmpv folder   holds <rid>/ (the libmpv-<rid> artifact of libmpv.yml: the library, licenses/, programs/)
#     test public key CI's update test only: a PEM file whose key is built into this package in place of the release
#                     keys (Services/UpdateKey.cs). A release never passes it.
# Writes to the output folder:
#   win-x64    coral-desktop-<version>-windows-x64-setup.exe and -portable.zip
#   linux-x64  coral-desktop-<version>-linux-x64.AppImage
#   osx-arm64  coral-desktop-<version>-macos-arm64.zip (Coral.app, ad hoc signed with no hardened runtime: what a
#              release without keys publishes; sign-macos.sh signs it again for the pull request test and with a
#              Developer ID)
#   and the update feed: CoralDesktop-<version>-desktop-<rid>-full.nupkg and releases.desktop-<rid>.json (signed
#   later, by sign-feed.sh). The macOS app is also left in the output's bundle/ folder for macos-sign.
set -euo pipefail

# The AppImage runtime, pinned and checked like oasdiff in dotnet.yml: the static type 2 runtime (libfuse is linked
# in, so users need no libfuse2).
RUNTIME_URL=https://github.com/AppImage/type2-runtime/releases/download/20251108/runtime-x86_64
RUNTIME_SHA256=2fca8b443c92510f1483a883f60061ad09b46b978b2631c807cd873a47ec260d

# Velopack's vpk, pinned and checked by the SHA-512 of its NuGet package. It makes the update packages, the feed, the
# Windows Setup.exe and the AppImage (with the runtime above, put in place of the one it brings).
VPK_VERSION=1.2.161
VPK_SHA512=359f48f056f0973e1b1cf971bd67862b1dd35c21147f801d3c78541e2769a6033708a56dd5b1801c7add0630a36344b5ba892997ad2f03cf3dc00ccedbf8b19b

here=$(cd "$(dirname "$0")" && pwd)
repo=$(cd "$here/../../../.." && pwd)
rid=${1:?rid}
version=${2:?version}
libmpv=$(cd "${3:?libmpv folder}" && pwd)
out=$(mkdir -p "${4:?output folder}" && cd "$4" && pwd)
test_key=${5:-}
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
# CI's update test: its older package has the test key built in (the PEM's base64 body, Services/UpdateKey.cs).
key=()
if [ -n "$test_key" ]; then
    key=(-p:CoralUpdateKey="$(grep -v -- '-----' "$test_key" | tr -d '\n\r ')")
fi

# vpk from the checked package only (a nuget.config with just that folder), run with .NET 11 (it targets up to 10).
sha512() { if command -v sha512sum >/dev/null; then sha512sum "$1"; else shasum -a 512 "$1"; fi | cut -d' ' -f1; }
mkdir -p "$work/vpk/feed"
curl -fsSL -o "$work/vpk/feed/vpk.$VPK_VERSION.nupkg" "https://api.nuget.org/v3-flatcontainer/vpk/$VPK_VERSION/vpk.$VPK_VERSION.nupkg"
[ "$(sha512 "$work/vpk/feed/vpk.$VPK_VERSION.nupkg")" = "$VPK_SHA512" ] || { echo "vpk $VPK_VERSION does not have the pinned SHA-512." >&2; exit 1; }
cat >"$work/vpk/nuget.config" <<CONFIG
<?xml version="1.0" encoding="utf-8"?>
<configuration><packageSources><clear /><add key="vpk" value="$work/vpk/feed" /></packageSources></configuration>
CONFIG
dotnet tool install vpk --version "$VPK_VERSION" --tool-path "$work/vpk/tool" --configfile "$work/vpk/nuget.config" >/dev/null
vpk() { DOTNET_ROLL_FORWARD=Major "$work/vpk/tool/vpk" "$@" --yes --skip-updates; }
velopack=$work/velopack
channel=desktop-$rid

stage=$work/Coral
# Single-file and trimming stay off: the server loads its plugins, EF Core models and native libraries by reflection.
dotnet publish "$repo/src/clients/Coral.Desktop/Coral.Desktop.csproj" -c Release -r "$rid" --self-contained \
    -o "$stage" -p:Version="$version" -p:CoralLibmpvDir="$libmpv/" ${icon[@]+"${icon[@]}"} ${key[@]+"${key[@]}"} \
    -p:SkipSwaggerGen=true -p:SkipFrontendBuild=true -p:SkipEssentiaBuild=true
for file in "$library" ffmpeg$exe ffprobe$exe licenses/libmpv/BUILDINFO.txt licenses/ffmpeg/BUILDINFO.txt; do
    [ -f "$stage/$file" ] || { echo "The publish has no $file." >&2; exit 1; }
done
chmod +x "$stage/ffmpeg$exe" "$stage/ffprobe$exe"
# Velopack's Update program (Update.exe, UpdateNix, UpdateMac) goes into every package: its license (MIT).
mkdir -p "$stage/licenses/velopack"
cp "$here/velopack/LICENSE" "$stage/licenses/velopack/LICENSE"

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

# The Velopack options every RID uses. No deltas: a package rebuilt from deltas is not hashed again, so every update
# downloads the full package (Services/ReleaseSource.cs keeps full packages only).
pack=(--packId CoralDesktop --packVersion "$version" --packTitle Coral --packAuthors Coral --mainExe "Coral.Desktop$exe"
    --channel "$channel" --delta None --outputDir "$velopack")
case "$rid" in
    win-x64)
        # Velopack's Setup.exe installs for the current user in %LocalAppData%\CoralDesktop, with no administrator
        # rights; its portable zip updates itself in its own folder.
        vpk "[win]" pack --packDir "$stage" -r win-x64 --icon "$work/icons/Coral.ico" --shortcuts StartMenuRoot "${pack[@]}"
        package=$out/coral-desktop-$version-$name-setup.exe
        mv "$velopack/CoralDesktop-$channel-Setup.exe" "$package"
        mv "$velopack/CoralDesktop-$channel-Portable.zip" "$out/coral-desktop-$version-$name-portable.zip"
        ;;
    linux-x64)
        # AppDir: AppRun, the .desktop file and icon at the top, the app in usr/bin (where Velopack puts UpdateNix and
        # looks for the app). vpk keeps an AppDir it is given as it is.
        appdir=$work/Coral.AppDir
        mkdir -p "$appdir/usr" "$appdir/usr/share/applications" "$appdir/usr/share/icons/hicolor/256x256/apps"
        mv "$stage" "$appdir/usr/bin"
        cp -R "$here/linux/appimage-runtime" "$appdir/usr/bin/licenses/appimage-runtime"
        cp "$here/linux/AppRun" "$appdir/AppRun"
        chmod +x "$appdir/AppRun"
        cp "$here/linux/coral.desktop" "$appdir/coral.desktop"
        cp "$here/linux/coral.desktop" "$appdir/usr/share/applications/coral.desktop"
        cp "$repo/src/clients/Coral.Desktop/Assets/logo.png" "$appdir/coral.png"
        cp "$appdir/coral.png" "$appdir/usr/share/icons/hicolor/256x256/apps/coral.png"
        ln -s coral.png "$appdir/.DirIcon"
        # The static type 2 runtime 420 pinned (its licenses are in licenses/appimage-runtime), in place of the build
        # vpk brings. vpk needs mksquashfs (squashfs-tools); it compresses with gzip (it offers gzip or xz).
        download "$RUNTIME_URL" "$RUNTIME_SHA256" "$work/runtime-x86_64"
        vendored=$(find "$work/vpk/tool" -path '*/vendor/appimagekit-runtime-x86_64' | head -1)
        [ -n "$vendored" ] || { echo "vpk has no vendor/appimagekit-runtime-x86_64." >&2; exit 1; }
        cp "$work/runtime-x86_64" "$vendored"
        vpk "[linux]" pack --packDir "$appdir" -r linux-x64 --categories "AudioVideo;Audio;Player" "${pack[@]}"
        package=$out/coral-desktop-$version-$name.AppImage
        mv "$velopack"/*.AppImage "$package"
        chmod +x "$package"
        runtime_size=$(wc -c <"$work/runtime-x86_64")
        [ "$(head -c "$runtime_size" "$package" | sha256sum | cut -d' ' -f1)" = "$RUNTIME_SHA256" ] \
            || { echo "The AppImage doesn't start with the pinned runtime." >&2; exit 1; }
        ;;
    osx-arm64)
        app=$work/app/Coral.app
        mkdir -p "$app/Contents/Resources"
        mv "$stage" "$app/Contents/MacOS"
        cp "$work/icons/Coral.icns" "$app/Contents/Resources/"
        # CFBundleVersion is numbers only: 2.0.0-beta.1 is 2.0.0 there. About shows the full version.
        sed "s/@VERSION@/${version%%-*}/g" "$here/Info.plist" >"$app/Contents/Info.plist"
        # Velopack adds UpdateMac and sq.version (a link in Contents/MacOS), so it packs first and the app is signed
        # after it, every file (sign-macos.sh). macos-sign signs the bundle again with a Developer ID and packs it
        # with vpk again (--signDisableDeep), so its update package has the signed app.
        vpk pack --packDir "$app" --icon "$work/icons/Coral.icns" "${pack[@]}"
        mkdir -p "$work/portable"
        ditto -x -k "$velopack/CoralDesktop-$channel-Portable.zip" "$work/portable"
        app=$work/portable/Coral.app
        "$here/sign-macos.sh" sign "$app" adhoc
        "$here/sign-macos.sh" verify "$app" adhoc
        package=$out/coral-desktop-$version-$name.zip
        rm -f "$package"
        ditto -c -k --keepParent "$app" "$package"
        # The app before vpk, for macos-sign.
        rm -rf "$out/bundle"
        mkdir -p "$out/bundle"
        ditto "$work/app/Coral.app" "$out/bundle/Coral.app"
        ;;
esac
# The update feed: the full package and releases.<channel>.json (sign-feed.sh signs it on a tag).
cp "$velopack/CoralDesktop-$version-$channel-full.nupkg" "$velopack/releases.$channel.json" "$out/"

size() { du -sh "$1" | cut -f1; }
case "$rid" in
    osx-arm64) unpacked=$(size "$work/app") ;;
    linux-x64) unpacked=$(size "$work/Coral.AppDir") ;;
    *) unpacked=$(size "$work/Coral") ;;
esac
echo "$(basename "$package"): $(size "$package"), $unpacked unpacked"
if [ -n "${GITHUB_STEP_SUMMARY:-}" ]; then
    printf '| Package | Download | Unpacked |\n|---|---|---|\n| %s | %s | %s |\n' \
        "$(basename "$package")" "$(size "$package")" "$unpacked" >>"$GITHUB_STEP_SUMMARY"
fi
