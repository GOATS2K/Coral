#!/usr/bin/env bash
# Signs and notarises Coral.app with Apple's own tools (security, codesign, notarytool, stapler, spctl).
#   sign-macos.sh keys                 which of the five release secrets are set: "none" or "all"; fails on some
#   sign-macos.sh keychain             a temporary keychain with the Developer ID certificate; writes its identity
#   sign-macos.sh sign <app> <id>      every library and program, then the app, with the hardened runtime and a secure
#                                      timestamp; "-" signs ad-hoc (pull request builds), with neither
#   sign-macos.sh notarise <app>       submits the app, waits, staples the ticket
#   sign-macos.sh verify <app>         codesign, spctl and stapler checks
#   sign-macos.sh cleanup              deletes the keychain and the decoded key files (run it after a failure too)
# The secrets come from the environment and never go to the log. No set -x here.
set -euo pipefail

here=$(cd "$(dirname "$0")" && pwd)
temp=${RUNNER_TEMP:-${TMPDIR:-/tmp}}
keychain=$temp/coral-signing.keychain-db
secrets_dir=$temp/coral-signing
keys=(MACOS_CERTIFICATE_P12 MACOS_CERTIFICATE_PASSWORD NOTARY_KEY_P8 NOTARY_KEY_ID NOTARY_ISSUER_ID)

keys() {
    local set=() missing=() key
    for key in "${keys[@]}"; do
        if [ -n "${!key:-}" ]; then set+=("$key"); else missing+=("$key"); fi
    done
    if [ ${#set[@]} -eq 0 ]; then
        echo none
    elif [ ${#missing[@]} -eq 0 ]; then
        echo all
    else
        echo "Missing secrets: $(IFS=,; echo "${missing[*]}" | sed 's/,/, /g')." >&2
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

sign() {
    local app=${1:?app} identity=${2:?identity}
    local options=(--force --sign "$identity")
    if [ "$identity" = - ]; then
        options+=(--timestamp=none)
    else
        options+=(--options runtime --timestamp --keychain "$keychain")
    fi
    local main=$app/Contents/MacOS/Coral.Desktop count=0 file
    # Inside out: every Mach-O file but the app's own executable, then the executable with the entitlements, then
    # the bundle. No --deep: it would sign everything with the app's entitlements.
    while IFS= read -r -d '' file; do
        [ "$file" = "$main" ] && continue
        if file -b "$file" | grep -q 'Mach-O'; then
            codesign "${options[@]}" "$file"
            count=$((count + 1))
        fi
    done < <(find "$app/Contents/MacOS" -type f -print0)
    codesign "${options[@]}" --entitlements "$here/Coral.entitlements" "$main"
    codesign "${options[@]}" --entitlements "$here/Coral.entitlements" "$app"
    echo "Signed $count libraries and programs, the app and its bundle"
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
    local app=${1:?app}
    codesign --verify --deep --strict --verbose=2 "$app"
    codesign --display --verbose=2 "$app" 2>&1 | grep -q 'flags=.*runtime' || { echo "The app has no hardened runtime." >&2; exit 1; }
    spctl --assess --type execute --verbose=4 "$app"
    xcrun stapler validate "$app"
}

cleanup() {
    if [ -f "$keychain" ]; then security delete-keychain "$keychain" || true; fi
    rm -rf "$secrets_dir"
}

command=${1:?Usage: sign-macos.sh keys | keychain | sign <app> <identity> | notarise <app> | verify <app> | cleanup}
shift
case "$command" in
    keys | keychain | sign | notarise | verify | cleanup) "$command" "$@" ;;
    *) echo "Unknown command $command" >&2; exit 1 ;;
esac
