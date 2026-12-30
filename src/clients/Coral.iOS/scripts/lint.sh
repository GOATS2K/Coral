#!/bin/bash
# Runs SwiftLint with .swiftlint.yml (the code rules it checks: no print or NSLog in the app, no sleep in UI tests,
# a comment on every unsafe concurrency escape). Exit 2: violations. Exit 3: no SwiftLint to run.
# Uses $SWIFTLINT (CI sets it), or the release CI's Lint step names. That one is downloaded on the first run, checked
# by its SHA-256 and kept in build/swiftlint. A swiftlint on PATH is not used: its version can differ from CI's.
set -euo pipefail
cd "$(dirname "$0")/.."

fail() { echo "lint.sh: $1" >&2; exit 3; }

swiftlint=${SWIFTLINT:-}
if [ -z "$swiftlint" ]; then
  # The version is written only in ios.yml, so a new one there is used here too.
  workflow=../../../.github/workflows/ios.yml
  url=$(grep -oE 'https://github\.com/realm/SwiftLint/releases/download/[^ "]+\.zip' "$workflow" || true)
  sha=$(grep -E '[0-9a-f]{64} .*/swiftlint\.zip' "$workflow" | grep -oE '[0-9a-f]{64}' || true)
  # A second match would add a line, which fails these patterns too.
  [[ $url =~ ^[^[:space:]]+$ && $sha =~ ^[0-9a-f]{64}$ ]] ||
    fail "can't read SwiftLint's address and SHA-256 from .github/workflows/ios.yml"

  swiftlint=build/swiftlint/$sha/swiftlint
  if [ ! -x "$swiftlint" ]; then
    mkdir -p build/swiftlint
    tmp=$(mktemp -d build/swiftlint/download.XXXXXX)
    trap 'rm -rf "$tmp"' EXIT
    curl -fsSL --connect-timeout 15 --max-time 120 -o "$tmp/swiftlint.zip" "$url" ||
      fail "can't download SwiftLint. Try again later or set SWIFTLINT."
    echo "$sha  $tmp/swiftlint.zip" | shasum -a 256 -c - > /dev/null 2>&1 ||
      fail "SwiftLint's SHA-256 is wrong. The download was deleted."
    unzip -q "$tmp/swiftlint.zip" swiftlint -d "$tmp" || exit 3
    mkdir -p "$(dirname "$swiftlint")"
    mv -f "$tmp/swiftlint" "$swiftlint"
    rm -rf "$tmp" # exec below skips the trap
  fi
fi
exec "$swiftlint" lint --strict --quiet --no-cache --config .swiftlint.yml "$@"
