#!/usr/bin/env bash
# Starts a throwaway Coral API for the iOS UI tests: a generated library of sine tones (no real music), the test
# account, a finished scan and finished sound analysis, so track radio works. Used by .github/workflows/ios.yml;
# also runs locally. Albums: CI Fixture Album (First, Second, Third Tone), CI Radio Album B and C (similar tones),
# CI Short Album (Short Tone, too short to analyse, so its radio is a 404), plus Summer Sampler (a compilation),
# Glass Hours (untagged discs) and Long Night for the library and offline tests, and three releases that credit Coral
# Test Artist as a guest, a remixer and on a compilation, so its Discography has every section. The radio tests' track
# names are written to <work dir>/fixture.env.
#
#   scripts/ci-server.sh <work dir> <port> <password>
#
# Coral.Api must already be built (dotnet build src/server/Coral.Api -p:SkipFrontendBuild=true;
# CI adds -p:SkipSwaggerGen=true, which only makes the build faster). Set CORAL_API_DLL to run a
# build from elsewhere (locally: a scratch output dir, so servers running from the repo's bin aren't disturbed).
# Prints the server's PID last; the server keeps running after the script exits.
# Locally, never point it at port 5031 (the real server) and never at a real data dir.
set -euo pipefail

work="$1"; port="$2"; password="$3"
repo="$(cd "$(dirname "$0")/../../../.." && pwd)"
base="http://127.0.0.1:$port"
mkdir -p "$work/music" "$work/data"

# tone <album> <track>/<total> <title> <frequency> <seconds>: one tagged FLAC sine tone.
tone() {
  local dir="$work/music/Coral Test Artist/$1" n="${2%/*}"
  mkdir -p "$dir"
  ffmpeg -loglevel error -y -f lavfi -i "sine=frequency=$4:duration=$5" -ac 2 -ar 44100 \
    -metadata title="$3" -metadata artist="Coral Test Artist" -metadata album_artist="Coral Test Artist" \
    -metadata album="$1" -metadata track="$2" -metadata date="2026" -metadata genre="Test" \
    "$dir/0$n $3.flac"
}
# 70 s: the embedding worker skips tracks under 60 s. Radio leaves out the seed's own album, so two more albums
# of nearby tones give the fixture's tracks similar tracks elsewhere: six, so More like this makes Now playing long
# enough to scroll its cover away, also with one track left in Up next.
tone "CI Fixture Album" 1/3 "First Tone" 220 70
tone "CI Fixture Album" 2/3 "Second Tone" 440 70
tone "CI Fixture Album" 3/3 "Third Tone" 660 70
tone "CI Radio Album B" 1/2 "Fourth Tone" 230 70
tone "CI Radio Album B" 2/2 "Fifth Tone" 450 70
tone "CI Radio Album C" 1/4 "Sixth Tone" 240 70
tone "CI Radio Album C" 2/4 "Seventh Tone" 670 70
tone "CI Radio Album C" 3/4 "Eighth Tone" 250 70
tone "CI Radio Album C" 4/4 "Ninth Tone" 460 70
# Under 60 s: never analysed, so its radio is a 404.
tone "CI Short Album" 1/1 "Short Tone" 330 20

# clip <folder> <file> <frequency> <seconds> <tag=value>...: a short FLAC sine tone with only the given tags.
clip() {
  local dir="$work/music/$1" file="$2" freq="$3" secs="$4"; shift 4
  local tags=()
  for t in "$@"; do tags+=(-metadata "$t"); done
  mkdir -p "$dir"
  ffmpeg -loglevel error -y -f lavfi -i "sine=frequency=$freq:duration=$secs" -ac 2 -ar 44100 "${tags[@]}" "$dir/$file.flac"
}
# Summer Sampler: a compilation (COMPILATION=1, no album artist tag), so it's by Various Artists. Juno Park is
# credited on one track only. Six 4-second tracks: the album reads "2022 · 6 tracks · 24 sec".
n=0
for artist in "Juno Park" "Mara Vey" "Tide Lines" "Otto Brand" "Pale Sun" "Kit Harlow"; do
  n=$((n + 1))
  clip "Summer Sampler" "0$n Summer $n" $((300 + n * 20)) 4 title="Summer $n" artist="$artist" \
    album="Summer Sampler" compilation=1 track="$n/6" date=2022 genre=Test
done
# Glass Hours by Charli Brix: "Glass 3" is on disc 1 and the other tracks have no disc tag (disc 0), which the
# app shows as one disc.
for n in 1 2 3 4; do
  disc=(); [ "$n" = 3 ] && disc=(disc=1)
  clip "Glass Hours" "0$n Glass $n" $((500 + n * 20)) 4 title="Glass $n" artist="Charli Brix" \
    album_artist="Charli Brix" album="Glass Hours" track="$n/4" date=2023 genre=Test ${disc[@]+"${disc[@]}"}
done
# Long Night: an album the offline tests never download.
clip "Long Night" "01 Long Night" 700 4 title="Long Night" artist="Coral Test Artist" \
  album_artist="Coral Test Artist" album="Long Night" track=1/1 date=2024 genre=Test
# Coral Test Artist on other artists' releases: Featured in, Remixer in and Appears in on its Discography.
clip "Slow Tide" "01 Slow Tide" 720 4 title="Slow Tide" artist="Akemi Fox feat. Coral Test Artist" \
  album_artist="Akemi Fox" album="Slow Tide" track=1/1 date=2021 genre=Test
clip "Copper Wire" "01 Copper Wire" 740 4 title="Copper Wire (Coral Test Artist Remix)" artist="Nia Sol" \
  album_artist="Nia Sol" album="Copper Wire" track=1/1 date=2020 genre=Test
clip "Dockside" "01 Pier" 760 4 title="Pier" artist="Coral Test Artist" \
  album="Dockside" compilation=1 track=1/2 date=2019 genre=Test
clip "Dockside" "02 Crane" 780 4 title="Crane" artist="Theo Lund" \
  album="Dockside" compilation=1 track=2/2 date=2019 genre=Test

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

# The album shows before the scan ends; wait for it to end, so the first test doesn't race it. The scan ends when
# its tracks are analysed, which waits for the models. A cold model cache first downloads all six from Coral's CDN,
# so allow 5 minutes.
for _ in $(seq 1 300); do
  active=$(curl -fsS "$base/api/scan/active" -H "Authorization: Bearer $token" | python3 -c 'import json,sys; print(len(json.load(sys.stdin)))')
  [ "$active" = "0" ] && break
  sleep 1
done
[ "$active" = "0" ] || { tail -50 "$work/api.log"; echo "the first scan never finished" >&2; exit 1; }

# Sound analysis runs after the scan (the first start also downloads the model from cdn.nectarine.sh). Wait until
# First Tone's radio has more than the seed, so the radio test doesn't race it.
auth=(-H "Authorization: Bearer $token")
track=$(curl -fsS -G "${auth[@]}" "$base/api/search" --data-urlencode "query=First Tone" --data-urlencode "limit=20" |
  python3 -c 'import json,sys; print(next(t["id"] for t in json.load(sys.stdin)["data"]["tracks"] if t["title"] == "First Tone"))') ||
  { tail -50 "$work/api.log"; echo "search doesn't find First Tone" >&2; exit 1; }
radio=0
for _ in $(seq 1 300); do
  radio=$(curl -sS "${auth[@]}" "$base/api/tracks/$track/radio" |
    python3 -c 'import json,sys; d=json.load(sys.stdin); print(len(d) if isinstance(d, list) else 0)' 2> /dev/null) || radio=0
  [ "$radio" -gt 1 ] && break
  sleep 1
done
[ "$radio" -gt 1 ] || { tail -50 "$work/api.log"; echo "First Tone never got a radio" >&2; exit 1; }
# For the radio UI tests: a track with a radio, and one with none.
printf 'CORAL_TEST_RADIO_TRACK=First Tone\nCORAL_TEST_RADIO_NONE=Short Tone\n' > "$work/fixture.env"

# Warm up what the first UI test asks for (sign-in, the library, search, the album), so it doesn't meet a
# cold server: the first of each request is much slower than the rest.
curl -fsS -X POST "$base/api/auth/login" -H 'Content-Type: application/json' \
  -d "{\"username\":\"tester\",\"password\":\"$password\",\"device\":{\"name\":\"CI warm-up\",\"type\":\"Native\",\"os\":\"MacOS\"}}" > /dev/null
curl -fsS "${auth[@]}" "$base/api/artists?limit=100000" > /dev/null
album=$(curl -fsS -G "${auth[@]}" "$base/api/search" --data-urlencode "query=CI Fixture Album" --data-urlencode "limit=20" |
  python3 -c 'import json,sys; print(next(a["id"] for a in json.load(sys.stdin)["data"]["albums"] if a["name"] == "CI Fixture Album"))') ||
  { tail -50 "$work/api.log"; echo "search doesn't find the fixture album" >&2; exit 1; }
curl -fsS "${auth[@]}" "$base/api/albums/$album" > /dev/null
echo "$pid"
