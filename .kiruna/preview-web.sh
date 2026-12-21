#!/usr/bin/env bash
# kiruna's preview for the web and server areas (.kiruna/areas.yml): the branch's Coral.Web and Coral.Api on a fresh
# copy of the coral-lib test library, on $PORT, until stopped. See .kiruna/README.md, "QA: preview and Install on iPhone".
#
#   PORT=5180 .kiruna/preview-web.sh   # Ctrl-C or SIGTERM stops it, and the API with it
#
# The API is .kiruna/scratch-api.sh (its own free port, a /tmp copy of coral-lib). Coral.Web is a production build
# served by `vite preview`, whose proxy sends /api and /hubs to that API. With KIRUNA=1 the proxy sends the API's own
# origin, so the page signs in without a password whatever host name the browser uses. CORAL_PREVIEW=1 lets Vite
# answer any host name (vite.config.ts).
set -euo pipefail
root="$(git -C "$(dirname "$0")" rev-parse --show-toplevel)"
cd "$root"

if [ -z "${PORT:-}" ]; then
  echo "Set PORT to a free port." >&2
  exit 2
fi
export KIRUNA=1 CORAL_PREVIEW=1

bash .kiruna/setup-web.sh

echo "Building Coral.Web."
(cd src/clients/Coral.Web && bun run build)

echo "Starting Coral.Api."
out=$(.kiruna/scratch-api.sh)
url=$(sed -n 's/^Coral: //p' <<< "$out")
pid=$(sed -n 's/^PID: //p' <<< "$out")

web=""
stop() {
  trap - EXIT INT TERM
  echo "Stopping the preview."
  [ -n "$web" ] && kill "$web" 2>/dev/null || true
  "$root/.kiruna/scratch-api.sh" stop "$pid" > /dev/null
}
trap stop EXIT
trap 'exit 0' INT TERM

echo "Coral preview on port $PORT."
cd src/clients/Coral.Web
CORAL_API="$url" bunx vite preview --host 0.0.0.0 --port "$PORT" --strictPort &
web=$!
wait "$web"
