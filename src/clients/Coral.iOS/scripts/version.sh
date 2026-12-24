#!/bin/sh
# Prints the iOS app's version and build number, separated by a space (docs/versioning.md). Used by build-info.sh
# (Settings › About) and testflight.sh (CFBundleShortVersionString and CFBundleVersion).
# The version is major.minor from the repo's VERSION, then the app-change number: how many first-parent commits
# since VERSION last changed touch src/clients/Coral.iOS. The build number is the first-parent commit count.
# Both need full git history: in a shallow clone it prints VERSION as it is and no build number.
# Prints nothing without VERSION.
root="$(cd "$(dirname "$0")/../../../.." && pwd)"
version=$(tr -d '[:space:]' < "$root/VERSION" 2>/dev/null)
[ -n "$version" ] || exit 0
build=""
if [ "$(git -C "$root" rev-parse --is-shallow-repository 2>/dev/null)" = "false" ]; then
    since=$(git -C "$root" log -1 --format=%H -- VERSION 2>/dev/null)
    change=$(git -C "$root" rev-list --count --first-parent "$since..HEAD" -- src/clients/Coral.iOS 2>/dev/null)
    count=$(git -C "$root" rev-list --count --first-parent HEAD 2>/dev/null)
    if [ -n "$since" ] && [ -n "$change" ] && [ -n "$count" ]; then
        version="$(echo "$version" | cut -d. -f1-2).$change"
        build=$count
    fi
fi
echo "$version $build"
