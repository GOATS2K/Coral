#!/bin/bash
# Runs SwiftLint with .swiftlint.yml (the code rules it checks: no print or NSLog in the app, no sleep in UI tests,
# a comment on every unsafe concurrency escape). Uses $SWIFTLINT, or swiftlint on PATH.
# CI downloads a pinned release (.github/workflows/ios.yml); locally `brew install swiftlint` or set SWIFTLINT.
set -euo pipefail
cd "$(dirname "$0")/.."
swiftlint=${SWIFTLINT:-$(command -v swiftlint || true)}
[ -n "$swiftlint" ] || { echo "lint.sh: no swiftlint (set SWIFTLINT or put it on PATH)" >&2; exit 2; }
exec "$swiftlint" lint --strict --quiet --no-cache --config .swiftlint.yml "$@"
