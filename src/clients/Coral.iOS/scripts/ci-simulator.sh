#!/usr/bin/env bash
# Creates and boots a fresh iPhone simulator on the newest iOS runtime, ready for UI tests. Prints its UDID.
#   scripts/ci-simulator.sh [name]             boots and waits, then prints the UDID
#   scripts/ci-simulator.sh <name> <dir>       prints the UDID right after creating the simulator and boots it in the
#                                              background: <dir>/boot.log, then <dir>/done (boot seconds) or <dir>/failed
#   scripts/ci-simulator.sh --wait <dir> [s]   waits up to s seconds (default 900) for that boot; prints the log and
#                                              fails if it failed
# Timings go to stderr as ::notice:: lines (GitHub shows them as annotations; elsewhere they're plain log lines).
set -euo pipefail

if [ "${1:-}" = "--wait" ]; then
  dir="$2"; limit="${3:-900}"; start=$SECONDS
  until [ -e "$dir/done" ] || [ -e "$dir/failed" ]; do
    if [ $((SECONDS - start)) -ge "$limit" ]; then
      cat "$dir/boot.log" >&2 || true
      echo "::error::Simulator not booted after $limit s" >&2
      exit 1
    fi
    sleep 1
  done
  if [ -e "$dir/failed" ]; then
    cat "$dir/boot.log" >&2 || true
    echo "::error::Simulator did not boot" >&2
    exit 1
  fi
  echo "::notice::Simulator: create $(cat "$dir/created") s, boot $(cat "$dir/done") s, waited $((SECONDS - start)) s" >&2
  exit 0
fi

name="${1:-Coral CI}"
dir="${2:-}"
t0=$SECONDS
read -r runtime device < <(xcrun simctl list -j runtimes devicetypes | python3 -c '
import json, os, sys
import re
d = json.load(sys.stdin)
# Only general runtimes: Xcode also ships device-only ones (iOS-27-2-iPhone19-4 runs just the iPhone Duo), with the
# same version, so "newest" picked either one depending on the machine.
general = re.compile(r"^com\.apple\.CoreSimulator\.SimRuntime\.iOS-[0-9-]+$")
rt = max((r for r in d["runtimes"] if r["platform"] == "iOS" and r["isAvailable"] and general.match(r["identifier"])),
         key=lambda r: [int(x) for x in r["version"].split(".")])
types = rt.get("supportedDeviceTypes") or d["devicetypes"]
gen = lambda t: [int(n) for n in re.findall(r"\d+", t["name"])] or [0]
# Newest last: the list is not in model order (iPhone 11 Pro can come after iPhone 17 Pro).
phones = sorted((t for t in types if t["name"].startswith("iPhone")), key=gen)
# Every machine tests the same phone, so a layout that fails on one fails on all: CORAL_CI_IPHONE (default iPhone 18
# Pro). Without it, the newest iPhone Pro, else the newest iPhone, with a warning.
want = os.environ.get("CORAL_CI_IPHONE") or "iPhone 18 Pro"
ids = [t for t in phones if t["name"] == want]
if not ids:
    ids = [t for t in phones if t["name"].endswith(" Pro")] or phones
    if ids: print("::warning::%s is not in %s; using %s" % (want, rt["name"], ids[-1]["name"]), file=sys.stderr)
if not ids:
    sys.exit("no iPhone device type for %s; it has: %s" % (rt["identifier"], ", ".join(t["name"] for t in types)))
print(rt["identifier"], ids[-1]["identifier"])
print("simulator: %s on %s" % (ids[-1]["name"], rt["name"]), file=sys.stderr)')
udid=$(xcrun simctl create "$name" "$device" "$runtime")
created=$((SECONDS - t0))

boot() {
  # Explicit returns: set -e doesn't apply inside an if condition, where the background boot runs this.
  local t=$SECONDS
  xcrun simctl boot "$udid" || return 1
  xcrun simctl bootstatus "$udid" > /dev/null || return 1
  # Without this XCTest waits ~5 min after every test for a crash report that never comes.
  xcrun simctl spawn "$udid" defaults write NSGlobalDomain XCTCrashReportCollectionTimeout -float 5 || return 1
  echo $((SECONDS - t))
}

if [ -z "$dir" ]; then
  booted=$(boot)
  echo "::notice::Simulator: create $created s, boot $booted s" >&2
else
  mkdir -p "$dir"
  rm -f "$dir/done" "$dir/failed"
  echo "$created" > "$dir/created"
  # Ignores hangups (as nohup does) and has its own stdout: the step that runs this ends while the boot goes on,
  # and the caller's $(...) must not wait for it.
  (
    trap '' HUP
    if secs=$(boot); then echo "$secs" > "$dir/done.tmp" && mv "$dir/done.tmp" "$dir/done"
    else touch "$dir/failed"; fi
  ) > "$dir/boot.log" 2>&1 < /dev/null &
fi
echo "$udid"
