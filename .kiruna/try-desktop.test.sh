#!/usr/bin/env bash
# Tests for try-desktop.sh with a fake powershell.exe and wslpath. bash .kiruna/try-desktop.test.sh
set -uo pipefail
here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
failed=0
check() { # <name> <actual> <expected>
  if [ "$2" == "$3" ]; then echo "ok   $1"; else printf 'FAIL %s\n     got:  %s\n     want: %s\n' "$1" "$2" "$3"; failed=$((failed + 1)); fi
}

mkdir -p "$tmp/bin"
# wslpath -w /a/b → \\wsl.localhost\Test\a\b
cat > "$tmp/bin/wslpath" <<'SH'
#!/usr/bin/env bash
[ "$1" == "-w" ] || exit 9
printf '\\\\wsl.localhost\\Test%s\n' "${2//\//\\}"
SH
# Records its arguments and the variables WSLENV lists, prints a line with \r\n and exits with $FAKE_EXIT.
cat > "$tmp/bin/powershell.exe" <<'SH'
#!/usr/bin/env bash
printf '%s\n' "$@" > "$FAKE_LOG"
echo "WSLENV=$WSLENV" >> "$FAKE_LOG"
IFS=: read -ra names <<< "$WSLENV"
for n in "${names[@]}"; do n=${n%%/*}; echo "$n=${!n:-}" >> "$FAKE_LOG"; done
printf 'Coral (try 429) is open.\r\n'
exit "${FAKE_EXIT:-0}"
SH
chmod +x "$tmp/bin/"*
export PATH="$tmp/bin:$PATH" FAKE_LOG="$tmp/args"

checkout="$tmp/deploys/429/repo"
mkdir -p "$checkout/.kiruna"
touch "$checkout/.kiruna/try-desktop.ps1"
git -C "$checkout" init -q
git -C "$checkout" -c user.name=t -c user.email=t@t commit -q --allow-empty -m one
date=$(git -C "$checkout" log -1 --format=%cI)

out=$(bash "$here/try-desktop.sh" check); code=$?
check 'check: exit 0' "$code" 0
check 'check: the script next to the shim' "$(sed -n 5,6p "$tmp/args" | paste -sd' ')" "-File \\\\wsl.localhost\\Test${here//\//\\}\\try-desktop.ps1"
check 'check: argument' "$(sed -n 7p "$tmp/args")" check
check 'check: PowerShell options' "$(sed -n 1,4p "$tmp/args" | paste -sd' ')" '-NoProfile -NonInteractive -ExecutionPolicy Bypass'
check 'output without \r' "$out" 'Coral (try 429) is open.'

out=$(KIRUNA_TASK_ID=429 KIRUNA_COMMIT=abcdef1234 WSLENV=USERPROFILE/p bash "$here/try-desktop.sh" install "$checkout"); code=$?
check 'install: exit 0' "$code" 0
check 'install: the checkout'"'"'s own script' "$(sed -n 6p "$tmp/args")" "\\\\wsl.localhost\\Test${checkout//\//\\}\\.kiruna\\try-desktop.ps1"
check 'install: the checkout as a Windows path' "$(sed -n 7,8p "$tmp/args" | paste -sd' ')" "install \\\\wsl.localhost\\Test${checkout//\//\\}"
check 'install: WSLENV keeps what was there' "$(grep '^WSLENV=' "$tmp/args")" 'WSLENV=USERPROFILE/p:KIRUNA_TASK_ID:KIRUNA_COMMIT:CORAL_TRY_COMMIT_DATE'
check 'install: task' "$(grep '^KIRUNA_TASK_ID=' "$tmp/args")" 'KIRUNA_TASK_ID=429'
check 'install: commit' "$(grep '^KIRUNA_COMMIT=' "$tmp/args")" 'KIRUNA_COMMIT=abcdef1234'
check 'install: commit date' "$(grep '^CORAL_TRY_COMMIT_DATE=' "$tmp/args")" "CORAL_TRY_COMMIT_DATE=$date"

FAKE_EXIT=1 bash "$here/try-desktop.sh" install "$checkout" >/dev/null; code=$?
check 'a failed install keeps its exit code' "$code" 1
FAKE_EXIT=1 bash "$here/try-desktop.sh" check >/dev/null; code=$?
check 'a failed check keeps its exit code' "$code" 1

out=$(bash "$here/try-desktop.sh" install "$tmp" 2>&1); code=$?
check 'no script in the checkout: exit 1' "$code" 1
check 'no script in the checkout: the line' "$out" "No .kiruna/try-desktop.ps1 in $tmp."

out=$(POWERSHELL=nothing-here.exe bash "$here/try-desktop.sh" check); code=$?
check 'no PowerShell: exit 1' "$code" 1
check 'no PowerShell: the line' "$out" 'nothing-here.exe is missing.'

bash "$here/try-desktop.sh" >/dev/null; code=$?
check 'no command: exit 2' "$code" 2

if [ "$failed" -gt 0 ]; then echo "$failed failed"; exit 1; fi
echo 'All passed.'
