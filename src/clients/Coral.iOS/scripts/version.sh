#!/bin/sh
# Prints the iOS app's version and build number, separated by a space (docs/versioning.md). Used by build-info.sh
# (Settings › About) and testflight.sh (CFBundleShortVersionString and CFBundleVersion).
# The version is major.minor from the repo's VERSION, then the app-change number: how many first-parent commits
# since VERSION last changed touch what is built into the app (app-paths.txt). The build number is the first-parent
# commit count.
# Both need full git history: in a shallow clone it prints VERSION as it is and no build number.
# Prints nothing without VERSION. Test: testflight.test.py.
root="$(cd "$(dirname "$0")/../../../.." && pwd)"
ios=src/clients/Coral.iOS
version=$(tr -d '[:space:]' < "$root/VERSION" 2>/dev/null)
[ -n "$version" ] || exit 0
build=""
if [ "$(git -C "$root" rev-parse --is-shallow-repository 2>/dev/null)" = "false" ]; then
    since=$(git -C "$root" log -1 --format=%H -- VERSION 2>/dev/null)
    # Before app-paths.txt, every commit in the iOS folder counted. They still do, so the version never goes down.
    listed=$(git -C "$root" log --first-parent --diff-filter=A --format=%H -- "$ios/scripts/app-paths.txt" 2>/dev/null | tail -1)
    old=$(git -C "$root" rev-list --count --first-parent "${listed:-HEAD}" "^$since" -- "$ios" 2>/dev/null)
    # The paths have no spaces.
    # shellcheck disable=SC2046
    new=$(git -C "$root" rev-list --count --first-parent HEAD "^$since" "^${listed:-HEAD}" -- $(grep -v '^#' "$root/$ios/scripts/app-paths.txt") 2>/dev/null)
    count=$(git -C "$root" rev-list --count --first-parent HEAD 2>/dev/null)
    if [ -n "$since" ] && [ -n "$old" ] && [ -n "$new" ] && [ -n "$count" ]; then
        version="$(echo "$version" | cut -d. -f1-2).$((old + new))"
        build=$count
    fi
fi
echo "$version $build"
