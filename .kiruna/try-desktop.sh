#!/usr/bin/env bash
# kiruna's `deploy: desktop` on a Windows PC whose worker runs in WSL (see .kiruna/README.md). machine.yml points here.
#   try-desktop.sh check              can this PC build and run a try copy (try-desktop.ps1 next to this file)
#   try-desktop.sh install <checkout> build the checkout's Coral.Desktop and open it (the checkout's own try-desktop.ps1)
# A .ps1 is not a program WSL can start, so this calls Windows PowerShell through interop. The checkout's WSL path
# goes over as a Windows path (wslpath -w: \\wsl.localhost\<distro>\...), the task, commit and commit date through WSLENV.
set -euo pipefail

here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
POWERSHELL=${POWERSHELL:-powershell.exe}

need() {
  if ! command -v "$1" >/dev/null 2>&1; then
    echo "$1 is missing."
    exit 1
  fi
}

run_ps1() { # <ps1 in WSL> <args...>
  local ps1=$1
  shift
  "$POWERSHELL" -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "$(wslpath -w "$ps1")" "$@" | tr -d '\r'
  return "${PIPESTATUS[0]}"
}

need "$POWERSHELL"
need wslpath

case "${1:-}" in
  check)
    run_ps1 "$here/try-desktop.ps1" check
    ;;
  install)
    checkout=${2:?Use: try-desktop.sh install <checkout>}
    if [ ! -f "$checkout/.kiruna/try-desktop.ps1" ]; then
      echo "No .kiruna/try-desktop.ps1 in $checkout."
      exit 1
    fi
    CORAL_TRY_COMMIT_DATE=$(git -C "$checkout" log -1 --format=%cI 2>/dev/null || true)
    export CORAL_TRY_COMMIT_DATE
    export WSLENV="${WSLENV:+$WSLENV:}KIRUNA_TASK_ID:KIRUNA_COMMIT:CORAL_TRY_COMMIT_DATE"
    run_ps1 "$checkout/.kiruna/try-desktop.ps1" install "$(wslpath -w "$checkout")"
    ;;
  *)
    echo "Use: try-desktop.sh check | install <checkout>"
    exit 2
    ;;
esac
