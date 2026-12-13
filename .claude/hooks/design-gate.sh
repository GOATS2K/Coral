#!/bin/bash
# Keeps the design-guardian sub-agent in the loop for every UI change.
#
#   design-gate.sh          Stop hook: if UI files changed since the last approved review,
#                           block the stop and tell Claude to run the design-guardian agent.
#   design-gate.sh approve  Record the current UI as reviewed (the guardian runs this on PASS).
#   design-gate.sh status   Print whether the current UI has been reviewed.
set -euo pipefail
# kiruna boxes (KIRUNA=1) lack the claude.ai canvas tools design-guardian needs, so the gate could only block there.
if [[ "${KIRUNA:-}" == "1" ]]; then exit 0; fi

ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
STAMP="$ROOT/.claude/state/design-review.sha"
SESSIONS="$ROOT/.claude/state/design-gate-sessions"
WATCH=(src/clients/Coral.iOS/Coral/UI src/clients/Coral.iOS/Coral/App src/clients/Coral.iOS/Coral/Resources)

fingerprint() {
  cd "$ROOT"
  find "${WATCH[@]}" -type f \( -name '*.swift' -o -name '*.json' -o -name '*.plist' \) -print0 2>/dev/null \
    | sort -z | xargs -0 shasum | shasum | cut -d' ' -f1
}

case "${1:-hook}" in
  approve)
    mkdir -p "$(dirname "$STAMP")"
    fingerprint > "$STAMP"
    echo "design review recorded: $(cat "$STAMP")"
    ;;
  status)
    if [[ -f "$STAMP" && "$(cat "$STAMP")" == "$(fingerprint)" ]]; then echo reviewed; else echo "not reviewed"; fi
    ;;
  hook)
    # The gate runs only on the Mac that builds the iOS app; Windows, Linux and cloud sessions are never gated.
    if [[ "$(uname -s)" != "Darwin" ]]; then exit 0; fi
    input="$(cat)"
    # Only the iOS implementation session is gated. Other sessions in this checkout (the Overseer, which builds the
    # app for QA, and the design, backend and client sessions) are never blocked. The gated session ids are listed,
    # one per line, in .claude/state/design-gate-sessions; with no list, nothing is gated.
    session="$(jq -r '.session_id // empty' <<<"$input")"
    if [[ ! -f "$SESSIONS" ]] || ! grep -qxF "$session" "$SESSIONS"; then exit 0; fi
    current="$(fingerprint)"
    if [[ -f "$STAMP" && "$(cat "$STAMP")" == "$current" ]]; then exit 0; fi
    if [[ "$(jq -r '.stop_hook_active // false' <<<"$input")" == "true" ]]; then
      # Already sent back once this turn: don't loop, but make it visible.
      jq -n '{systemMessage: "Coral iOS UI changed and the design-guardian review has not passed yet."}'
      exit 0
    fi
    jq -n --arg r "Coral iOS UI files changed since the last design review. Before finishing, run the design-guardian sub-agent (Agent tool, subagent_type \"design-guardian\"; if that type is not listed yet, a general-purpose agent told to follow .claude/agents/design-guardian.md) on the screens you changed, fix everything it reports, and run it again until it passes. It records the review itself on PASS." \
      '{decision: "block", reason: $r}'
    ;;
esac
