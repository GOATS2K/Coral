# 459: Coral can tell which tunes from your library play in a mix, and when

## Goal

Given one long audio file (a DJ mix), the server names every tune from the library that plays in it, with its start
and end, and marks the rest as unknown with its start and end. It never gives a wrong name. A one-hour mix against
28,000 tracks takes under two minutes on a desktop PC, in the background. It works the way the user's Python
prototype does (it named every owned tune in three real mixes with no wrong name).

No UI and no public API in this task: a design task follows. The code is reached through a service in
Coral.Services and a Coral.Cli command, so it can be tested and compared with the prototype.

## What exists today

- `EmbeddingPipeline.AnalyseAsync` (src/lib/Coral.Inference) decodes a track once with ffmpeg at its own rate
  (`AudioDecoder`), and `SourceConverter` mixes it to mono and resamples to 16 kHz for the embedder and the key
  estimator. The native-rate mono block (`_mono` in `SourceConverter.Push`) is there before the resampling.
- `EmbeddingWorker` (src/server/Coral.Api/Workers) runs the analysis for tracks with no embedding and stores the
  embedding in DuckDB (`EmbeddingService`, embeddings.db) and the rest in SQLite (`TrackAnalysisStore`).
- Tracks shorter than 60 s or longer than 15 min are never analysed (`AnalysisRequests`). So a mix in the library
  gets no fingerprint. That is right: mixes are what we search, the tunes are what we search for.
- Tracks analysed before this change have an embedding, so the worker skips them. They need a fingerprint-only pass.
- There is no BLAS. .NET's `System.Runtime.Intrinsics` (Vector256, AVX2) is built in, so no package is needed.

## What changes

Changed while building, against the first plan (each one found by a measurement, below):
- The chroma is computed from 11,025 Hz: the highest bin is near 4.2 kHz, so the frames are the ones 22,050 Hz with
  a hop of 2048 gives (checked against librosa).
- Tuning comes from the peaks of the constant-Q bins, so no track's audio is kept in memory.
- A mix gets no tuning step. Its chroma is made at 13 pitch shifts (thirds of a semitone, ±2 semitones), and the
  pitch that goes with a tempo reads the nearest one. The first version tuned the whole mix: that shifted every
  key-locked tune and its tempo came out wrong.
- Bytes go from 0 to 127 (not 255), so AVX2's byte multiply-add can't overflow.
- The rough pass also tries the 5 ways the 5-frame averages can line up with the mix.
- Fingerprint writes go through one channel: concurrent upserts crashed DuckDB.
- The chroma runs on its own thread during analysis, so the decode never waits for it.
- `mix-bench` is `mix-test --tracks 28000`. A `fingerprints` command makes the missing fingerprints of a data folder.

### 1. Fingerprint (Coral.Inference)

Written from the published method: M. Müller, F. Kurth, M. Clausen, "Audio matching via chroma-based statistical
features", ISMIR 2005; J. Brown, "Calculation of a constant Q spectral transform", JASA 1991, octave by octave as in
C. Schörkhuber and A. Klapuri, SMC 2010; tuning as in C. Harte and M. Sandler, AES 2005. No GPL code was read.

1. `ChromaResampler`: mono at the track's own rate to 11,025 Hz, windowed sinc (Hamming), no delay. Whole-number
   ratios (44.1 kHz) run 256 outputs at a time; others use exact filter phases.
2. `ConstantQ`: 7 octaves from C1, 36 bins per octave, hop 1024 at 11,025 Hz (10.77 frames/s), each octave at half
   the rate of the one above. Hann windows of Q · rate / f samples, each bin scaled by √(window length), as
   librosa's CQT. The 7 octaves are added into 36 bins.
3. `ChromaExtractor`: tuning from a histogram of the 36-bin peaks (to half a semitone); the bins are read that far up
   or down, and each semitone's 3 bins are added. CENS: each frame scaled to sum 1, quantised at 0.4, 0.2, 0.1,
   0.05 (a quarter each), smoothed with a 21-frame Hann window, scaled to length 1.
4. `Chroma.Fingerprint`: every 4 frames averaged and scaled to length 1 (2.69 frames/s), 12 bytes a frame from 0 to
   127. A 5 min track is about 9.7 KB. `Chroma.Version` = 1.

`SourceConverter` passes the mono audio at its own rate to the chroma before it resamples to 16 kHz, so a track is
decoded once. `TrackAnalysis.Fingerprint` carries it. `Chroma.FingerprintAsync(path)` decodes and fingerprints with
no model, for tracks analysed before. `Chroma.ReadMixAsync(path)` gives a mix's full-rate chroma (`MixChroma`) at
the 13 pitch shifts.

### 2. Storage (Coral.Services)

- DuckDB table in embeddings.db: `track_fingerprints (track_id UUID PRIMARY KEY, version INTEGER, frames BLOB)`.
- `EmbeddingService`: `InsertFingerprintAsync`, `GetTrackIdsWithoutFingerprintAsync(version)` (tracks with an
  embedding and no fingerprint of that version), `GetFingerprintsAsync(version)`. `DeleteEmbeddingsAsync` deletes the
  fingerprints too. Changes to the table are made one at a time by a loop that reads a channel (no lock).
- `EmbeddingWorker` stores the fingerprint with the embedding. A fingerprint that can't be stored is logged, and the
  track is not counted as failed.

### 3. Tracks analysed before

`FingerprintWorker` (hosted service): 1 min after the start and then every hour, it fingerprints the tracks that have
an embedding and no fingerprint of the current version, one at a time, and waits while `EmbeddingWorker.InFlight > 0`.
A file that is missing or can't be read is skipped until the next start.

### 4. Match (Coral.Services/Mixes, `MixMatcher`)

- A 20 s window of the mix every 15 s (240 steps for one hour).
- Tempo s: fingerprint frame j of a window is the mean of the mix's full-rate frames at (4j + m) / s, m = 0..3.
- Pitch: with the pitch that goes with the tempo, the window is read from the mix's chroma shifted by
  12 · log2(s) semitones (the nearest third). Without it (key lock), from the unshifted chroma. Both are tried.
- Score: the mean of the frames' dot products (1 is identical).
- Rough pass, every track: 5 frames averaged, 4 tempos (±0.75 and ±0.25 of ±6 %, or of ±10 % live), with and
  without pitch, 5 ways the averages can line up, every position. The best 300 of each step go on.
- Exact pass, those 300: every frame, tempos every 1 % (13, or 21 live), with and without pitch, every position.
- Byte dot products with AVX2 (`ByteDot`), `Vector128` where AVX2 is missing (Apple silicon).
- `BackgroundWork.For`: threads at below-normal priority (default: processor count minus one), cancellable. Each
  thread writes only its own tracks' or steps' results.

### 5. Name (`MixNamer`)

Per step: the group is every track within 0.005 of the first, and every track with the same title as one of them
(another edition: single and album, own rip and compilation). A title is compared lower case, without anything in
brackets. Its lead is the first score minus the best score of another title. `MixIdentifier` reads the titles of
the ranked tracks from SQLite; a track that is not in the library gets its own. A group is named when it is first for 3 steps in a row at ≥ 0.985 with a lead ≥ 0.015, or ≥ 0.97 with
≥ 0.03; or for 4 steps in a row at ≥ 0.99 while its position moves on with the mix (15 s × tempo a step, within 4 s).
It stays first while at least one title is in the group at every step since the run began. When none is left, the
run ends, and the next run starts at the first step where the new title is first. Named steps in a row are one
segment, from the first step's start to the last step's end, named after the titles in every step's group. The same track after a gap of at most 2 unnamed steps, with its position moved
on, is the same segment. Everything else is unknown, with its start and end. No genre or tag is read.

`MixIdentifier` (DI singleton) reads the mix, loads the fingerprints, searches and names: `MixResult` has the
segments, every step's scores and the time of each part.

### 6. Coral.Cli

- `fingerprints [--concurrency 4]`: makes the missing fingerprints of the data folder (`CORAL_Paths__Data`).
- `identify-mix <mix> [--live] [--json out.json]`: the segments with title, score, tempo and position; the JSON also
  has every step's best 3, to compare with the prototype.
- `mix-test <truth.json>... [--tracks 28000] [--json]`: searches test mixes, leaves out the tunes marked not owned,
  and counts wrong names, tunes named and how far the times are off. `--tracks` adds made-up tracks (real
  fingerprints backwards in any key, or forwards 3 to 9 semitones away) up to that many; naming one is a wrong name.
- `src/tools/mix-test/make-mixes.py`: the test mixes (below).

## Files

New: `src/lib/Coral.Inference/Chroma.cs`, `ChromaExtractor.cs`, `ChromaResampler.cs`, `ConstantQ.cs`;
`src/lib/Coral.Services/Mixes/ByteDot.cs`, `FingerprintIndex.cs`, `MixMatcher.cs`, `MixNamer.cs`, `MixIdentifier.cs`;
`src/server/Coral.Api/Workers/FingerprintWorker.cs`; `src/tools/Coral.Cli/Commands/FingerprintsCommand.cs`,
`IdentifyMixCommand.cs`, `MixTestCommand.cs`; `src/tools/mix-test/make-mixes.py`; tests `ChromaTests.cs`,
`MixMatcherTests.cs`, `MixNamerTests.cs`, `FingerprintWorkerTests.cs`.

Changed: `EmbeddingPipeline.cs`, `SourceConverter.cs`, `EmbeddingService.cs`, `InferenceService.cs`
(`IChromaReader`), `EmbeddingWorker.cs`, `CoralServer.cs`, `ServiceCollectionExtensions.cs` (server and CLI),
Coral.Cli's `Program.cs`, `EmbeddingServiceTests.cs`, `EmbeddingWorkerStopTests.cs`.

No change to openapi.json, the web, desktop or iOS apps, or config.json.

## How it is tested

Unit tests (CI): chroma of tones and chords at 22.05, 44.1 and 48 kHz, tuning of a tone 40 cents sharp, frame rate
and size, chunk sizes, silence, the pipeline and `FingerprintAsync` giving the same bytes, the mix's pitch shifts;
the resampler's timing and stop band; the matcher finding a made-up track at its tempo, pitch and position, live
tempos, short tracks, byte scores within 0.002 of float, cancelling; every naming rule; storage; the fingerprint
worker; the analysis storing the fingerprint.

Against librosa 1.0.1 (in /job/work, not the repo, only to compare): `chroma_cens(hop_length=2048,
win_len_smooth=21)` on coral-lib tracks. Frame by frame the dot product is 0.9999 with the same tuning, 0.997 to
0.9995 with each side's own tuning.

Test mixes: `make-mixes.py` (ffmpeg only) writes MP3 mixes of 45 to 60 min from /music with a truth file: 12 to 20
tunes, tempos ±6 % (live ±10 %), half key-locked, half with the pitch, blends of 8 to 32 s with the bass of the
incoming tune cut, some tunes cut short, 3 marked not owned.

Results in the box (8 cores, Xeon E-2274G), coral-lib's 288 analysable tracks:

| Mixes | Library | Owned tunes named | Wrong names | Start / end off (median) |
| --- | --- | --- | --- | --- |
| 10 with ffmpeg atempo key lock (seed 1) | 285 tracks | 126 of 160 | 0 | 21 s / 11 s |
| the same | 28,000 (with made-up tracks) | 123 of 160 | 0 | 22 s / 12 s |
| 10 with Rubber Band key lock (seed 2) | 285 tracks | 114 of 157 | 0 | 23 s / 13 s |

Speed against 28,000 tracks: 39 to 59 s for mixes of 47 to 54 min (reading the mix 5 to 12 s, rough pass 25 to
34 s, exact pass 8 to 22 s), so about 70 s for an hour. Wall times in the box vary by up to 50 % between identical
runs.

Sound analysis (40 tracks, 4 at a time, 3 runs each against main): CPU 0.26 s more a track with the model (about
110 s against 120 s of CPU for the 40, +9 %), 0.2 s more without it. Wall times are within the box's noise (main
0.82 to 1.42 s a track, the branch 0.90 to 1.47 s). The chroma alone takes 0.1 s of one core for a 4.5 min track and
runs on its own thread.

The real server on a copy of coral-lib: FingerprintWorker made 288 fingerprints of 288 tracks analysed before.

## Open questions

1. **The prototype's chroma.** I matched librosa's `chroma_cens` (above). If the prototype averaged the 4 frames
   without scaling them to length 1 again, its scores are a little lower than these.
2. **Recall.** Parts of a tune with little harmony (drums, a long break) look alike in every tune, so their lead is
   small and they stay unknown. That is most of what is not named. The rules are kept as given.
3. **Tuning on one side only.** The fingerprint is tuning corrected, as asked, and the mix is not. A key-locked tune
   that is more than a sixth of a semitone off A440 (9 % of coral-lib) then reads a third of a semitone off. With no
   tuning step on either side, 129 of 160 were named in place of 126, still with no wrong name.
4. **Where results go.** Nothing is stored and nothing runs on its own: the design task decides when a mix is
   searched and where the result is shown. Until then it runs from Coral.Cli.
5. **Memory.** About 340 MB while a search of 28,000 tracks runs.
