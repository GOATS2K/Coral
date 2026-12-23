#!/usr/bin/env bash
# Tests release-scope.sh: which files need which packages.
set -euo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
expect() {
    local want=$1 got
    shift
    got=$(printf '%s\n' "$@" | "$here/release-scope.sh" | paste -sd' ' -)
    [ "$got" = "$want" ] || { echo "FAIL: $*: $got, not $want"; exit 1; }
}
app=src/clients/Coral.Desktop

expect "desktop=quick server=false" $app/Views/Styles.axaml
expect "desktop=quick server=false" $app/Views/Styles.axaml tests/clients/Coral.Desktop.Tests/SpinnerTests.cs
expect "desktop=quick server=false" VERSION
expect "desktop=full server=false" $app/Services/UpdateController.cs
expect "desktop=full server=false" $app/Packaging/linux/AppRun
# A quick file after a full one doesn't lower it.
expect "desktop=full server=false" $app/Coral.Desktop.csproj $app/Views/Styles.axaml
expect "desktop=none server=true" src/server/Coral.Api/Packaging/package.sh
expect "desktop=full server=true" $app/Packaging/sign-macos.sh
expect "desktop=full server=true" $app/Packaging/Coral.entitlements
expect "desktop=full server=true" $app/Packaging/Coral.adhoc.entitlements
expect "desktop=quick server=true" src/server/Coral.Api/Coral.Api.csproj
expect "desktop=full server=true" src/tools/libmpv-build/versions.sh
expect "desktop=full server=true" .github/workflows/create-release.yml
expect "desktop=none server=false" src/tools/libmpv-build/README.md
[ "$("$here/release-scope.sh" all | paste -sd' ' -)" = "desktop=full server=true" ] || { echo "FAIL: all"; exit 1; }
# Every file named in the script still exists, so a rename can't turn its full check off.
cd "$here/../.."
for file in $app/Coral.Desktop.csproj $app/Program.cs $app/Services/UpdateKey.cs $app/Services/AppUpdates.cs \
    $app/Services/ReleaseSource.cs $app/Services/PackageCheck.cs $app/Playback/LibMpv.cs $app/Packaging/sign-macos.sh \
    $app/Packaging/Coral.entitlements $app/Packaging/Coral.adhoc.entitlements; do
    [ -f "$file" ] || { echo "FAIL: $file is gone: update release-scope.sh"; exit 1; }
done
echo "release-scope.sh: all passed"
