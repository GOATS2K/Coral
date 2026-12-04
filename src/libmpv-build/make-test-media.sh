#!/usr/bin/env bash
# Encodes a two-second tone in every format Coral plays, for verify.py. Usage: make-test-media.sh [directory]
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
# The server's lower streaming qualities: AAC in fragmented MP4 over HLS.
tone -c:a aac -b:a 128k -f hls -hls_time 1 -hls_playlist_type vod -hls_segment_type fmp4 \
    -hls_segment_filename "$media/hls/seg%d.m4s" "$media/hls/index.m3u8"

ls -l "$media" "$media/hls"
