#!/usr/bin/env bash
# Checks the server's Docker image (server-image.yml), on a machine of its architecture.
#   check-image.sh <image> <libmpv-build's programs folder> <test media> <Last.fm key in it: yes|no>
set -euo pipefail

repo=$(cd "$(dirname "$0")/../../../.." && pwd)
image=${1:?image}
programs=$(cd "${2:?programs folder}" && pwd)
media=$(cd "${3:?test media}" && pwd)
lastfm=${4:?yes or no}

# The verified programs, and none of Ubuntu's ffmpeg. Every Ubuntu package and every part of /app has its license.
docker run --rm -i -v "$programs:/programs:ro" --entrypoint bash "$image" -euo pipefail <<'EOF'
fail() { echo "Check failed: $1"; exit 1; }
for program in ffmpeg ffprobe; do
    cmp "/programs/$program" "/app/$program" || fail "$program is not libmpv-build's"
done
packages=$(dpkg-query -W -f '${Package}\n')
if grep -E '^(ffmpeg|lib(av|sw|postproc)[a-z]*[0-9]+)$' <<<"$packages"; then fail "Ubuntu's ffmpeg is in the image"; fi
while read -r package; do
    [ -f "/usr/share/doc/$package/copyright" ] || fail "$package has no copyright file"
done <<<"$packages"
cd /app/licenses
for file in LICENSE SOURCES.txt web.md inter.txt ffmpeg/ffmpeg-LGPL.txt ffmpeg/zlib.txt ffmpeg/BUILDINFO.txt \
    dotnet/PACKAGES.txt dotnet/Microsoft.NETCore.App.Runtime.*/LICENSE.TXT dotnet/Microsoft.ML.OnnxRuntime\ */ThirdPartyNotices.txt \
    dotnet/DuckDB.NET.Bindings.Full\ */LICENSE-DuckDB.txt; do
    [ -s "$file" ] || fail "licenses/$file is missing"
done
grep -q '^  zlib ' SOURCES.txt || fail "SOURCES.txt has no zlib"
echo "$(wc -l <<<"$packages") Ubuntu packages and $(grep -c '^[^ ]' dotnet/PACKAGES.txt) .NET packages have their licenses"
EOF

# The server, with Python added for the script. That brings no ffmpeg: the script fails when one is on PATH.
# The default builder: setup-buildx's own one can't see an image of this machine.
docker build --builder default -q -t "$image-python" - <<EOF
FROM $image
RUN apt-get update -q && apt-get install -y -q --no-install-recommends python3 && rm -rf /var/lib/apt/lists/*
EOF
docker run --rm -v "$repo:/repo:ro" -v "$media:/test-media:ro" --entrypoint python3 "$image-python" -u -I \
    /repo/src/server/Coral.Api/Packaging/check-server.py /app /repo/tests/Content /test-media --lastfm "$lastfm"
