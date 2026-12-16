#!/usr/bin/env bash
# Makes e2e/fixtures/stream: a 4 s sine tone as an AAC fMP4 HLS stream (playlist, init segment, two segments), the
# shape GET /api/stream/tracks/{id} links to. The mocked API serves it, so "playing starts" plays real audio in CI.
set -euo pipefail
out="$(cd "$(dirname "$0")" && pwd)/stream"
rm -rf "$out" && mkdir -p "$out"
ffmpeg -hide_banner -loglevel error -f lavfi -i "sine=frequency=440:duration=4" -ac 1 -c:a aac -b:a 48k \
  -f hls -hls_time 2 -hls_playlist_type vod -hls_segment_type fmp4 \
  -hls_fmp4_init_filename init.mp4 -hls_segment_filename "$out/seg%d.m4s" "$out/playlist.m3u8"
ls -l "$out"
