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
#   osx-arm64  coral-desktop-<version>-macos-arm64.zip (Coral.app, ad hoc signed with the hardened runtime: what a
#              release without keys publishes; macos-sign signs it with a Developer ID)
#   and the update feed: CoralDesktop-<version>-desktop-<rid>-full.nupkg and releases.desktop-<rid>.json (signed
#   later, by sign-feed.sh). macOS also writes unsigned-Coral.app.zip, the laid out app before signing and vpk,
#   for macos-sign.
set -euo pipefail

# The AppImage runtime, pinned and checked like oasdiff in dotnet.yml: the static type 2 runtime (libfuse is linked
# in, so users need no libfuse2).
RUNTIME_URL=https://github.com/AppImage/type2-runtime/releases/download/20251108/runtime-x86_64
RUNTIME_SHA256=2fca8b443c92510f1483a883f60061ad09b46b978b2631c807cd873a47ec260d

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

# Velopack's vpk (vpk.sh: pinned and checked). It makes the update packages, the feed, the Windows Setup.exe and the
# AppImage (with the runtime above, put in place of the one it brings).
# shellcheck source=vpk.sh
. "$here/vpk.sh"
install_vpk "$work/vpk"
velopack=$work/velopack
channel=desktop-$rid

stage=$work/Coral
# No trimming: the server loads its plugins and EF Core models by reflection. macOS is one file (the managed code
# inside the signed executable, native libraries loose): codesign keeps the signatures of files that aren't Mach-O in
# extended attributes, and Velopack's update package drops those (task 438). The standalone server is published as
# a single file too, with the same plugins, EF Core and native libraries. Windows and Linux stay as they are.
single=()
[ "$rid" = osx-arm64 ] && single=(-p:PublishSingleFile=true -p:DebugType=none)
dotnet publish "$repo/src/clients/Coral.Desktop/Coral.Desktop.csproj" -c Release -r "$rid" --self-contained \
    -o "$stage" -p:Version="$version" -p:CoralLibmpvDir="$libmpv/" ${icon[@]+"${icon[@]}"} ${key[@]+"${key[@]}"} \
    ${single[@]+"${single[@]}"} -p:SkipSwaggerGen=true -p:SkipFrontendBuild=true -p:SkipEssentiaBuild=true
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
# shellcheck source=../../../tools/libmpv-build/sources.sh
. "$repo/src/tools/libmpv-build/sources.sh"
{
    sources_header "Sources of the LGPL parts of Coral Desktop $version ($rid)" "$source_repo" "$source_commit" \
        "src/clients/Coral.Desktop/Packaging: package.sh"
    echo
    echo "libmpv ($library, LGPL; licenses/libmpv): mpv and the libraries linked into it, from these sources."
    echo "The exact options are in licenses/libmpv/BUILDINFO.txt."
    sources_of "$stage/licenses/libmpv/BUILDINFO.txt"
    echo
    sources_ffmpeg "$stage/licenses"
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
        vendored=$(find "$vpk_dir/tool" -path '*/vendor/appimagekit-runtime-x86_64' | head -1)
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
        # Only Mach-O files in Contents/MacOS: the rest (appsettings, licenses) goes to Contents/Resources/app with a
        # link in its place. Then every Mach-O file is signed ad hoc with the hardened runtime, and vpk adds UpdateMac
        # and sq.version (a link), signs them and the bundle (--signDisableDeep) and makes the update package from the
        # signed app, so an updated app keeps a valid signature. macos-sign does the same with the Developer ID.
        "$here/sign-macos.sh" layout "$app"
        ditto -c -k --keepParent "$app" "$out/unsigned-Coral.app.zip"
        "$here/sign-macos.sh" sign "$app" adhoc-hardened
        vpk pack --packDir "$app" --icon "$work/icons/Coral.icns" --signAppIdentity - \
            --signEntitlements "$here/Coral.adhoc.entitlements" --signDisableDeep "${pack[@]}"
        mkdir -p "$work/portable"
        ditto -x -k "$velopack/CoralDesktop-$channel-Portable.zip" "$work/portable"
        "$here/sign-macos.sh" verify "$work/portable/Coral.app" adhoc-hardened
        package=$out/coral-desktop-$version-$name.zip
        mv "$velopack/CoralDesktop-$channel-Portable.zip" "$package"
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
