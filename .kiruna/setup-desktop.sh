#!/usr/bin/env bash
# kiruna setup for the desktop area: restoring the tests brings in Coral.Desktop. Coral.Web's packages are for `bun dev`
# and the web tests.
set -euo pipefail
cd "$(git rev-parse --show-toplevel)"

echo "dotnet restore tests/clients/Coral.Desktop.Tests"
dotnet restore tests/clients/Coral.Desktop.Tests

# The same install as setup-web.sh. A desktop task can start without these packages, so a package registry that is away
# or hangs doesn't fail the setup.
echo "bun install (src/clients/Coral.Web)"
(cd src/clients/Coral.Web && { timeout 300 bun install --frozen-lockfile || timeout 300 bun install; }) \
  || echo "Coral.Web's packages are missing. Run 'bun install --frozen-lockfile' in src/clients/Coral.Web." >&2
