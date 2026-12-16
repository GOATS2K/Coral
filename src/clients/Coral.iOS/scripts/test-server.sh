#!/usr/bin/env bash
# Signs in to a Coral test server without a password (POST /api/auth/local) and prints the lines to run the app and
# the UI tests against it. For kiruna's `coral` service with real music ($KIRUNA_SERVICE_CORAL_URL, see
# .kiruna/README.md): screenshots, and checking how a change looks and behaves. scripts/ci-server.sh is only for
# reproducing CI's smoke tests.
#
#   scripts/test-server.sh [url]        # url defaults to $KIRUNA_SERVICE_CORAL_URL
#
# It prints the lines and does not run them: kiruna-simctl and kiruna-xcodebuild leave the sandbox only when they
# are called alone, never from a script. The access token lasts an hour; run the script again for a new one.
set -euo pipefail

base="${1:-${KIRUNA_SERVICE_CORAL_URL:-}}"
base="${base%/}"
[ -n "$base" ] || { echo "No server. Pass its URL or set KIRUNA_SERVICE_CORAL_URL." >&2; exit 2; }

curl -fsS "$base/api/health" > /dev/null 2>&1 || { echo "Coral is not healthy at $base." >&2; exit 1; }

body=$(mktemp)
trap 'rm -f "$body"' EXIT
status=$(curl -sS -o "$body" -w '%{http_code}' -X POST "$base/api/auth/local" -H 'Content-Type: application/json' \
  -d '{"device":{"name":"iOS tests","type":"Native","os":"iOS"}}')
token=$(python3 -c 'import json,sys
try: print(json.load(open(sys.argv[1])).get("accessToken") or "")
except Exception: print("")' "$body")
if [ "$status" != "200" ] || [ -z "$token" ]; then
  error=$(python3 -c 'import json,sys
try: print(json.load(open(sys.argv[1])).get("error") or "")
except Exception: print("")' "$body")
  error="${error%.}"   # ApiError messages end with a period already
  echo "Sign-in failed: $status${error:+ $error}." >&2
  exit 1
fi

albums=$(curl -fsS "$base/api/albums/all" -H "Authorization: Bearer $token" | python3 -c 'import json,sys; print(len(json.load(sys.stdin)))')
[ "$albums" -gt 0 ] || { echo "The library has no albums." >&2; exit 1; }

echo "Signed in to $base. $albums albums."
echo
echo "Run the app signed in:"
echo "kiruna-simctl --env CORAL_DEBUG_SERVER=$base --env CORAL_DEBUG_TOKEN=$token launch \$KIRUNA_SIMULATOR app.coral.ios"
echo
echo "Run the UI tests with:"
echo "--test-env CORAL_TEST_SERVER=$base --test-env CORAL_TEST_DEBUG_TOKEN=$token --test-env CORAL_TEST_TOKEN=$token --test-env CORAL_TEST_MPV_AO=null"
echo
echo "The token lasts one hour. Run this script again for a new one."
