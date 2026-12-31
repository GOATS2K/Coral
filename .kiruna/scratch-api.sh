#!/usr/bin/env bash
# Starts this branch's Coral.Api on a fresh copy of the machine's coral-lib test data (real FLAC albums with covers,
# embeddings, key, BPM and mood) and prints its URL, a token, the PID and the stop command. See .kiruna/README.md.
#
#   .kiruna/scratch-api.sh             # start
#   .kiruna/scratch-api.sh stop <pid>  # stop it and remove its data folder
#
# The test data: in a box, the server, web, desktop and ios areas mount it (.kiruna/areas.yml): music read-only at
# /music, config and data at /coral-lib/config and /coral-lib/data. On the Mac, kiruna gives the real folders in
# KIRUNA_DATA_<mount path> variables (KIRUNA_DATA_MUSIC, ...). Without either, CORAL_LIB=<folder with music/,
# config/ and data/>, for a run by hand.
# In a host run on the Mac it takes its port from KIRUNA_PORTS (47800-47809). There each command has its own sandbox,
# which may not signal a server from an earlier command: run `kiruna-stop <pid>` alone first, then stop.
# Each start copies config.json and data/ into its own folder, so a run may change them and old sign-ins never work.
set -euo pipefail
self="$(cd "$(dirname "$0")" && pwd -P)/$(basename "$0")"
cd "$(git -C "$(dirname "$0")" rev-parse --show-toplevel)"

tmp="${TMPDIR:-/tmp}"

if [ "${1:-}" = stop ]; then
  pid="${2:?Usage: .kiruna/scratch-api.sh stop <pid>}"
  if [[ "$(LC_ALL=C kill -0 "$pid" 2>&1)" == *"not permitted"* ]]; then
    echo "The sandbox does not let this command stop $pid. Run \`kiruna-stop $pid\` alone, then this command again." >&2
    exit 1
  fi
  run=$(cat "$tmp/coral-scratch-$pid.dir" 2>/dev/null || true)
  # The server runs in its own process group, so this stops `dotnet run` and the Coral.Api it started.
  kill -- "-$pid" 2>/dev/null || kill "$pid" 2>/dev/null || true
  for _ in $(seq 100); do kill -0 "$pid" 2>/dev/null || break; sleep 0.1; done
  kill -0 "$pid" 2>/dev/null && kill -9 -- "-$pid" 2>/dev/null || true
  [ -n "$run" ] && [ -d "$run" ] && rm -rf "$run"
  rm -f "$tmp/coral-scratch-$pid.dir"
  echo "Stopped $pid."
  exit 0
fi

# kiruna's variable (dataVar in kiruna: KIRUNA_DATA_ and the mount path), else the mount path in a box, else CORAL_LIB.
lib_folder() { # <mount path> <variable> <folder under CORAL_LIB>
  if [ -n "${!2:-}" ]; then echo "${!2}"
  elif [ -e "$1" ] || [ -z "${CORAL_LIB:-}" ]; then echo "$1"
  else echo "${CORAL_LIB%/}/$3"; fi
}
music=$(lib_folder /music KIRUNA_DATA_MUSIC music)
config=$(lib_folder /coral-lib/config KIRUNA_DATA_CORAL_LIB_CONFIG config)
data=$(lib_folder /coral-lib/data KIRUNA_DATA_CORAL_LIB_DATA data)
if [ ! -d "$music" ] || [ ! -f "$config/config.json" ] || [ ! -f "$data/coral.db" ]; then
  echo "No test library. This area has no coral-lib, or the machine has none." >&2
  echo "Looked for $music, $config/config.json and $data/coral.db. Set CORAL_LIB to its folder." >&2
  exit 2
fi
music=$(cd "$music" && pwd -P)

# A free port of the run's own (KIRUNA_PORTS, first-last), else any free port.
port=$(python3 -I - "${KIRUNA_PORTS:-}" <<'EOF'
import socket, sys
first, _, last = sys.argv[1].partition("-")
ports = range(int(first), int(last or first) + 1) if first else iter(int, 1)  # endless 0: the system picks one
for port in ports:
    with socket.socket() as s:
        try:
            s.bind(("127.0.0.1", port))
        except OSError:
            continue
        port = s.getsockname()[1]
    if port != 5031:
        print(port)
        break
else:
    sys.exit(f"No free port in KIRUNA_PORTS ({sys.argv[1]}).")
EOF
)

run=$(mktemp -d "$tmp/coral-scratch.XXXXXX")
run=$(cd "$run" && pwd -P)
# Without the old sign-in keys, cookies from an earlier start are not valid here.
cp -a "$data/." "$run/"
rm -rf "$run/DataProtection-Keys"
cp "$config/config.json" "$run/config.json"

# coral.db keeps full paths: music under the folder the library was registered at (/music), artwork under the data
# folder (Paths.Data in config.json, /data). Coral scans on start, so they must match this copy.
python3 -I - "$run" "$music" <<'EOF'
import base64, json, os, sqlite3, sys
run, music = sys.argv[1], sys.argv[2]
path = os.path.join(run, "config.json")
config = json.load(open(path))
old_data = config["Paths"]["Data"].rstrip("/")
config["Paths"]["Data"] = run
config.setdefault("Jwt", {})["Secret"] = base64.b64encode(os.urandom(32)).decode()
with open(path, "w") as f:
    json.dump(config, f, indent=2)
os.chmod(path, 0o600)

db = sqlite3.connect(os.path.join(run, "coral.db"))
libraries = [row[0].rstrip("/") for row in db.execute("SELECT LibraryPath FROM MusicLibraries")]
if len(libraries) != 1:
    sys.exit(f"coral-lib must have one music library. It has {len(libraries)}.")
moves = [(libraries[0], music), (old_data, run)]
for table, in db.execute("SELECT name FROM sqlite_master WHERE type = 'table'").fetchall():
    for column in db.execute(f'PRAGMA table_info("{table}")').fetchall():
        if column[2].upper() != "TEXT":
            continue
        name = column[1]
        for old, new in moves:
            if old == new:
                continue
            # A path column, and paths inside JSON (Artworks.Paths).
            db.execute(f'UPDATE "{table}" SET "{name}" = ? || substr("{name}", ?) WHERE "{name}" = ? OR "{name}" LIKE ? ESCAPE \'\\\'',
                       (new, len(old) + 1, old, old.replace("\\", "\\\\").replace("%", "\\%").replace("_", "\\_") + "/%"))
            db.execute(f'UPDATE "{table}" SET "{name}" = replace("{name}", ?, ?) WHERE instr("{name}", ?) > 0',
                       (f'"{old}/', f'"{new}/', f'"{old}/'))
db.commit()
EOF

url="http://127.0.0.1:$port"

# Job control gives the server its own process group, so stop can end dotnet run and its child together.
set -m
ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS="$url" CORAL_Paths__Data="$run" CORAL_Auth__AllowHttpCookies=true \
  nohup dotnet run --project src/server/Coral.Api --no-launch-profile \
  -p:SkipFrontendBuild=true > "$run/api.log" 2>&1 < /dev/null &
pid=$!
set +m
echo "$run" > "$tmp/coral-scratch-$pid.dir"
echo "Starting Coral.Api ($pid) on $url. The first build takes a few minutes. Log: $run/api.log" >&2

fail() {
  echo "$1" >&2
  tail -n 40 "$run/api.log" >&2 || true
  "$self" stop "$pid" > /dev/null
  exit 1
}
deadline=$((SECONDS + 600))
until curl -fsS -o /dev/null "$url/api/health" 2>/dev/null; do
  kill -0 "$pid" 2>/dev/null || fail "Coral.Api stopped. The end of its log:"
  [ "$SECONDS" -lt "$deadline" ] || fail "Coral.Api did not get healthy in 10 minutes. The end of its log:"
  sleep 1
done

response=$(curl -sS -X POST "$url/api/auth/local" -H 'Content-Type: application/json' \
  -d '{"device":{"name":"scratch-api","type":"Native","os":"Linux"}}')
token=$(python3 -I -c 'import json,sys
try: print(json.loads(sys.argv[1]).get("accessToken") or "")
except Exception: print("")' "$response")
[ -n "$token" ] || fail "Sign-in failed: $response"

stop=".kiruna/scratch-api.sh stop $pid"
[ -z "${KIRUNA_PORTS:-}" ] || stop="kiruna-stop $pid (alone), then $stop"

cat <<EOF
Coral: $url
Token: $token
PID: $pid
Data: $run
Log: $run/api.log
Web: cd src/clients/Coral.Web && CORAL_API=$url bun dev
Check: bun .kiruna/check-coral-service.ts $url
Desktop: KIRUNA_SERVICE_CORAL_URL=$url for RealServer.SignIn() in the view tests
iOS: src/clients/Coral.iOS/scripts/test-server.sh $url
Stop: $stop
EOF
