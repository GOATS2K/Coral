#!/usr/bin/env bash
# macos-sign's packing (tags, the release environment): signs the app package.sh laid out (only Mach-O files and
# links in Contents/MacOS) with the Developer ID (sign-macos.sh), then has vpk add UpdateMac, sign it and the bundle
# (--signDisableDeep), notarise and staple, and make the update package and feed from the signed app.
#   pack-macos.sh <unsigned-Coral.app.zip> <version> <output folder>
# Needs CORAL_SIGNING_IDENTITY and the keychain (sign-macos.sh keychain), and the notary secrets.
# Writes coral-desktop-<version>-macos-arm64.zip (vpk's portable zip: Coral.app, signed, notarised and stapled),
# CoralDesktop-<version>-desktop-osx-arm64-full.nupkg and releases.desktop-osx-arm64.json.
set -euo pipefail

here=$(cd "$(dirname "$0")" && pwd)
unsigned=${1:?unsigned-Coral.app.zip}
version=${2:?version}
out=$(mkdir -p "${3:?output folder}" && cd "$3" && pwd)
identity=${CORAL_SIGNING_IDENTITY:?CORAL_SIGNING_IDENTITY (sign-macos.sh keychain)}
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
channel=desktop-osx-arm64

# shellcheck source=vpk.sh
. "$here/vpk.sh"
install_vpk "$work/vpk"

ditto -x -k "$unsigned" "$work/app"
app=$work/app/Coral.app
"$here/sign-macos.sh" sign "$app" "$identity"
profile=$("$here/sign-macos.sh" profile)
vpk pack --packDir "$app" --packId CoralDesktop --packVersion "$version" --packTitle Coral --packAuthors Coral \
    --mainExe Coral.Desktop --channel "$channel" --delta None --outputDir "$work/velopack" \
    --icon "$app/Contents/Resources/Coral.icns" --signAppIdentity "$identity" --signEntitlements "$here/Coral.entitlements" \
    --signDisableDeep --keychain "$("$here/sign-macos.sh" keychain-path)" --notaryProfile "$profile"

# What a download gets: the signed, notarised and stapled app, checked as 420 checks it.
mkdir -p "$work/check"
ditto -x -k "$work/velopack/CoralDesktop-$channel-Portable.zip" "$work/check"
"$here/sign-macos.sh" verify "$work/check/Coral.app" "$identity"
mv "$work/velopack/CoralDesktop-$channel-Portable.zip" "$out/coral-desktop-$version-macos-arm64.zip"
cp "$work/velopack/CoralDesktop-$version-$channel-full.nupkg" "$work/velopack/releases.$channel.json" "$out/"
echo "Signed, notarised and packed Coral $version for macOS"
