#!/usr/bin/env bash
# kiruna setup for the web area: Coral.Web's packages.
set -euo pipefail
cd "$(git rev-parse --show-toplevel)"

# Frozen first, so setup leaves bun.lock as committed (a newer Bun rewrites it otherwise). Only when the lockfile
# really drifted from package.json, a plain install, so the agent that would fix it can still start.
echo "bun install (src/clients/Coral.Web)"
(cd src/clients/Coral.Web && { bun install --frozen-lockfile || bun install; })
