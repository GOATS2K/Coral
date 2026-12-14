#!/usr/bin/env bash
# kiruna setup for the web area: Coral.Web's packages, and the .NET packages and tools, so a web agent can build and
# run a scratch API (the build runs `dotnet tool run swagger`) and `bun generate-client`. The web area runs the
# coral-agent image, which has the .NET SDK.
set -euo pipefail
cd "$(git rev-parse --show-toplevel)"

echo "dotnet restore Coral.sln"
dotnet restore Coral.sln

# The repo's tool manifest (.config/dotnet-tools.json): the swagger CLI for the build, and dotnet-ef.
echo "dotnet tool restore"
dotnet tool restore

# Frozen first, so setup leaves bun.lock as committed (a newer Bun rewrites it otherwise). Only when the lockfile
# really drifted from package.json, a plain install, so the agent that would fix it can still start.
echo "bun install (src/clients/Coral.Web)"
(cd src/clients/Coral.Web && { bun install --frozen-lockfile || bun install; })
