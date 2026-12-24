#!/usr/bin/env bash
# Checks that the API change since the last release tag matches the version bump in VERSION (docs/versioning.md):
# a breaking change (oasdiff ERR or WARN) needs a higher major, any other API change a higher major.minor.
# A beta is a release too. Passes when there is no v* tag yet, or the tag has no openapi.json.
# Test: check-api-version.test.sh.
# Needs oasdiff on PATH (or OASDIFF=<path>) and the repo's tags (actions/checkout with fetch-depth: 0).
set -euo pipefail

cd "$(git rev-parse --show-toplevel)"
oasdiff="${OASDIFF:-oasdiff}"
spec=src/server/Coral.Api/openapi.json
levels=.github/oasdiff-levels.txt

# The newest release, betas included. versionsort.suffix puts v2.5.0-beta.3 before v2.5.0, as semver does.
tag="$(git -c versionsort.suffix=- tag -l 'v[0-9]*' --sort=-v:refname | grep -E '^v[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.]+)?$' | head -n 1 || true)"
if [ -z "$tag" ]; then
  echo "No release tag yet: nothing to compare."
  exit 0
fi

base_spec="$(mktemp)"
trap 'rm -f "$base_spec"' EXIT
if ! git show "$tag:$spec" > "$base_spec" 2>/dev/null; then
  echo "$tag has no $spec: nothing to compare."
  exit 0
fi

parse() { # "v1.2.3" or "1.2.3" -> "1 2 3"
  local v="${1#v}"
  v="${v%%[-+]*}"
  [[ "$v" =~ ^([0-9]+)\.([0-9]+)\.([0-9]+)$ ]] || { echo "::error::Not a version: $1" >&2; exit 1; }
  echo "${BASH_REMATCH[1]} ${BASH_REMATCH[2]} ${BASH_REMATCH[3]}"
}
read -r base_major base_minor _ <<< "$(parse "$tag")"
version="$(tr -d '[:space:]' < VERSION)"
read -r major minor _ <<< "$(parse "$version")"

echo "Comparing $spec at $tag with this commit (VERSION $version)."

if ! "$oasdiff" breaking "$base_spec" "$spec" --severity-levels "$levels" --fail-on WARN > /tmp/oasdiff-breaking.txt; then
  cat /tmp/oasdiff-breaking.txt
  if (( major > base_major )); then
    echo "Breaking API changes, and the major version went up: ok."
    exit 0
  fi
  echo "::error::The API has a breaking change since $tag. Raise the major version in VERSION ($((base_major + 1)).0.0)."
  exit 1
fi

if ! "$oasdiff" changelog "$base_spec" "$spec" --severity-levels "$levels" --fail-on INFO > /tmp/oasdiff-changelog.txt; then
  cat /tmp/oasdiff-changelog.txt
  if (( major > base_major || (major == base_major && minor > base_minor) )); then
    echo "API additions, and the minor version went up: ok."
    exit 0
  fi
  echo "::error::The API gained something since $tag. Raise the minor version in VERSION ($base_major.$((base_minor + 1)).0)."
  exit 1
fi

echo "No API change since $tag."
