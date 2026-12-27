# Samples

Three files no ffmpeg can write, for `make-test-media.sh`. They come from FFmpeg's test suite (FATE,
https://fate-suite.ffmpeg.org/).

| File | FATE file | SHA-256 |
|---|---|---|
| `ape.ape` | `lossless-audio/sine-24bit-mono-mac1326-c5000.ape` (Monkey's Audio 13.26, 0.3 s) | `264da3bd2b3fba7c84100aae472a291c9f26fa8b0feec1609e3abc1c39719ecc` |
| `dst.dff` | `dst/dst-64fs44-2ch.dff` (DST, compressed DSD) | `29d305bd19731ce079324ed14ac17254f254115d7787b5646a943e367b238ed0` |
| `atrac3p.wav` | `atrac3p/at3p_sample1.oma` (ATRAC3+), its first 26 frames with a WAV header | `2da2a35ce741782ee01902eccf0122cdcec8da46170c69cb4f5e6251141e9a15` |
