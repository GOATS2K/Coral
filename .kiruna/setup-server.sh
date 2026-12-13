#!/usr/bin/env bash
# kiruna setup for the server area: .NET packages and tools, and Coral.Web's packages (bun generate-client, eslint).
set -euo pipefail
cd "$(git rev-parse --show-toplevel)"

echo "dotnet restore Coral.sln"
dotnet restore Coral.sln

echo "dotnet tool restore (src/server/Coral.Api)"
(cd src/server/Coral.Api && dotnet tool restore)

# Plain bun install: a lockfile that drifted must not stop the agent that would fix it. CI checks --frozen-lockfile.
echo "bun install (src/clients/Coral.Web)"
(cd src/clients/Coral.Web && bun install)
