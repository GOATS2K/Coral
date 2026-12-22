#!/usr/bin/env bash
# Encodes a two-second tone in every format Coral plays, for verify.py and the server zip's check (check-server.py).
# Usage: make-test-media.sh [directory]
set -euo pipefail

here=$(cd "$(dirname "$0")" && pwd)
media=${1:-${OUT:-$here/output}/test-media}
rm -rf "$media"
mkdir -p "$media/hls"

tone() {
    ffmpeg -hide_banner -loglevel error -y -f lavfi -i "sine=frequency=440:duration=2:sample_rate=44100" -ac 2 "$@"
}

tone -c:a flac "$media/flac.flac"
tone -c:a flac "$media/flac.ogg"
tone -c:a libmp3lame -b:a 192k "$media/mp3.mp3"
tone -c:a mp2 -b:a 192k "$media/mp2.mp2"
tone -c:a aac -b:a 192k "$media/aac.m4a"
tone -c:a aac -b:a 192k -f adts "$media/aac.aac"
tone -c:a alac "$media/alac.m4a"
# FFmpeg's own Vorbis encoder (experimental, hence -strict): Homebrew's ffmpeg has no libvorbis.
tone -c:a vorbis -strict -2 "$media/vorbis.ogg"
tone -c:a libopus -ar 48000 "$media/opus.opus"
tone -c:a pcm_s16le "$media/pcm16.wav"
tone -c:a pcm_s24le "$media/pcm24.wav"
tone -c:a pcm_f32le "$media/float32.wav"
tone -c:a pcm_s16be "$media/pcm16.aiff"
tone -c:a pcm_s24be "$media/pcm24.aif"
tone -c:a wavpack "$media/wavpack.wv"
tone -c:a wmav2 -b:a 128k "$media/wmav2.wma"
# FFmpeg reads DSD and Monkey's Audio but can't write them: DSD64 silence as .dsf and .dff, and two files from
# FFmpeg's own test suite (FATE), pinned by SHA-256: Monkey's Audio 13.26, and DST (compressed DSD) in a .dff.
python3 -I "$here/make-dsd.py" "$media"
fate() {
    # Python's download: the toolchain image has no curl.
    python3 -I -c 'import sys, urllib.request; urllib.request.urlretrieve(sys.argv[1], sys.argv[2])' \
        "https://fate-suite.ffmpeg.org/$1" "$media/$3"
    echo "$2  $media/$3" | sha256sum -c - >/dev/null || { echo "$1 does not have the pinned SHA-256." >&2; exit 1; }
}
fate lossless-audio/sine-24bit-mac1326-c5000.ape 606cb24d0119018630eb3fd9068410edfddb55e71bec7e38b19ac987278c2d38 ape.ape
fate dst/dst-64fs44-2ch.dff 29d305bd19731ce079324ed14ac17254f254115d7787b5646a943e367b238ed0 dst.dff
# The server's lower streaming qualities: AAC in fragmented MP4 over HLS.
tone -c:a aac -b:a 128k -f hls -hls_time 1 -hls_playlist_type vod -hls_segment_type fmp4 \
    -hls_segment_filename "$media/hls/seg%d.m4s" "$media/hls/index.m3u8"

# A test CA and a certificate for 127.0.0.1 signed by it, for verify.py's https server.
tls=$media/tls
mkdir -p "$tls"
openssl req -x509 -newkey rsa:2048 -nodes -days 3650 -subj "/CN=Coral test CA" \
    -addext "basicConstraints=critical,CA:TRUE" -addext "keyUsage=critical,keyCertSign" \
    -keyout "$tls/ca.key" -out "$tls/ca.pem" 2>/dev/null
openssl req -newkey rsa:2048 -nodes -subj "/CN=127.0.0.1" -keyout "$tls/server.key" -out "$tls/server.csr" 2>/dev/null
printf 'subjectAltName=IP:127.0.0.1\nbasicConstraints=CA:FALSE\nextendedKeyUsage=serverAuth\n' >"$tls/server.ext"
openssl x509 -req -in "$tls/server.csr" -CA "$tls/ca.pem" -CAkey "$tls/ca.key" -CAcreateserial -days 3650 \
    -extfile "$tls/server.ext" -out "$tls/server.pem" 2>/dev/null
# openssl writes keys owner-only, and in a container the owner is root. These are throwaway test keys, so make
# everything readable for whoever uploads or uses the folder next (the CI runner, verify.py).
chmod -R a+rX "$media"

ls -l "$media" "$media/hls" "$tls"
