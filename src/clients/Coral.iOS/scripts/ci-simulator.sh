#!/usr/bin/env bash
# Creates and boots a fresh iPhone simulator on the newest iOS runtime, ready for UI tests. Prints its UDID.
#   scripts/ci-simulator.sh [name]
set -euo pipefail
name="${1:-Coral CI}"
read -r runtime device < <(xcrun simctl list -j runtimes devicetypes | python3 -c '
import json, sys
d = json.load(sys.stdin)
rt = max((r for r in d["runtimes"] if r["platform"] == "iOS" and r["isAvailable"]), key=lambda r: [int(x) for x in r["version"].split(".")])
types = rt.get("supportedDeviceTypes") or d["devicetypes"]
import re
gen = lambda t: [int(n) for n in re.findall(r"\d+", t["name"])] or [0]
# Newest last: the list is not in model order (iPhone 11 Pro can come after iPhone 17 Pro).
phones = sorted((t for t in types if t["name"].startswith("iPhone")), key=gen)
# An iPhone Pro if the runtime has one, else the newest iPhone it has.
ids = [t for t in phones if t["name"].endswith(" Pro")] or phones
if not ids:
    sys.exit("no iPhone device type for %s; it has: %s" % (rt["identifier"], ", ".join(t["name"] for t in types)))
print(rt["identifier"], ids[-1]["identifier"])
print("simulator: %s on %s" % (ids[-1]["name"], rt["name"]), file=sys.stderr)')
udid=$(xcrun simctl create "$name" "$device" "$runtime")
xcrun simctl boot "$udid"
xcrun simctl bootstatus "$udid" > /dev/null
# Without this XCTest waits ~5 min after every test for a crash report that never comes.
xcrun simctl spawn "$udid" defaults write NSGlobalDomain XCTCrashReportCollectionTimeout -float 5
echo "$udid"
