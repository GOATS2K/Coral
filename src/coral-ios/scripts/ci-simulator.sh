#!/usr/bin/env bash
# Creates and boots a fresh iPhone simulator on the newest iOS runtime, ready for UI tests. Prints its UDID.
#   scripts/ci-simulator.sh [name]
set -euo pipefail
name="${1:-Coral CI}"
read -r runtime device < <(xcrun simctl list -j runtimes devicetypes | python3 -c '
import json, sys
d = json.load(sys.stdin)
rt = max((r for r in d["runtimes"] if r["platform"] == "iOS" and r["isAvailable"]), key=lambda r: [int(x) for x in r["version"].split(".")])
ids = [t for t in rt.get("supportedDeviceTypes", d["devicetypes"]) if t["name"].startswith("iPhone") and t["name"].endswith(" Pro")]
print(rt["identifier"], ids[-1]["identifier"])')
udid=$(xcrun simctl create "$name" "$device" "$runtime")
xcrun simctl boot "$udid"
xcrun simctl bootstatus "$udid" > /dev/null
# Without this XCTest waits ~5 min after every test for a crash report that never comes.
xcrun simctl spawn "$udid" defaults write NSGlobalDomain XCTCrashReportCollectionTimeout -float 5
echo "$udid"
