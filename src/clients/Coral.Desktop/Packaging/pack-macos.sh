#!/usr/bin/env bash
# macos-sign's packing (tags, the release environment), in two steps so that every notarisation of the release is
# submitted before the first wait:
#   pack-macos.sh submit <unsigned-Coral.app.zip> <version> <work folder>
#     signs the app package.sh laid out (only Mach-O files and links in Contents/MacOS) with the Developer ID
#     (sign-macos.sh), has vpk add UpdateMac, sign it and the bundle (--signDisableDeep) and make the update package
#     and feed, then uploads vpk's Coral.app to the notary service. The submission id is in the log and the work folder.
#   pack-macos.sh finish <work folder> <output folder>
#     waits for that submission, staples the ticket, zips the app again as vpk does, and checks it.
# Needs CORAL_SIGNING_IDENTITY and the keychain (sign-macos.sh keychain), and the notary secrets.
# vpk doesn't notarise: it waits with no time limit and prints the submission id only at the end (Velopack 1.2.161).
# The full package keeps vpk's app, which the same ticket covers online. Updates carry no quarantine flag, so
# Gatekeeper doesn't check them, and they need no stapled ticket.
# finish writes coral-desktop-<version>-macos-arm64.zip (Coral.app, signed, notarised and stapled),
# CoralDesktop-<version>-desktop-osx-arm64-full.nupkg and releases.desktop-osx-arm64.json.
set -euo pipefail

here=$(cd "$(dirname "$0")" && pwd)
identity=${CORAL_SIGNING_IDENTITY:?CORAL_SIGNING_IDENTITY (sign-macos.sh keychain)}
channel=desktop-osx-arm64

submit() {
    local unsigned=${1:?unsigned-Coral.app.zip} version=${2:?version} work=${3:?work folder}
    mkdir -p "$work"
    work=$(cd "$work" && pwd)
    printf '%s\n' "$version" >"$work/version"

    # shellcheck source=vpk.sh
    . "$here/vpk.sh"
    install_vpk "$work/vpk"

    ditto -x -k "$unsigned" "$work/app"
    local app=$work/app/Coral.app
    "$here/sign-macos.sh" sign "$app" "$identity"
    vpk pack --packDir "$app" --packId CoralDesktop --packVersion "$version" --packTitle Coral --packAuthors Coral \
        --mainExe Coral.Desktop --channel "$channel" --delta None --outputDir "$work/velopack" \
        --icon "$app/Contents/Resources/Coral.icns" --signAppIdentity "$identity" --signEntitlements "$here/Coral.entitlements" \
        --signDisableDeep --keychain "$("$here/sign-macos.sh" keychain-path)"

    # vpk's portable zip is its signed app: that app is notarised.
    mkdir -p "$work/notarise"
    ditto -x -k "$work/velopack/CoralDesktop-$channel-Portable.zip" "$work/notarise"
    "$here/sign-macos.sh" verify "$work/notarise/Coral.app" "$identity"
    "$here/sign-macos.sh" notarise-submit "$work/notarise/Coral.app" "$work/submission"
}

finish() {
    local work=${1:?work folder} out=${2:?output folder}
    work=$(cd "$work" && pwd)
    out=$(mkdir -p "$out" && cd "$out" && pwd)
    local version app=$work/notarise/Coral.app
    version=$(tr -d '[:space:]' <"$work/version")
    "$here/sign-macos.sh" notarise-wait "$work/submission"
    xcrun stapler staple "$app"
    # vpk's own ditto options (OsxBuildTools.CreateDittoZip).
    local zip=$out/coral-desktop-$version-macos-arm64.zip
    rm -f "$zip"
    ditto -c -k --rsrc --keepParent --sequesterRsrc "$app" "$zip"

    # What a download gets, checked as 420 checks it.
    rm -rf "$work/check"
    mkdir -p "$work/check"
    ditto -x -k "$zip" "$work/check"
    "$here/sign-macos.sh" verify "$work/check/Coral.app" "$identity"
    "$here/sign-macos.sh" check-notarised "$work/check/Coral.app"
    cp "$work/velopack/CoralDesktop-$version-$channel-full.nupkg" "$work/velopack/releases.$channel.json" "$out/"
    echo "Signed, notarised and packed Coral $version for macOS"
}

command=${1:?Usage: pack-macos.sh submit <unsigned-Coral.app.zip> <version> <work folder> | finish <work folder> <output folder>}
shift
case "$command" in
    submit | finish) "$command" "$@" ;;
    *) echo "Unknown command $command" >&2; exit 1 ;;
esac
