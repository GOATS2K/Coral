#!/usr/bin/env bash
# Fills in key, BPM, mood, valence and energy in a machine's coral-lib test data: starts main's server on a copy of
# data/, asks it to analyse every album again, waits until it is idle, then swaps the copy in (the old data/ is kept
# as data.bak-<date>).
#
#   analyse-test-data.sh <coral-lib folder> [port]
set -euo pipefail
export MSYS_NO_PATHCONV=1
PY=$(command -v python3 || command -v python)

LIB="${1:?coral-lib folder}"
PORT="${2:-5097}"
BASE="http://127.0.0.1:$PORT"
STAMP=$(date +%Y%m%d-%H%M%S)
WORK="$LIB/data.new-$STAMP"
NAME="coral-analyse-$STAMP"

[ -d "$LIB/data" ] && [ -d "$LIB/music" ] && [ -d "$LIB/config" ] || { echo "$LIB is not a coral-lib folder." >&2; exit 1; }

cp -a "$LIB/data" "$WORK"
CONF="$LIB/config.run-$STAMP"
mkdir -p "$CONF"
cp -a "$LIB/config/." "$CONF/"

docker pull -q ghcr.io/goats2k/coral:latest
docker run --rm -d --name "$NAME" -p "127.0.0.1:$PORT:5000" \
  -v "$LIB/music:/music:ro" -v "$CONF:/config" -v "$WORK:/data" \
  ghcr.io/goats2k/coral:latest > /dev/null
trap 'docker stop "$NAME" > /dev/null 2>&1 || true' EXIT

for _ in $(seq 1 60); do curl -fsS "$BASE/api/health" > /dev/null 2>&1 && break; sleep 5; done
TOKEN=$(curl -fsS -X POST "$BASE/api/auth/local" -H 'Content-Type: application/json' \
  -d '{"device":{"name":"test data","type":"Native","os":"Linux"}}' | "$PY" -c 'import json,sys; print(json.load(sys.stdin)["accessToken"])')
AUTH=(-H "Authorization: Bearer $TOKEN")

curl -fsS "$BASE/api/albums/all" "${AUTH[@]}" | "$PY" -c 'import json,sys; [print(a["id"]) for a in json.load(sys.stdin)]' | tr -d '\r' |
  while read -r id; do curl -fsS -X POST "$BASE/api/albums/$id/analyse" "${AUTH[@]}" > /dev/null; done
echo "Queued every album."

sleep 10
while :; do
  status=$(curl -fsS "$BASE/api/sound-analysis" "${AUTH[@]}")
  echo "$(date +%H:%M:%S) $status"
  echo "$status" | grep -q '"analysing":false' && break
  sleep 30
done

curl -fsS "$BASE/api/albums/all" "${AUTH[@]}" | "$PY" -c 'import json,sys; print(json.load(sys.stdin)[0]["id"])' | tr -d '\r' |
  xargs -I{} curl -fsS "$BASE/api/albums/{}" "${AUTH[@]}" | "$PY" -c '
import json,sys
for t in json.load(sys.stdin)["tracks"][:3]: print(t["title"], t.get("key"), t.get("bpm"), t.get("mood"), t.get("valence"), t.get("energy"))'

docker stop "$NAME" > /dev/null
trap - EXIT
mv "$LIB/data" "$LIB/data.bak-$STAMP"
mv "$WORK" "$LIB/data"
rm -rf "$CONF"
echo "Done. The old data is in $LIB/data.bak-$STAMP."
