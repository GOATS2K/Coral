#!/usr/bin/env bash
# Tests check-api-version.sh in a scratch repo with a stand-in oasdiff: the release tag it compares with skips
# pre-release tags (v2.0.0-beta.1), and no release tag means nothing to compare.
set -euo pipefail

script="$(cd "$(dirname "$0")" && pwd)/check-api-version.sh"
repo="$(mktemp -d)"
trap 'rm -rf "$repo"' EXIT
cd "$repo"
git init -q
git config user.email test@example.invalid
git config user.name test
mkdir -p src/server/Coral.Api .github
: > .github/oasdiff-levels.txt
# The stand-in oasdiff finds no change and writes down the spec it compared with.
cat > oasdiff <<STUB
#!/usr/bin/env bash
cat "\$2" > "$repo/compared.txt"
STUB
chmod +x oasdiff
export OASDIFF="$repo/oasdiff"

commit() { echo "$1" > src/server/Coral.Api/openapi.json; echo "$2" > VERSION; git add -A; git commit -qm "$1"; }
fail() { echo "FAIL: $1"; echo "$out"; exit 1; }

commit spec-0 1.0.0
out="$("$script")"
grep -q "No release tag yet" <<< "$out" || fail "no tag"

git tag v1.0.0
commit spec-1 2.0.0
git tag v2.0.0-beta.1
commit spec-2 2.0.0
out="$("$script")"
grep -q "at v1.0.0 " <<< "$out" || fail "compares with v1.0.0, not the pre-release"
[ "$(cat compared.txt)" = spec-0 ] || fail "reads v1.0.0's openapi.json"

git tag v2.0.0
out="$("$script")"
grep -q "at v2.0.0 " <<< "$out" || fail "compares with the release v2.0.0"

git tag -d v1.0.0 v2.0.0 > /dev/null
out="$("$script")"
grep -q "No release tag yet" <<< "$out" || fail "only a pre-release tag"

echo "check-api-version.sh: all tests passed"
