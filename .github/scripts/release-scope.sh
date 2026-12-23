#!/usr/bin/env bash
# What a run of the Release workflow builds (create-release.yml), from the changed files on stdin, one per line.
#   git diff --name-only <base> <head> | release-scope.sh
#   release-scope.sh all        a tag or a manual run: everything
# Prints two lines for $GITHUB_OUTPUT:
#   desktop=none|quick|full     quick: the Linux package and its check. full: every platform, and the update tests.
#   server=true|false           the server zips and their checks
# Coral.Desktop's build and tests run for every pull request in dotnet.yml, whatever this says.
set -euo pipefail

desktop=none server=false
full() { desktop=full; }
quick() { [ "$desktop" = full ] || desktop=quick; }

app=src/clients/Coral.Desktop
if [ "${1:-}" = all ]; then
    full
    server=true
else
    while IFS= read -r file; do
        case "$file" in
            *.md) ;;
            # What every package is made with.
            .github/workflows/create-release.yml | .github/workflows/libmpv.yml | .github/scripts/release-scope* | \
            src/tools/libmpv-build/*)
                full
                server=true
                ;;
            .github/workflows/server.yml | src/server/Coral.Api/Packaging/*) server=true ;;
            # The server's macOS check signs its folder with these too.
            "$app"/Packaging/sign-macos.sh | "$app"/Packaging/Coral.entitlements | "$app"/Packaging/Coral.adhoc.entitlements)
                full
                server=true
                ;;
            # The desktop package has the server in it.
            src/server/Coral.Api/Coral.Api.csproj)
                server=true
                quick
                ;;
            # How the app is packaged, started, updated and checked, and how it loads libmpv: differs per platform.
            .github/workflows/desktop.yml | $app/Packaging/* | $app/Coral.Desktop.csproj | $app/Program.cs | \
            $app/Services/Update*.cs | $app/Services/AppUpdates.cs | $app/Services/ReleaseSource.cs | \
            $app/Services/PackageCheck.cs | $app/Playback/LibMpv.cs)
                full
                ;;
            $app/* | VERSION) quick ;;
        esac
    done
fi
echo "desktop=$desktop"
echo "server=$server"
