#!/usr/bin/env bash
# Starts a throwaway Coral API for the iOS UI tests: a generated three-track library (sine tones, no real
# music), the test account and a finished scan. Used by .github/workflows/ios.yml; also runs locally.
#
#   scripts/ci-server.sh <work dir> <port> <password>
#
# Coral.Api must already be built (dotnet build src/server/Coral.Api -p:SkipSwaggerGen=true ...). Set CORAL_API_DLL to run a
# build from elsewhere (locally: a scratch output dir, so servers running from the repo's bin aren't disturbed).
# Prints the server's PID last; the server keeps running after the script exits.
# Locally, never point it at port 5031 (the real server) and never at a real data dir.
set -euo pipefail

work="$1"; port="$2"; password="$3"
repo="$(cd "$(dirname "$0")/../../../.." && pwd)"
base="http://127.0.0.1:$port"
music="$work/music/Coral Test Artist/CI Fixture Album"
mkdir -p "$music" "$work/data"

# Three tagged FLAC tones, 20 s each.
n=1
for title in "First Tone" "Second Tone" "Third Tone"; do
  ffmpeg -loglevel error -y -f lavfi -i "sine=frequency=$((220 * n)):duration=20" -ac 2 -ar 44100 \
    -metadata title="$title" -metadata artist="Coral Test Artist" -metadata album_artist="Coral Test Artist" \
    -metadata album="CI Fixture Album" -metadata track="$n/3" -metadata date="2026" -metadata genre="Test" \
    "$music/0$n $title.flac"
  n=$((n + 1))
done

if [ -n "${CORAL_API_DLL:-}" ]; then
  cd "$(dirname "$CORAL_API_DLL")"   # appsettings.json sits next to the DLL
  api=(dotnet "$CORAL_API_DLL")
else
  api=(dotnet run --no-build --no-launch-profile --project "$repo/src/server/Coral.Api")
fi
CORAL_Paths__Data="$work/data" \
CORAL_ScheduledTasks__ScanOnStartup=false \
CORAL_ScheduledTasks__LibraryScanIntervalMinutes=10080 \
CORAL_Inference__MaxConcurrentInstances=1 \
ASPNETCORE_ENVIRONMENT=Development \
ASPNETCORE_URLS="$base" \
  nohup "${api[@]}" > "$work/api.log" 2>&1 &
pid=$!

for _ in $(seq 1 120); do
  curl -fsS "$base/api/health" > /dev/null 2>&1 && break
  kill -0 "$pid" 2> /dev/null || { cat "$work/api.log"; echo "the API exited" >&2; exit 1; }
  sleep 1
done
curl -fsS "$base/api/health" > /dev/null || { tail -50 "$work/api.log"; echo "the API never got healthy" >&2; exit 1; }

# The first user needs no auth; the native client gets its token in the body.
token=$(curl -fsS -X POST "$base/api/auth/register" -H 'Content-Type: application/json' \
  -d "{\"username\":\"tester\",\"password\":\"$password\",\"device\":{\"name\":\"CI\",\"type\":\"Native\",\"os\":\"MacOS\"}}" |
  python3 -c 'import json,sys; print(json.load(sys.stdin)["accessToken"])')

# Registering the library queues its first scan.
curl -fsS -X POST -G "$base/api/onboarding/register" --data-urlencode "path=$work/music" \
  -H "Authorization: Bearer $token" > /dev/null

for _ in $(seq 1 120); do
  count=$(curl -fsS "$base/api/albums/all" -H "Authorization: Bearer $token" |
    python3 -c 'import json,sys; print(sum(1 for a in json.load(sys.stdin) if a["name"] == "CI Fixture Album"))')
  [ "$count" = "1" ] && break
  sleep 1
done
[ "$count" = "1" ] || { tail -50 "$work/api.log"; echo "the fixture album never appeared" >&2; exit 1; }

# The album shows before the scan ends; wait for it to end, so the first test doesn't race it.
for _ in $(seq 1 120); do
  active=$(curl -fsS "$base/api/scan/active" -H "Authorization: Bearer $token" | python3 -c 'import json,sys; print(len(json.load(sys.stdin)))')
  [ "$active" = "0" ] && break
  sleep 1
done
[ "$active" = "0" ] || { tail -50 "$work/api.log"; echo "the first scan never finished" >&2; exit 1; }

# Warm up what the first UI test asks for (sign-in, the library, search, the album), so it doesn't meet a
# cold server: the first of each request is much slower than the rest.
auth=(-H "Authorization: Bearer $token")
curl -fsS -X POST "$base/api/auth/login" -H 'Content-Type: application/json' \
  -d "{\"username\":\"tester\",\"password\":\"$password\",\"device\":{\"name\":\"CI warm-up\",\"type\":\"Native\",\"os\":\"MacOS\"}}" > /dev/null
curl -fsS "${auth[@]}" "$base/api/artists?limit=100000" > /dev/null
album=$(curl -fsS -G "${auth[@]}" "$base/api/search" --data-urlencode "query=CI Fixture Album" --data-urlencode "limit=20" |
  python3 -c 'import json,sys; print(next(a["id"] for a in json.load(sys.stdin)["data"]["albums"] if a["name"] == "CI Fixture Album"))') ||
  { tail -50 "$work/api.log"; echo "search doesn't find the fixture album" >&2; exit 1; }
curl -fsS "${auth[@]}" "$base/api/albums/$album" > /dev/null
echo "$pid"
