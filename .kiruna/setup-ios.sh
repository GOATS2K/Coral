#!/usr/bin/env bash
# kiruna setup for the ios area (host runner, sandboxed to the task folder): generates the gitignored
# Coral.xcodeproj. Swift packages are left to kiruna-xcodebuild, which owns the package folders.
set -euo pipefail
cd "$(git rev-parse --show-toplevel)"

# The runner's PATH may not include Homebrew.
export PATH="$PATH:/opt/homebrew/bin:/usr/local/bin"
if ! command -v xcodegen >/dev/null; then
  echo "xcodegen not found: install it on this Mac with: brew install xcodegen" >&2
  exit 1
fi

echo "xcodegen generate (src/clients/Coral.iOS)"
(cd src/clients/Coral.iOS && xcodegen generate)
