#!/usr/bin/env bash
# Archives Coral and uploads it to App Store Connect, where it shows up in TestFlight.
#   scripts/testflight.sh              archive and upload
#   scripts/testflight.sh --no-upload  archive and export the .ipa only (build/testflight/export)
#
# The version and build number come from scripts/version.sh (VERSION and git), the ones Settings › About shows.
# The build number is the first-parent commit count, so upload from main; each commit can be uploaded once.
# Signs in with the Apple ID in Xcode → Settings → Accounts. To sign in with an App Store Connect API key
# instead (no Xcode account needed), set ASC_KEY_PATH (the .p8), ASC_KEY_ID and ASC_ISSUER_ID.
# With a key, it stops when nothing built into the app (app-paths.txt) changed since the last build in TestFlight.
# With a key, the build also gets release notes in TestFlight (scripts/testflight-notes.py). A failure there doesn't
# stop the upload, but the script then ends with an error.
set -euo pipefail
cd "$(dirname "$0")/.."

TEAM=X569A9YSYF
DESTINATION=upload
[ "${1:-}" = "--no-upload" ] && DESTINATION=export
read -r VERSION BUILD_NUMBER < <(scripts/version.sh) || true
[ -n "${BUILD_NUMBER:-}" ] || { echo "No build number: VERSION is missing or the clone is shallow (git fetch --unshallow)."; exit 1; }
OUT=build/testflight
ARCHIVE="$OUT/Coral.xcarchive"

AUTH=()
if [ -n "${ASC_KEY_PATH:-}" ]; then
  AUTH=(-authenticationKeyPath "$ASC_KEY_PATH" -authenticationKeyID "${ASC_KEY_ID:?ASC_KEY_ID is not set}"
        -authenticationKeyIssuerID "${ASC_ISSUER_ID:?ASC_ISSUER_ID is not set}")
fi

if [ "$DESTINATION" = upload ] && [ -n "${ASC_KEY_PATH:-}" ]; then
  CHANGED=$(scripts/testflight-notes.py changed "$BUILD_NUMBER") || CHANGED=unknown # no answer: upload
  if [ "$CHANGED" = no ]; then
    echo "Nothing to upload: the app is the same as TestFlight's last build. Tests, scripts and docs don't count."
    exit 0
  fi
fi

rm -rf "$OUT"
mkdir -p "$OUT"
xcodegen generate --quiet

NOTES="$OUT/notes.txt"
if [ -n "${ASC_KEY_PATH:-}" ]; then
  if scripts/testflight-notes.py write "$BUILD_NUMBER" > "$NOTES"; then
    echo "Release notes:"
    cat "$NOTES"
  else
    rm -f "$NOTES"
    echo "Couldn't write the release notes."
  fi
fi

echo "Archiving Coral $VERSION ($BUILD_NUMBER)"
xcodebuild archive -project Coral.xcodeproj -scheme Coral -configuration Release \
  -destination 'generic/platform=iOS' -archivePath "$ARCHIVE" \
  MARKETING_VERSION="$VERSION" CURRENT_PROJECT_VERSION="$BUILD_NUMBER" -allowProvisioningUpdates ${AUTH[@]+"${AUTH[@]}"} \
  -quiet > "$OUT/archive.log" 2>&1 || { tail -40 "$OUT/archive.log"; echo "Archive failed; full log: $OUT/archive.log"; exit 1; }

cat > "$OUT/ExportOptions.plist" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
	<key>method</key><string>app-store-connect</string>
	<key>destination</key><string>$DESTINATION</string>
	<key>teamID</key><string>$TEAM</string>
	<key>signingStyle</key><string>automatic</string>
	<key>manageAppVersionAndBuildNumber</key><false/>
</dict>
</plist>
EOF

echo "Exporting ($DESTINATION)"
# The export runs /usr/bin/rsync (openrsync), which starts its other end as the first rsync on PATH. Homebrew's
# rsync 3.x rejects openrsync's -E ("Copy failed"), so the system tools go first.
PATH="/usr/bin:/bin:/usr/sbin:/sbin:$PATH" xcodebuild -exportArchive -archivePath "$ARCHIVE" -exportPath "$OUT/export" \
  -exportOptionsPlist "$OUT/ExportOptions.plist" -allowProvisioningUpdates ${AUTH[@]+"${AUTH[@]}"} \
  > "$OUT/export.log" 2>&1 || { tail -40 "$OUT/export.log"; echo "Export failed; full log: $OUT/export.log"; exit 1; }

if [ "$DESTINATION" = upload ]; then
  echo "Uploaded Coral $VERSION ($BUILD_NUMBER). It appears in TestFlight after App Store Connect processes it (usually 5–15 min)."
  if [ -n "${ASC_KEY_PATH:-}" ]; then
    { [ -f "$NOTES" ] && scripts/testflight-notes.py set "$BUILD_NUMBER" "$NOTES"; } ||
      { echo "Build $BUILD_NUMBER is uploaded, but has no release notes. Set them with scripts/testflight-notes.py set $BUILD_NUMBER <file>."; exit 1; }
    echo "Release notes set."
  fi
else
  echo "Exported $OUT/export/Coral.ipa ($VERSION, build $BUILD_NUMBER)."
fi
