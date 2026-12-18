#!/bin/sh
# Xcode build step "Coral build info": writes the repo's VERSION, the commit and the commit's date into the built
# app's Info.plist (CoralVersion, CoralCommit, CoralCommitDate) for Settings › About. CORAL_COMMIT and
# CORAL_COMMIT_DATE override git. It never fails the build: without VERSION or git the keys stay out.
plist="$TARGET_BUILD_DIR/$INFOPLIST_PATH"
root="$SRCROOT/../../.."
version=$(tr -d '[:space:]' < "$root/VERSION" 2>/dev/null)
commit=${CORAL_COMMIT:-$(git -C "$SRCROOT" rev-parse HEAD 2>/dev/null)}
date=${CORAL_COMMIT_DATE:-$(git -C "$SRCROOT" log -1 --format=%cI 2>/dev/null)}

set_key() {
    /usr/libexec/PlistBuddy -c "Delete :$1" "$plist" >/dev/null 2>&1
    [ -n "$2" ] && /usr/libexec/PlistBuddy -c "Add :$1 string $2" "$plist"
}
set_key CoralVersion "$version"
set_key CoralCommit "$commit"
set_key CoralCommitDate "$date"
echo "Coral build info: ${version:-no VERSION} ${commit:-no commit} ${date:-no date}"
exit 0
