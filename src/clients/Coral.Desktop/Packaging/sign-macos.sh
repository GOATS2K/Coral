#!/usr/bin/env bash
# Signs and notarises Coral.app and the macOS server folders with Apple's own tools (security, codesign, notarytool,
# stapler, spctl).
#   sign-macos.sh keys                       which of the five release secrets are set: "none" or "all"; fails on some
#   sign-macos.sh keychain                   a temporary keychain with the Developer ID certificate; writes its identity
#   sign-macos.sh layout <app>               moves every file in Contents/MacOS that isn't Mach-O (and every folder) to
#                                            Contents/Resources/app, with a link in its place
#   sign-macos.sh check-layout <app>         fails when Contents/MacOS holds a file that is neither Mach-O nor a link
#   sign-macos.sh sign <app> <mode>          the Mach-O files in Contents/MacOS, then the app. mode: adhoc,
#                                            adhoc-hardened, or a Developer ID identity (hardened runtime, secure
#                                            timestamp). See options_for.
#   sign-macos.sh sign-folder <folder> <mode>  every Mach-O file of a server folder, then Coral.Api
#   sign-macos.sh sign-zip <zip> <mode>      unzips a server zip, signs and verifies its folder, zips it again in place
#   sign-macos.sh verify <app> <mode>        before notarising: codesign --verify --strict, the layout, the hardened
#                                            runtime, and the team for a Developer ID
#   sign-macos.sh verify-folder <folder> <mode>  the same for each Mach-O file of a server folder
#   sign-macos.sh notarise-submit <file> <id file>  uploads a zip (or an app, zipped) without waiting; prints the
#                                            submission id at once and writes it to the id file
#   sign-macos.sh notarise-wait <id file>    waits up to 60 minutes for that submission; fails unless it is Accepted
#   sign-macos.sh check-notarised <app or folder>  after notarising. An app: spctl and its stapled ticket. A folder:
#                                            codesign's online notarisation check on each Mach-O file
#   sign-macos.sh quarantine <folder>        puts the quarantine flag on every file, as a browser download does
#   sign-macos.sh keychain-path              the temporary keychain's path (for vpk)
#   sign-macos.sh cleanup                    deletes the keychain and the decoded key files (run it after a failure too)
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

# How an app or a server folder is signed: "adhoc" (no keys: an ad hoc signature, no hardened runtime; what a release without keys
# publishes), "adhoc-hardened" (pull request builds: ad hoc with the hardened runtime, to test it before a tag), or a
# Developer ID identity (the hardened runtime and a secure timestamp).
options_for() {
    case "$1" in
        adhoc) options=(--force --sign - --timestamp=none) entitlements=() ;;
        # Ad hoc signatures have no team id, so library validation would refuse every library: off for this test only.
        # A server folder's Coral.Api gets the same entitlements.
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

# Signs <main> last, with the mode's entitlements, after the other files. No --deep: it would give every file the
# entitlements.
sign_files() {
    local main=$1
    shift
    # The old signatures go first. codesign reads a signature it replaces, and refuses one whose signing time and
    # secure timestamp differ by minutes: ONNX Runtime 1.32.0's libonnxruntime.dylib (signing time 07:27:15, its
    # timestamp 07:24:14) failed with "timestamps differ by 181 seconds - check your system clock".
    printf '%s\0' "$@" "$main" | xargs -0 -n 50 codesign --remove-signature
    if [ "$#" -gt 0 ]; then printf '%s\0' "$@" | xargs -0 -n 50 codesign "${options[@]}"; fi
    codesign "${options[@]}" ${entitlements[@]+"${entitlements[@]}"} "$main"
}

sign() {
    local app=${1:?app} mode=${2:?adhoc, adhoc-hardened or an identity}
    local options entitlements
    options_for "$mode"
    check_layout "$app" >/dev/null
    local main=$app/Contents/MacOS/Coral.Desktop
    # Inside out: the libraries and programs, then the executable with the entitlements, then the bundle (which seals
    # Contents/Resources and the links).
    local others=()
    while IFS= read -r -d '' file; do
        [ "$file" = "$main" ] || others+=("$file")
    done < <(find "$app/Contents/MacOS" -type f -print0)
    sign_files "$main" ${others[@]+"${others[@]}"}
    codesign "${options[@]}" ${entitlements[@]+"${entitlements[@]}"} "$app"
    echo "Signed $mode: ${#others[@]} libraries and programs, the app and its bundle"
}

# The Mach-O files of a server folder (Coral.Api, ffmpeg, ffprobe, the native libraries), found by looking at each
# file. Coral.Api is last.
macho_files() {
    local folder=$1 file
    while IFS= read -r -d '' file; do
        if is_macho "$file"; then printf '%s\0' "$file"; fi
    done < <(find "$folder" -type f -print0)
}

sign_folder() {
    local folder=${1:?folder} mode=${2:?adhoc, adhoc-hardened or an identity}
    local options entitlements
    options_for "$mode"
    local main=$folder/Coral.Api
    [ -f "$main" ] || { echo "$folder has no Coral.Api." >&2; exit 1; }
    local others=()
    while IFS= read -r -d '' file; do
        [ "$file" = "$main" ] || others+=("$file")
    done < <(macho_files "$folder")
    sign_files "$main" ${others[@]+"${others[@]}"}
    echo "Signed $mode: $((${#others[@]} + 1)) files in $(basename "$folder")"
}

# A server zip (package.sh) holds one folder. It is signed and verified, then zipped again in place as package.sh
# zips it: zip keeps the executable bits.
sign_zip() {
    local zip=${1:?zip} mode=${2:?adhoc, adhoc-hardened or an identity}
    zip=$(cd "$(dirname "$zip")" && pwd)/$(basename "$zip")
    local work
    work=$(mktemp -d)
    unzip -q "$zip" -d "$work"
    local folder
    folder=$(find "$work" -mindepth 1 -maxdepth 1 -type d)
    [ -n "$folder" ] && [ "$(printf '%s\n' "$folder" | wc -l)" -eq 1 ] || { echo "$zip should hold one folder." >&2; exit 1; }
    sign_folder "$folder" "$mode"
    verify_folder "$folder" "$mode"
    rm -f "$zip"
    (cd "$work" && zip -qr9 "$zip" "$(basename "$folder")")
    rm -rf "$work"
    echo "Signed $(basename "$zip")"
}

# The API key, decoded once into the 0700 folder that cleanup deletes.
notary_key() {
    mkdir -p "$secrets_dir"
    chmod 700 "$secrets_dir"
    notary_key_file=$secrets_dir/AuthKey_$NOTARY_KEY_ID.p8
    [ -f "$notary_key_file" ] || printf '%s' "$NOTARY_KEY_P8" | base64 --decode >"$notary_key_file"
}

notarytool() {
    xcrun notarytool "$@" --key "$notary_key_file" --key-id "$NOTARY_KEY_ID" --issuer "$NOTARY_ISSUER_ID"
}

json_value() { plutil -extract "$1" raw -o - - <<<"$2" 2>/dev/null || true; }

# Upload only: the id is in the log at once, so a slow answer can always be looked up later.
notarise_submit() {
    local file=${1:?file} id_file=${2:?id file}
    notary_key
    if [ -d "$file" ]; then
        local zip
        zip=$(mktemp -d "$temp/coral-notarise.XXXXXX")/$(basename "$file").zip
        ditto -c -k --keepParent "$file" "$zip"
        file=$zip
    fi
    local result id
    result=$(notarytool submit "$file" --output-format json) || true
    id=$(json_value id "$result")
    if [ -z "$id" ]; then
        echo "The upload to the notary service failed." >&2
        echo "$result" >&2
        exit 1
    fi
    echo "Notarisation submitted: $id"
    printf '%s\n' "$id" >"$id_file"
}

notarise_wait() {
    local id_file=${1:?id file} id
    id=$(tr -d '[:space:]' <"$id_file")
    notary_key
    # wait exits non-zero for a rejected submission and for a timeout: info below says which.
    notarytool wait "$id" --timeout 60m >/dev/null || true
    local status
    status=$(json_value status "$(notarytool info "$id" --output-format json || true)")
    echo "Notarisation $id: ${status:-no answer}"
    case "$status" in
        Accepted) ;;
        Invalid | Rejected)
            notarytool log "$id" || true
            exit 1
            ;;
        *)
            echo "Notarisation $id had no answer after 60 minutes." >&2
            echo "To see the answer later, run xcrun notarytool info $id." >&2
            exit 1
            ;;
    esac
}

# The team id of a Developer ID identity: "Developer ID Application: Name (TEAMID)".
team_of() { sed -n 's/.*(\([A-Z0-9]*\))$/\1/p' <<<"$1"; }

# One signed file or app: the hardened runtime as the mode wants it, and the identity's team for a Developer ID.
check_signature() {
    local path=$1 mode=$2 details
    details=$(codesign --display --verbose=2 "$path" 2>&1)
    if [ "$mode" = adhoc ]; then
        grep -q 'flags=.*runtime' <<<"$details" && { echo "$path should have no hardened runtime." >&2; exit 1; }
    else
        grep -q 'flags=.*runtime' <<<"$details" || { echo "$path has no hardened runtime." >&2; exit 1; }
    fi
    if [ "$mode" != adhoc ] && [ "$mode" != adhoc-hardened ]; then
        local team
        team=$(team_of "$mode")
        grep -qx "TeamIdentifier=$team" <<<"$details" || { echo "$path has another team id." >&2; exit 1; }
    fi
}

verify() {
    local app=${1:?app} mode=${2:?adhoc, adhoc-hardened or an identity}
    check_layout "$app"
    codesign --verify --deep --strict --verbose=2 "$app"
    check_signature "$app" "$mode"
    echo "Verified $mode"
}

verify_folder() {
    local folder=${1:?folder} mode=${2:?adhoc, adhoc-hardened or an identity} count=0 file
    while IFS= read -r -d '' file; do
        codesign --verify --strict "$file"
        check_signature "$file" "$mode"
        count=$((count + 1))
    done < <(macho_files "$folder")
    [ -f "$folder/Coral.Api" ] || { echo "$folder has no Coral.Api." >&2; exit 1; }
    echo "Verified $mode: $count files in $(basename "$folder")"
}

# After notarising. spctl is for apps only: it refuses a plain program ("does not seem to be an app") even when it
# is notarised. For those, codesign checks the ticket online (the notarized requirement).
check_notarised() {
    local path=${1:?app or folder} file
    path=${path%/}
    if [[ "$path" == *.app ]]; then
        spctl --assess --type execute --verbose=4 "$path"
        xcrun stapler validate "$path"
    else
        while IFS= read -r -d '' file; do
            codesign --verify --strict --check-notarization -R=notarized "$file" ||
                { echo "${file#"$path"/} is not notarised." >&2; exit 1; }
        done < <(macho_files "$path")
    fi
    echo "Notarised: $(basename "$path")"
}

# What a browser download and Archive Utility give every file.
quarantine() {
    local folder=${1:?folder}
    find "$folder" -exec xattr -w com.apple.quarantine "0083;$(printf %x "$(date +%s)");Safari;" {} +
    echo "Quarantined $(basename "$folder")"
}

keychain_path() { echo "$keychain"; }

cleanup() {
    if [ -f "$keychain" ]; then security delete-keychain "$keychain" || true; fi
    rm -rf "$secrets_dir"
}

usage="Usage: sign-macos.sh keys | keychain | layout <app> | check-layout <app> | sign <app> <mode> | sign-folder <folder> <mode> | sign-zip <zip> <mode> | verify <app> <mode> | verify-folder <folder> <mode> | notarise-submit <file> <id file> | notarise-wait <id file> | check-notarised <app or folder> | quarantine <folder> | keychain-path | cleanup"
command=${1:?$usage}
shift
case "$command" in
    keys | keychain | layout | sign | verify | quarantine | cleanup) "$command" "$@" ;;
    check-layout | sign-folder | sign-zip | verify-folder | notarise-submit | notarise-wait | check-notarised)
        "${command//-/_}" "$@" ;;
    keychain-path) keychain_path ;;
    *) echo "Unknown command $command. $usage" >&2; exit 1 ;;
esac
