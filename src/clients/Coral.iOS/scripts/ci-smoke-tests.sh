#!/bin/bash
# Prints the UI smoke tests a change needs, one Class/test per line, from the files changed between two commits.
# Usage: ci-smoke-tests.sh <base sha> <head sha> <all smoke tests...>
#
# - The screens, the app model, resources, the UI tests, the project, the CI scripts, the server and this
#   workflow: every smoke test.
# - Coral/Player (playback and downloads): the download tests only.
# - Anything else (logging, API client, widgets, intents, unit tests, docs): no UI tests. The build and the unit
#   tests still run.
# With no base (a manual run, a new branch) or a base git can't fetch, every smoke test runs.
set -uo pipefail

base=$1 head=$2
shift 2
all=("$@")
downloads=(DownloadsUITests/testDownloadAlbum DownloadsUITests/testDownloadedOnlyFilter)

print() { printf '%s\n' "$@"; exit 0; }

if [ -z "$base" ] || [ "$base" = 0000000000000000000000000000000000000000 ]; then
  echo "no base commit: every smoke test" >&2
  print "${all[@]}"
fi
if ! git cat-file -e "$base^{commit}" 2> /dev/null && ! git fetch -q --depth=1 origin "$base"; then
  echo "can't fetch $base: every smoke test" >&2
  print "${all[@]}"
fi
if ! changed=$(git diff --name-only "$base" "$head"); then
  echo "can't diff $base..$head: every smoke test" >&2
  print "${all[@]}"
fi

ios=src/clients/Coral.iOS
player=0
while IFS= read -r file; do
  case $file in
    $ios/Coral/UI/* | $ios/Coral/App/* | $ios/Coral/Resources/* | $ios/CoralUITests/* | $ios/project.yml | \
    $ios/scripts/ci-* | src/server/* | src/lib/* | src/plugins/* | .github/workflows/ios.yml)
      echo "$file: every smoke test" >&2
      print "${all[@]}" ;;
    $ios/Coral/Player/*)
      player=1 ;;
  esac
done <<< "$changed"

if [ $player = 1 ]; then
  echo "Coral/Player changed: the download tests" >&2
  print "${downloads[@]}"
fi
echo "no screen, player or server change: no UI tests" >&2
