#!/bin/bash
# Keeps the design-guardian sub-agent in the loop for every UI change.
#
#   design-gate.sh          Stop hook: if UI files changed since the last approved review,
#                           block the stop and tell Claude to run the design-guardian agent.
#   design-gate.sh approve  Record the current UI as reviewed (the guardian runs this on PASS).
#   design-gate.sh status   Print whether the current UI has been reviewed.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
STAMP="$ROOT/.claude/state/design-review.sha"
WATCH=(src/coral-ios/Coral/UI src/coral-ios/Coral/App src/coral-ios/Coral/Resources)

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
    input="$(cat)"
    # Only gate sessions that work on the iOS app themselves: other sessions sharing this checkout (the backend and
    # design sessions, which read the app's code) shouldn't be blocked by UI changes they didn't make. A session
    # counts if it ran Edit/Write on a file under src/coral-ios, or built the Xcode project.
    transcript="$(jq -r '.transcript_path // empty' <<<"$input")"
    if [[ -n "$transcript" && -f "$transcript" ]] && [[ "$(jq -r '
        select(.type == "assistant") | .message.content[]? | select(.type == "tool_use")
        | if .name == "Bash" then "bash " + .input.command
          elif (.name == "Edit" or .name == "Write" or .name == "NotebookEdit") then "edit " + .input.file_path
          else empty end' "$transcript" 2>/dev/null \
        | grep -cE '^edit .*coral-ios/|xcodebuild[^;&|]*(-project|-scheme)' || true)" == 0 ]]; then
      exit 0
    fi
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
