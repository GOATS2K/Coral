#!/usr/bin/env bash
# Signs and notarises Coral.app with Apple's own tools (security, codesign, notarytool, stapler, spctl).
#   sign-macos.sh keys                 which of the five release secrets are set: "none" or "all"; fails on some
#   sign-macos.sh keychain             a temporary keychain with the Developer ID certificate; writes its identity
#   sign-macos.sh layout <app>         moves every file in Contents/MacOS that isn't Mach-O (and every folder) to
#                                      Contents/Resources/app, with a link in its place
#   sign-macos.sh check-layout <app>   fails when Contents/MacOS holds a file that is neither Mach-O nor a link
#   sign-macos.sh sign <app> <mode>    the Mach-O files in Contents/MacOS, then the app. mode: adhoc, adhoc-hardened, or
#                                      a Developer ID identity (hardened runtime, secure timestamp). See options_for.
#   sign-macos.sh notarise <app>       submits the app, waits, staples the ticket
#   sign-macos.sh verify <app> <mode>  codesign --verify --strict and the hardened runtime; spctl and stapler for a
#                                      Developer ID
#   sign-macos.sh profile              stores the notary key in the keychain as the profile "coral-notary" (for vpk)
#   sign-macos.sh keychain-path        the temporary keychain's path (for vpk)
#   sign-macos.sh cleanup              deletes the keychain and the decoded key files (run it after a failure too)
# The secrets come from the environment and never go to the log. No set -x here.
set -euo pipefail

here=$(cd "$(dirname "$0")" && pwd)
temp=${RUNNER_TEMP:-${TMPDIR:-/tmp}}
keychain=$temp/coral-signing.keychain-db
secrets_dir=$temp/coral-signing
keys=(MACOS_CERTIFICATE_P12 MACOS_CERTIFICATE_PASSWORD NOTARY_KEY_P8 NOTARY_KEY_ID NOTARY_ISSUER_ID)

keys() {
    # Counts and a string: macOS's bash 3.2 can't expand an empty array under set -u.
    local found=0 missing="" key
    for key in "${keys[@]}"; do
        if [ -n "${!key:-}" ]; then found=$((found + 1)); else missing="$missing${missing:+, }$key"; fi
    done
    if [ "$found" -eq 0 ]; then
        echo none
    elif [ -z "$missing" ]; then
        echo all
    else
        echo "Missing secrets: $missing." >&2
        exit 1
    fi
}

keychain() {
    mkdir -p "$secrets_dir"
    chmod 700 "$secrets_dir"
    local password
    password=$(openssl rand -hex 32)
    security create-keychain -p "$password" "$keychain"
    security set-keychain-settings -lut 3600 "$keychain"
    security unlock-keychain -p "$password" "$keychain"
    printf '%s' "$MACOS_CERTIFICATE_P12" | base64 --decode >"$secrets_dir/certificate.p12"
    security import "$secrets_dir/certificate.p12" -k "$keychain" -f pkcs12 -P "$MACOS_CERTIFICATE_PASSWORD" \
        -T /usr/bin/codesign >/dev/null
    rm -f "$secrets_dir/certificate.p12"
    security set-key-partition-list -S apple-tool:,apple:,codesign: -s -k "$password" "$keychain" >/dev/null
    # codesign looks in the user's search list: this keychain first, then the runner's own.
    local others
    others=$(security list-keychains -d user | tr -d '"' | grep -v "$keychain" || true)
    # shellcheck disable=SC2086
    security list-keychains -d user -s "$keychain" $others
    local identity
    identity=$(security find-identity -v -p codesigning "$keychain" | awk -F'"' '/Developer ID Application/ { print $2; exit }')
    if [ -z "$identity" ]; then
        echo "The certificate has no Developer ID Application identity." >&2
        exit 1
    fi
    echo "Signing as $identity"
    if [ -n "${GITHUB_ENV:-}" ]; then echo "CORAL_SIGNING_IDENTITY=$identity" >>"$GITHUB_ENV"; fi
}

# How an app is signed: "adhoc" (no keys: an ad hoc signature, no hardened runtime; what a release without keys
# publishes), "adhoc-hardened" (pull request builds: ad hoc with the hardened runtime, to test it before a tag), or a
# Developer ID identity (the hardened runtime and a secure timestamp).
options_for() {
    case "$1" in
        adhoc) options=(--force --sign - --timestamp=none) entitlements=() ;;
        # Ad hoc signatures have no team id, so library validation would refuse every library: off for this test only.
        adhoc-hardened) options=(--force --sign - --timestamp=none --options runtime)
            entitlements=(--entitlements "$here/Coral.adhoc.entitlements") ;;
        *) options=(--force --sign "$1" --timestamp --options runtime --keychain "$keychain")
            entitlements=(--entitlements "$here/Coral.entitlements") ;;
    esac
}

is_macho() { file -b "$1" | grep -q 'Mach-O'; }

# codesign keeps the signature of a file that isn't Mach-O in extended attributes, and Velopack's update package
# drops them: an updated app would have no valid signature (task 438). So Contents/MacOS holds only Mach-O files
# (the app is published as a single file) and links; the rest lives in Contents/Resources/app, which the bundle's
# signature seals as plain resources. The links keep the paths the app reads (AppContext.BaseDirectory).
layout() {
    local app=${1:?app}
    local macos=$app/Contents/MacOS resources=$app/Contents/Resources/app entry name
    mkdir -p "$resources"
    for entry in "$macos"/* "$macos"/.[!.]*; do
        [ -e "$entry" ] || [ -L "$entry" ] || continue
        [ -L "$entry" ] && continue
        if [ -f "$entry" ] && is_macho "$entry"; then continue; fi
        name=$(basename "$entry")
        mv "$entry" "$resources/$name"
        ln -s "../Resources/app/$name" "$macos/$name"
    done
    check_layout "$app"
}

check_layout() {
    local app=${1:?app} file bad=0
    while IFS= read -r -d '' file; do
        if ! is_macho "$file"; then
            echo "Contents/MacOS has a file that is neither Mach-O nor a link: ${file#"$app"/}" >&2
            bad=1
        fi
    done < <(find "$app/Contents/MacOS" -type f -print0)
    while IFS= read -r -d '' file; do
        echo "Contents/MacOS has a folder: ${file#"$app"/}" >&2
        bad=1
    done < <(find "$app/Contents/MacOS" -mindepth 1 -type d -print0)
    [ "$bad" -eq 0 ] || exit 1
    echo "Contents/MacOS holds only Mach-O files and links"
}

sign() {
    local app=${1:?app} mode=${2:?adhoc, adhoc-hardened or an identity}
    local options entitlements
    options_for "$mode"
    check_layout "$app" >/dev/null
    local main=$app/Contents/MacOS/Coral.Desktop
    # Inside out: the libraries and programs, then the executable with the entitlements, then the bundle (which seals
    # Contents/Resources and the links). No --deep: it would give every file the app's entitlements.
    local others=()
    while IFS= read -r -d '' file; do
        [ "$file" = "$main" ] || others+=("$file")
    done < <(find "$app/Contents/MacOS" -type f -print0)
    # The old signatures go first. codesign reads a signature it replaces, and refuses one whose signing time and
    # secure timestamp differ by minutes: ONNX Runtime 1.32.0's libonnxruntime.dylib (signing time 07:27:15, its
    # timestamp 07:24:14) failed with "timestamps differ by 181 seconds - check your system clock".
    printf '%s\0' "${others[@]}" "$main" | xargs -0 -n 50 codesign --remove-signature
    printf '%s\0' "${others[@]}" | xargs -0 -n 50 codesign "${options[@]}"
    codesign "${options[@]}" ${entitlements[@]+"${entitlements[@]}"} "$main"
    codesign "${options[@]}" ${entitlements[@]+"${entitlements[@]}"} "$app"
    echo "Signed $mode: ${#others[@]} libraries and programs, the app and its bundle"
}

notarise() {
    local app=${1:?app}
    mkdir -p "$secrets_dir"
    chmod 700 "$secrets_dir"
    local key=$secrets_dir/AuthKey_$NOTARY_KEY_ID.p8 submission=$secrets_dir/Coral.zip
    printf '%s' "$NOTARY_KEY_P8" | base64 --decode >"$key"
    ditto -c -k --keepParent "$app" "$submission"
    local result status id
    # notarytool exits non-zero for a rejected app too: the status below says which, and the log why.
    result=$(xcrun notarytool submit "$submission" --key "$key" --key-id "$NOTARY_KEY_ID" --issuer "$NOTARY_ISSUER_ID" \
        --wait --timeout 30m --output-format json) || true
    status=$(plutil -extract status raw -o - - <<<"$result" 2>/dev/null || echo "no answer")
    id=$(plutil -extract id raw -o - - <<<"$result" 2>/dev/null || echo "-")
    echo "Notarisation $id: $status"
    if [ "$status" != Accepted ]; then
        [ "$id" = - ] && exit 1
        xcrun notarytool log "$id" --key "$key" --key-id "$NOTARY_KEY_ID" --issuer "$NOTARY_ISSUER_ID" || true
        exit 1
    fi
    xcrun stapler staple "$app"
}

verify() {
    local app=${1:?app} mode=${2:?adhoc, adhoc-hardened or an identity}
    check_layout "$app"
    codesign --verify --deep --strict --verbose=2 "$app"
    local details
    details=$(codesign --display --verbose=2 "$app" 2>&1)
    if [ "$mode" = adhoc ]; then
        grep -q 'flags=.*runtime' <<<"$details" && { echo "The ad hoc app should have no hardened runtime." >&2; exit 1; }
    else
        grep -q 'flags=.*runtime' <<<"$details" || { echo "The app has no hardened runtime." >&2; exit 1; }
    fi
    if [ "$mode" != adhoc ] && [ "$mode" != adhoc-hardened ]; then
        spctl --assess --type execute --verbose=4 "$app"
        xcrun stapler validate "$app"
    fi
    echo "Verified $mode"
}

# vpk notarises with a notarytool profile: the same API key, kept in the temporary keychain.
profile() {
    mkdir -p "$secrets_dir"
    chmod 700 "$secrets_dir"
    local key=$secrets_dir/AuthKey_$NOTARY_KEY_ID.p8
    printf '%s' "$NOTARY_KEY_P8" | base64 --decode >"$key"
    xcrun notarytool store-credentials coral-notary --key "$key" --key-id "$NOTARY_KEY_ID" --issuer "$NOTARY_ISSUER_ID" \
        --keychain "$keychain" >/dev/null
    rm -f "$key"
    echo coral-notary
}

keychain_path() { echo "$keychain"; }

cleanup() {
    if [ -f "$keychain" ]; then security delete-keychain "$keychain" || true; fi
    rm -rf "$secrets_dir"
}

command=${1:?Usage: sign-macos.sh keys | keychain | layout <app> | check-layout <app> | sign <app> <mode> | notarise <app> | verify <app> <mode> | profile | keychain-path | cleanup}
shift
case "$command" in
    keys | keychain | layout | sign | notarise | verify | profile | cleanup) "$command" "$@" ;;
    check-layout) check_layout "$@" ;;
    keychain-path) keychain_path ;;
    *) echo "Unknown command $command" >&2; exit 1 ;;
esac
