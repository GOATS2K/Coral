#!/usr/bin/env bash
# Tests check-api-version.sh in a scratch repo with a stand-in oasdiff: it compares with the newest release tag in
# semver order, betas included (v2.0.0-beta.1 before v2.0.0), an API addition needs one minor bump per release, and no
# tag means nothing to compare.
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
# The stand-in oasdiff writes down the spec it compared with. It finds no change, or an addition with ADDITION=1.
cat > oasdiff <<STUB
#!/usr/bin/env bash
cat "\$2" > "$repo/compared.txt"
[ "\$1" = breaking ] || [ -z "\${ADDITION:-}" ]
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
grep -q "at v2.0.0-beta.1 " <<< "$out" || fail "a beta is newer than the release before it"
[ "$(cat compared.txt)" = spec-1 ] || fail "reads the beta's openapi.json"

git tag v2.0.0-beta.10
git tag v2.0.0-beta.9
out="$("$script")"
grep -q "at v2.0.0-beta.10 " <<< "$out" || fail "beta 10 is newer than beta 9"

git tag v2.0.0
out="$("$script")"
grep -q "at v2.0.0 " <<< "$out" || fail "the release v2.0.0 is newer than its betas"

if out="$(ADDITION=1 "$script")"; then fail "the first addition after a release needs a higher minor"; fi
grep -q "2.1.0" <<< "$out" || fail "names the next version"
commit spec-3 2.1.0
out="$(ADDITION=1 "$script")" || fail "the first addition raises the minor"
commit spec-4 2.1.0
out="$(ADDITION=1 "$script")" || fail "the next addition keeps it"

echo "check-api-version.sh: all tests passed"
