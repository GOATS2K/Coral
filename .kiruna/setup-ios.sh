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
# xcodegen writes the project through macOS's per-user temp folder (NSTemporaryDirectory, /var/folders/…/T,
# which ignores TMPDIR). The setup sandbox may not allow that folder; the agent's session does, so a failed
# generate here is not fatal: the agent runs this script (or xcodegen) again before building. The old project is
# removed first, so a failed generate leaves none and a build fails loudly instead of using a stale one.
rm -rf src/clients/Coral.iOS/Coral.xcodeproj
if ! (cd src/clients/Coral.iOS && xcodegen generate); then
  echo "xcodegen could not write the project here (setup sandbox); there is no Coral.xcodeproj now." >&2
  echo "Run .kiruna/setup-ios.sh in the session before building." >&2
fi
