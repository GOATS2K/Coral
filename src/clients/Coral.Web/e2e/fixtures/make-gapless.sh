#!/usr/bin/env bash
# Makes e2e/fixtures/gapless: one continuous recording (pink noise with a fixed seed, low-passed, mono 16-bit 44.1 kHz)
# cut into 3 FLAC tracks at sample positions that are not on a FLAC frame (4096) or segment boundary, and one more
# track at 48 kHz/24-bit, and a longer one. Each track becomes fMP4 HLS with the server's ffmpeg arguments (CommonEncoderMethods,
# RemuxFFmpeg), with 1 s segments so each has 3. The .flac files are the reference the gapless tests compare with.
set -euo pipefail
out="$(cd "$(dirname "$0")" && pwd)/gapless"
rm -rf "$out" && mkdir -p "$out"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
q=(-hide_banner -loglevel error)

# 302,111 samples (6.85 s); cuts at 101,437 and 201,440.
ffmpeg "${q[@]}" -f lavfi -i "anoisesrc=d=7:c=pink:r=44100:a=0.3:s=368" -af "lowpass=f=6000,atrim=end_sample=302111" \
  -ac 1 -c:a pcm_s16le "$tmp/orig.wav"
cut() { # name start end
  ffmpeg "${q[@]}" -i "$tmp/orig.wav" -af "atrim=start_sample=$2:end_sample=$3,asetpts=N/SR/TB" -c:a flac "$out/$1.flac"
}
cut t1 0 101437
cut t2 101437 201440
cut t3 201440 302111
# 110,017 samples at 48 kHz, 24-bit.
ffmpeg "${q[@]}" -f lavfi -i "anoisesrc=d=3:c=pink:r=48000:a=0.3:s=369" -af "lowpass=f=6000,atrim=end_sample=110017" \
  -ac 1 -c:a flac -sample_fmt s32 -bits_per_raw_sample 24 "$out/hr.flac"
# 16 s for jumps far forward and back: quiet and low-passed, so its files stay small.
ffmpeg "${q[@]}" -f lavfi -i "anoisesrc=d=17:c=pink:r=44100:a=0.1:s=460" -af "lowpass=f=1000,atrim=end_sample=705600" \
  -ac 1 -c:a flac -sample_fmt s16 "$out/long.flac"

for t in t1 t2 t3 hr long; do
  mkdir -p "$out/$t"
  (cd "$out/$t" && ffmpeg "${q[@]}" -i "../$t.flac" -map 0:a:0 -c:a copy -f hls -hls_time 1 -hls_playlist_type event \
    -hls_segment_type fmp4 -hls_fmp4_init_filename init.mp4 playlist.m3u8)
  ffprobe -v error -show_entries stream=sample_rate,bits_per_raw_sample,duration_ts -of csv=p=0 "$out/$t.flac" | sed "s/^/$t: /"
done
du -sh "$out"
