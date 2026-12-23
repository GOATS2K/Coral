#!/usr/bin/env bash
# CI's update test (desktop.yml › update): installs an older package the way a user does, updates it to the package
# of this commit from a local feed signed with a test key, and checks that the new version runs with the same data.
# Also: the shipped package refuses a feed signed with the test key, and a damaged or cut-off download leaves the old
# version working with no partial download left.
#   check-update.sh <rid> <old package folder> <new package folder> <test private key> <tests/Content> <UpdateKey.cs>
#     old package  package.sh's output for <version>-update.0 with the test public key built in
#     new package  package.sh's output for this commit, as it ships (the release keys of UpdateKey.cs, or none)
# Runs on a runner with no .NET. Linux: the AppImage runs mounted, or extracted where there is no FUSE
# (APPIMAGE_EXTRACT_AND_RUN=1).
set -euo pipefail

rid=${1:?rid}
old=$(cd "${2:?old package folder}" && pwd)
new=$(cd "${3:?new package folder}" && pwd)
key=${4:?test private key}
content=$(cd "${5:?tests/Content}" && pwd)
source=${6:?UpdateKey.cs}
here=$(cd "$(dirname "$0")" && pwd)
work=$(mktemp -d)
channel=desktop-$rid
exe=""
[ "$rid" = win-x64 ] && exe=.exe
native() { if [ -n "$exe" ] && command -v cygpath >/dev/null; then cygpath -w "$1"; else echo "$1"; fi; }
fail() { echo "::error::$*" >&2; exit 1; }
# Windows runners have python, not python3.
py=$(command -v python3 || command -v python)

case "$rid" in
    linux-*)
        packages="${XDG_CACHE_HOME:-$HOME/.cache}/Coral Desktop/updates"
        # As in Ubuntu's desktop session: new folders are writable for the user's group. Beta 2 refused to update there.
        umask 0002
        ;;
    osx-arm64) packages=$HOME/Library/Caches/velopack/CoralDesktop/packages ;;
    win-x64) packages=$(cygpath -u "$LOCALAPPDATA")/CoralDesktop/packages ;;
esac

# The feed of the new package, signed with the test key.
feed=$work/feed
mkdir -p "$feed" "$work/empty"
cp "$new"/CoralDesktop-*-"$channel"-full.nupkg "$new/releases.$channel.json" "$feed/"
"$here/sign-feed.sh" sign "$key" "$feed/releases.$channel.json"
new_version=$(basename "$feed"/CoralDesktop-*-"$channel"-full.nupkg | sed -E "s/^CoralDesktop-(.*)-$channel-full\.nupkg$/\1/")
old_version=$(basename "$old"/CoralDesktop-*-"$channel"-full.nupkg | sed -E "s/^CoralDesktop-(.*)-$channel-full\.nupkg$/\1/")
test_fp=$(openssl pkey -in "$key" -pubout | openssl pkey -pubin -outform DER | { sha256sum 2>/dev/null || shasum -a 256; } | cut -c1-16)
release_pem=$work/release.pem
"$here/sign-feed.sh" release-key "$source" >"$release_pem"
release_fp=none
[ -s "$release_pem" ] && release_fp=$("$here/sign-feed.sh" fingerprint "$release_pem")
echo "Updating $old_version (test key $test_fp) to $new_version (release key $release_fp)"

# A copy of a package where it can be run and updated: echoes the folder check-package.sh takes, and sets $app.
place() {
    local from=$1 to=$2
    mkdir -p "$to"
    case "$rid" in
        linux-*)
            cp "$from"/coral-desktop-*-"$rid".AppImage "$to/Coral.AppImage"
            chmod +x "$to/Coral.AppImage"
            app=$to/Coral.AppImage
            ;;
        osx-arm64)
            ditto -x -k "$from"/coral-desktop-*-macos-arm64.zip "$to"
            app=$to/Coral.app/Contents/MacOS/Coral.Desktop
            ;;
        win-x64)
            powershell -NoProfile -Command "Expand-Archive -Path '$(native "$(ls "$from"/coral-desktop-*-windows-x64-portable.zip)")' -DestinationPath '$(native "$to")'"
            app=$to/current/Coral.Desktop.exe
            ;;
    esac
}

# Runs the installed app's --update-from: its output in $work/update.log, its exit code in $status.
update_from() {
    status=0
    "$app" --update-from "$1" >"$work/update.log" 2>&1 || status=$?
    grep '^update: ' "$work/update.log" >&2 || cat "$work/update.log" >&2
}

version_of_app() {
    update_from "$(native "$work/empty")"
    sed -nE 's/^update: this is ([^,]+),.*/\1/p' "$work/update.log" | head -1
}

# macOS: the installed app's signature, before and after the update, also for ad hoc packages: an update package
# that loses signatures (extended attributes on files that aren't Mach-O) shows here without a Developer ID.
mac_signature() {
    [ "$rid" = osx-arm64 ] || return 0
    "$here/sign-macos.sh" check-layout "$installed"
    codesign --verify --deep --strict --verbose=2 "$installed" || fail "the installed app's signature is not valid ($1)"
}

no_partial() {
    if ls "$packages"/*.partial >/dev/null 2>&1; then fail "a partial download was left in $packages"; fi
}

echo "::group::The shipped package refuses the test key"
place "$new" "$work/shipped"
update_from "$(native "$feed")"
grep -q "key $release_fp" "$work/update.log" || fail "the shipped package's key is not $release_fp"
if [ "$release_fp" = none ]; then
    # No release key yet: the build never updates itself and reads no feed.
    [ "$status" -eq 3 ] && grep -q '^update: off' "$work/update.log" || fail "a build with no key should be off (exit $status)"
else
    [ "$status" -eq 4 ] && grep -q 'no valid signature' "$work/update.log" || fail "the shipped package accepted the test key (exit $status)"
fi
[ "$(version_of_app)" = "$new_version" ] || fail "the shipped package changed its version"
echo "::endgroup::"

echo "::group::Install $old_version"
case "$rid" in
    linux-*)
        place "$old" "$HOME/Applications"
        installed=$app
        ;;
    osx-arm64)
        place "$old" "$work/Applications"
        installed=$work/Applications/Coral.app
        ;;
    win-x64)
        # Velopack's Setup, for this user, with no window: %LocalAppData%\CoralDesktop.
        setup=$(ls "$old"/coral-desktop-*-windows-x64-setup.exe)
        "$setup" --silent
        root=$(cygpath -u "$LOCALAPPDATA")/CoralDesktop
        for _ in $(seq 60); do [ -f "$root/current/Coral.Desktop.exe" ] && break; sleep 2; done
        [ -f "$root/current/Coral.Desktop.exe" ] || fail "Setup didn't install Coral in $root"
        sleep 5
        taskkill //IM Coral.Desktop.exe //F >/dev/null 2>&1 || true
        app=$root/current/Coral.Desktop.exe
        installed=$root
        ;;
esac
[ "$(version_of_app)" = "$old_version" ] || fail "the installed app is not $old_version"
mac_signature "before the update"
grep -q "key $test_fp" "$work/update.log" || fail "the old package doesn't have the test key"
echo "::endgroup::"

echo "::group::$old_version: the package check, with data"
export CORAL_CHECK_DATA=$work/data
"$here/check-package.sh" "$installed" "$content" | tee "$work/check-old.txt"
grep -q '^Music folders already added: 0' "$work/check-old.txt" || fail "the first check didn't start from empty data"
echo "::endgroup::"

echo "::group::A damaged update leaves $old_version working"
damaged=$work/damaged
cp -R "$feed" "$damaged"
"$py" -I -c 'import sys; p = sys.argv[1]; b = bytearray(open(p, "rb").read()); b[len(b) // 2] ^= 0xFF; open(p, "wb").write(b)' \
    "$(native "$(ls "$damaged"/*.nupkg)")"
update_from "$(native "$damaged")"
[ "$status" -eq 5 ] && grep -q 'download failed (Damaged)' "$work/update.log" || fail "a damaged package wasn't refused (exit $status)"
no_partial
[ "$(version_of_app)" = "$old_version" ] || fail "the damaged update changed the version"
echo "::endgroup::"

echo "::group::A cut-off download leaves $old_version working"
"$py" -I "$here/serve-cut.py" "$(native "$feed")" "$(native "$work/port")" 2>"$work/serve.log" &
server=$!
for _ in $(seq 50); do [ -s "$work/port" ] && break; sleep 0.2; done
update_from "http://127.0.0.1:$(cat "$work/port")/"
kill "$server" 2>/dev/null || true
[ "$status" -eq 5 ] && grep -q 'download failed (Stopped)' "$work/update.log" || fail "a cut-off download wasn't reported (exit $status)"
no_partial
[ "$(version_of_app)" = "$old_version" ] || fail "the cut-off update changed the version"
echo "::endgroup::"

echo "::group::Update $old_version to $new_version"
update_from "$(native "$feed")"
[ "$status" -eq 0 ] && grep -q "installing it after exit" "$work/update.log" || fail "the update didn't download (exit $status)"
version=""
for _ in $(seq 60); do
    sleep 3
    version=$(version_of_app || true)
    [ "$version" = "$new_version" ] && break
done
[ "$version" = "$new_version" ] || fail "after the update the app is ${version:-not running}, not $new_version"
mac_signature "after the update"
echo "::endgroup::"

echo "::group::$new_version: the package check on the same data"
"$here/check-package.sh" "$installed" "$content" | tee "$work/check-new.txt"
grep -q '^Music folders already added: 1' "$work/check-new.txt" || fail "the new version didn't find the old version's library"
grep -q "^update key: $release_fp" "$work/check-new.txt" || fail "the updated app's key is not $release_fp"
echo "::endgroup::"

echo "Updated $old_version to $new_version: the new version runs with the same data."
if [ -n "${GITHUB_STEP_SUMMARY:-}" ]; then
    echo "Update test ($rid): $old_version → $new_version, damaged and cut-off downloads refused." >>"$GITHUB_STEP_SUMMARY"
fi
