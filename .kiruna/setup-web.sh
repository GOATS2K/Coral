#!/usr/bin/env bash
# kiruna setup for the web area: Coral.Web's packages.
set -euo pipefail
cd "$(git rev-parse --show-toplevel)"

# Plain bun install: a lockfile that drifted must not stop the agent that would fix it. CI checks --frozen-lockfile.
echo "bun install (src/clients/Coral.Web)"
(cd src/clients/Coral.Web && bun install)
