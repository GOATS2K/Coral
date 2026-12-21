#!/bin/sh
# Xcode build step "Coral build info": writes the app's version, build number, commit and commit date into the built
# app's Info.plist (CoralVersion, CoralBuild, CoralCommit, CoralCommitDate) for Settings › About.
# The version is major.minor from the repo's VERSION, then the app-change number: how many first-parent commits
# since VERSION last changed touch src/clients/Coral.iOS (docs/versioning.md). The build number is the first-parent
# commit count. Both need full git history: in a shallow clone the version is VERSION as it is, with no build number.
# CORAL_COMMIT and CORAL_COMMIT_DATE override git. It never fails the build: without VERSION or git the keys stay out.
plist="$TARGET_BUILD_DIR/$INFOPLIST_PATH"
root="$SRCROOT/../../.."
version=$(tr -d '[:space:]' < "$root/VERSION" 2>/dev/null)
commit=${CORAL_COMMIT:-$(git -C "$SRCROOT" rev-parse HEAD 2>/dev/null)}
date=${CORAL_COMMIT_DATE:-$(git -C "$SRCROOT" log -1 --format=%cI 2>/dev/null)}
build=""

if [ -n "$version" ] && [ "$(git -C "$root" rev-parse --is-shallow-repository 2>/dev/null)" = "false" ]; then
    since=$(git -C "$root" log -1 --format=%H -- VERSION 2>/dev/null)
    change=$(git -C "$root" rev-list --count --first-parent "$since..HEAD" -- src/clients/Coral.iOS 2>/dev/null)
    count=$(git -C "$root" rev-list --count --first-parent HEAD 2>/dev/null)
    if [ -n "$since" ] && [ -n "$change" ] && [ -n "$count" ]; then
        version="$(echo "$version" | cut -d. -f1-2).$change"
        build=$count
    fi
fi

set_key() {
    /usr/libexec/PlistBuddy -c "Delete :$1" "$plist" >/dev/null 2>&1
    [ -n "$2" ] && /usr/libexec/PlistBuddy -c "Add :$1 string $2" "$plist"
}
set_key CoralVersion "$version"
set_key CoralBuild "$build"
set_key CoralCommit "$commit"
set_key CoralCommitDate "$date"
echo "Coral build info: ${version:-no VERSION} (${build:-no build number}) ${commit:-no commit} ${date:-no date}"
exit 0
