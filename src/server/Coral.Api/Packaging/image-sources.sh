#!/usr/bin/env bash
# Prints the server image's licenses/SOURCES.txt. The Dockerfile runs it in the image.
#   image-sources.sh <commit> <licenses folder>
set -euo pipefail

here=$(cd "$(dirname "$0")" && pwd)
commit=${1:?commit}
licenses=${2:?licenses folder}
# shellcheck source=../../../tools/libmpv-build/sources.sh
. "$here/../../../tools/libmpv-build/sources.sh"

sources_header "Sources of the programs and libraries in the Coral server image" GOATS2K/Coral "$commit" "Dockerfile"
echo
sources_ffmpeg "$licenses"
echo
echo ".NET and its packages. Their licenses are in licenses/dotnet. Their sources are in licenses/dotnet/PACKAGES.txt."
echo "The web app's packages. Their licenses are in licenses/web.md and licenses/inter.txt."
echo
echo "Ubuntu packages. Their licenses are in /usr/share/doc. Get their sources at https://launchpad.net/ubuntu."
dpkg-query -W -f '  ${source:Package} ${source:Version}\n' | sort -u
