#!/usr/bin/env bash
# Makes the Tart image "coral-ios-ci" for Coral's iOS CI from the base image, from scratch each time.
#   make-coral-ios-ci.sh [base image]      default: ghcr.io/cirruslabs/macos-golden-gate-xcode:27.2
# Adds: guest DNS 1.1.1.1/1.0.0.1, the GitHub Actions runner (pinned, sha256-checked, NOT registered), ffmpeg and
# the .NET 11 SDK. Coral's ci-simulator.sh boots a simulator in each job, so the image keeps none.
# Built with Softnet blocking the host (--net-softnet-block="out @host") and no shared folder. No secrets go in.
# Writes make.log and the installed versions (versions.txt) to ~/.kiruna/ios-ci, and the versions to
# ~/coral-ios-ci-versions.txt in the image. ios-ci reads the runner version from there.
# Rebuild for a new runner within 63 days of a newer runner release: with self-update off, GitHub stops giving jobs
# to an older runner after that (docs: "Runner software updates on self-hosted runners").
set -euo pipefail

BASE="${1:-ghcr.io/cirruslabs/macos-golden-gate-xcode:27.2}"
NAME=coral-ios-ci
BUILD="$NAME-build"
RUNNER_VERSION=2.339.0
RUNNER_SHA256=663c02b9a236af59c56083952e19e0e8a92db6118f6dd6bb57f65bb40085d1a0   # release notes + asset digest
DOTNET_CHANNEL=11.0
MIN_FREE_GB=40
OUT="$HOME/.kiruna/ios-ci"
LOG="$OUT/make.log"
mkdir -p "$OUT"

say() { echo "$(date +%T) $*" | tee -a "$LOG"; }
free_gb() { df -g / | awk 'NR==2 {print $4}'; }
need_disk() { local f; f=$(free_gb); [ "$f" -ge "$MIN_FREE_GB" ] || { say "STOP: only $f GB free (need $MIN_FREE_GB)"; exit 1; }; }

vm_pid=""
cleanup() {
  local rc=$?
  if [ $rc -ne 0 ]; then
    say "FAILED (exit $rc); removing $BUILD"
    tart stop "$BUILD" --timeout 30 >/dev/null 2>&1 || true
    [ -n "$vm_pid" ] && wait "$vm_pid" 2>/dev/null || true
    tart delete "$BUILD" >/dev/null 2>&1 || true
  fi
}
trap cleanup EXIT

: > "$LOG"
need_disk
say "base $BASE"
tart delete "$BUILD" >/dev/null 2>&1 || true
tart clone "$BASE" "$BUILD"
tart set "$BUILD" --cpu 4 --memory 8192

say "start VM (host blocked, no shared folder)"
tart run "$BUILD" --no-graphics --net-softnet-block="out @host" >> "$LOG" 2>&1 &
vm_pid=$!
for _ in $(seq 1 60); do tart exec "$BUILD" true >/dev/null 2>&1 && break; sleep 3; done
tart exec "$BUILD" true

# step <name>: runs stdin as a bash script in the VM (as admin), stops the build on any error.
step() {
  need_disk
  local s=$SECONDS
  tart exec -i "$BUILD" bash -euo pipefail -s >> "$LOG" 2>&1 || { say "step $1 failed"; exit 1; }
  say "step $1 $((SECONDS - s))s"
}

step dns <<'EOF'
sudo networksetup -setdnsservers Ethernet 1.1.1.1 1.0.0.1
sudo dscacheutil -flushcache
networksetup -getdnsservers Ethernet | tr '\n' ' ' | grep -q '1.1.1.1 1.0.0.1'
# The host must stay unreachable (Softnet): the gateway answers nothing.
gw=$(netstat -rn -f inet | awk '$1=="default"{print $2; exit}')
! nc -z -G 3 "$gw" 53
EOF

step xcode <<'EOF'
x=$(ls -d /Applications/Xcode*.app | sort -V | tail -1)
sudo xcode-select -s "$x"
xcodebuild -version
EOF

step ffmpeg <<'EOF'
export HOMEBREW_NO_ENV_HINTS=1 HOMEBREW_NO_ANALYTICS=1
command -v ffmpeg || brew install ffmpeg
brew cleanup -s
rm -rf "$(brew --cache)"
EOF

step dotnet <<EOF
curl -fsSL https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh
bash /tmp/dotnet-install.sh --channel $DOTNET_CHANNEL --install-dir "\$HOME/.dotnet"
rm /tmp/dotnet-install.sh
\$HOME/.dotnet/dotnet --list-sdks
EOF

step runner <<EOF
mkdir -p "\$HOME/actions-runner" && cd "\$HOME/actions-runner"
curl -fsSL -o /tmp/runner.tgz https://github.com/actions/runner/releases/download/v$RUNNER_VERSION/actions-runner-osx-arm64-$RUNNER_VERSION.tar.gz
echo "$RUNNER_SHA256  /tmp/runner.tgz" | shasum -a 256 -c -
tar xzf /tmp/runner.tgz && rm /tmp/runner.tgz
# What jobs see: PATH with .NET and Homebrew, DOTNET_ROOT. env.sh writes .path and .env from this environment.
export PATH="\$HOME/.dotnet:/opt/homebrew/bin:/opt/homebrew/sbin:\$PATH" DOTNET_ROOT="\$HOME/.dotnet" DOTNET_CLI_TELEMETRY_OPTOUT=1
./env.sh
grep -q '.dotnet' .path
# Not registered. One check per line: set -e ignores a failed check inside an && list.
test ! -e .runner
test ! -e .credentials
EOF

step versions <<EOF
{
  echo "image $NAME built $(date -u +%FT%TZ) from $BASE"
  echo "macOS \$(sw_vers -productVersion)"
  echo "Xcode \$(xcodebuild -version | head -1 | awk '{print \$2}') (\$(xcodebuild -version | tail -1 | awk '{print \$3}'))"
  echo "iOS runtime \$(xcrun simctl list runtimes iOS | grep -Eo 'iOS [0-9.]+ \([^)]+\)' | tail -1)"
  echo "actions runner $RUNNER_VERSION (sha256 $RUNNER_SHA256, not registered, self-update to be disabled at config)"
  echo ".NET SDK \$(\$HOME/.dotnet/dotnet --version)"
  echo "ffmpeg \$(/opt/homebrew/bin/ffmpeg -version | head -1 | awk '{print \$3}')"
  echo "DNS \$(networksetup -getdnsservers Ethernet | tr '\n' ' ')"
} > "\$HOME/coral-ios-ci-versions.txt"
cat "\$HOME/coral-ios-ci-versions.txt"
EOF

step clean <<'EOF'
rm -f "$HOME"/.zsh_history "$HOME"/.bash_history
rm -rf "$HOME"/.zsh_sessions "$HOME"/.bash_sessions /tmp/* 2>/dev/null || true
rm -rf "$HOME/Library/Caches/Homebrew" "$HOME/Library/Logs/Homebrew"
# Nothing secret may be left: no runner registration, no tokens in the environment files. One check per line.
test ! -e "$HOME/actions-runner/.runner"
test ! -e "$HOME/actions-runner/.credentials"
test ! -e "$HOME/actions-runner/.credentials_rsaparams"
! grep -Eiq 'token|secret|password' "$HOME/actions-runner/.env"
EOF

tart exec "$BUILD" cat /Users/admin/coral-ios-ci-versions.txt > "$OUT/versions.txt.new"
say "stop VM"
tart stop "$BUILD" --timeout 120
wait "$vm_pid" || true
vm_pid=""
tart delete "$NAME" >/dev/null 2>&1 || true
tart rename "$BUILD" "$NAME"
mv "$OUT/versions.txt.new" "$OUT/versions.txt"
trap - EXIT
say "done: $NAME"
cat "$OUT/versions.txt"
