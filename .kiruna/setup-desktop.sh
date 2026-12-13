#!/usr/bin/env bash
# kiruna setup for the desktop area: restoring the tests brings in Coral.Desktop.
set -euo pipefail
cd "$(git rev-parse --show-toplevel)"

echo "dotnet restore tests/clients/Coral.Desktop.Tests"
dotnet restore tests/clients/Coral.Desktop.Tests
