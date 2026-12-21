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

# Everything this preview starts lives under its own TMPDIR: scratch-api.sh makes its data copy there, so stop() finds
# the API by that folder (scratch-api.sh's /tmp/coral-scratch-<pid>.dir), also when the preview is stopped while
# the API is still building or starting.
tmp=$(cd "$(mktemp -d /tmp/coral-preview.XXXXXX)" && pwd -P) # pwd -P: /tmp is /private/tmp on a Mac
starter="" web=""
stop() {
  trap - EXIT INT TERM
  echo "Stopping the preview."
  for child in $starter $web; do kill "$child" 2>/dev/null || true; done
  for dir in /tmp/coral-scratch-*.dir; do
    [ -f "$dir" ] || continue
    case "$(cat "$dir" 2>/dev/null)" in
      "$tmp"/*) pid=${dir#/tmp/coral-scratch-}; "$root/.kiruna/scratch-api.sh" stop "${pid%.dir}" > /dev/null ;;
    esac
  done
  rm -rf "$tmp"
}
trap stop EXIT
trap 'exit 0' INT TERM

bash .kiruna/setup-web.sh

echo "Building Coral.Web."
(cd src/clients/Coral.Web && bun run build)

echo "Starting Coral.Api."
# In the background, so a signal stops the preview at once (bash runs traps only between commands, or in wait).
TMPDIR="$tmp" .kiruna/scratch-api.sh > "$tmp/scratch-api.out" &
starter=$!
wait "$starter"
starter=""
url=$(sed -n 's/^Coral: //p' "$tmp/scratch-api.out")

echo "Coral preview on port $PORT."
cd src/clients/Coral.Web
CORAL_API="$url" bunx vite preview --host 0.0.0.0 --port "$PORT" --strictPort &
web=$!
wait "$web"
