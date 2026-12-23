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

### 1. Fingerprint (Coral.Inference)

`ChromaFingerprinter` (new, `ChromaFingerprinter.cs`), a sink on the decoded audio, written from the published
method: M. Müller, F. Kurth, M. Clausen, "Audio matching via chroma-based statistical features", ISMIR 2005, and
M. Müller, S. Ewert, "Chroma Toolbox", ISMIR 2011. The constant-Q transform follows J. Brown, "Calculation of a
constant Q spectral transform", JASA 1991, done octave by octave with halving sample rates. No GPL code is read
or copied.

1. Mono at the track's own rate, resampled to 22,050 Hz (a windowed-sinc resampler of our own, streaming).
2. Tuning: the deviation from A440 in cents, from a histogram of the spectral peaks' offsets from the nearest
   semitone over the whole track. The CQT bins are shifted by it. This needs the whole track first, so the
   fingerprinter keeps the 22,050 Hz audio of one track (5 min ≈ 26 MB as float) and runs the CQT in `Complete()`.
   If memory is a concern, a second option is to estimate tuning from the first 60 s; see open questions.
3. CQT, 7 octaves from C1, 36 bins per octave, hop 2048 (10.77 frames/s). Fold to 12 pitch classes.
4. CENS: each frame scaled to sum 1, quantised by the thresholds 0.4, 0.2, 0.1, 0.05 (weights 4, 3, 2, 1),
   smoothed with a 21-frame Hann window, every 4th frame kept (2.69 frames/s), each frame scaled to length 1.
5. Stored as one byte per value (value × 255): 12 bytes a frame, a 5 min track ≈ 9.7 KB.

`EmbeddingPipeline` gets the fingerprinter as one more sink. `SourceConverter` gets a native-rate tap
(`INativeSink.Start(sampleRate)` and `Push(mono)`), so the audio is decoded once. `TrackAnalysis` gets a
`Fingerprint` field (`ChromaFingerprint(byte[] Frames, int Version)`).

`EmbeddingPipeline.FingerprintAsync(path)`: decode and fingerprint only, with no model, for tracks analysed before.

The same code makes the mix's chroma (`MixChroma`), but keeps the 10.77 frames/s smoothed frames before step 4's
downsampling, so tempo variants can be read from it (below).

### 2. Storage (Coral.Services)

- New DuckDB table in embeddings.db: `track_fingerprints (track_id VARCHAR PRIMARY KEY, version INTEGER,
  frames BLOB)`. `version` is the method's version: a change to the method raises it and the old rows are made
  again.
- `EmbeddingService`: `InsertFingerprintAsync`, `HasFingerprintAsync`, `GetTrackIdsWithoutFingerprintAsync`,
  `LoadFingerprintsAsync` (all rows, streamed). `DeleteEmbeddingsAsync` deletes the track's fingerprint too, so
  deleted tracks (IndexerService) and `clean-orphaned-embeddings` cover it.
- `EmbeddingWorker.RunJobAsync` stores the fingerprint with the embedding.

### 3. Tracks analysed before

`FingerprintWorker` (new hosted service, src/server/Coral.Api/Workers): on start and after each scan, it reads the
tracks that have an embedding and no fingerprint of the current version, and fingerprints them one at a time
(`FingerprintAsync`). It waits while `EmbeddingWorker.InFlight > 0`, so new tracks' analysis comes first and is not
slowed down. One decode with no model is about 1 to 2 s a track. A failure is logged and skipped. It is tried
again at the next start.

### 4. Match (Coral.Services, `MixMatcher`)

Input: the mix file and options (`Live`: tempos ±10 % in place of ±6 %). Output: `MixResult` with a list of
`MixSegment(Start, End, Candidates)`. `Candidates` is empty for unknown, else one or more tracks (a group, below),
each with the score and the position in the track.

- Steps: a 20 s window of the mix every 15 s (240 steps for one hour).
- Tempo s: the mix plays the tune s times as fast. The query for s reads the mix's 10.77 frames/s chroma at every
  4·s frames (linear interpolation), so it lines up with the stored 2.69 frames/s frames.
- Pitch: with the pitch that goes with the tempo (vinyl, no key lock), the query's 12 bins are turned by
  12·log2(s) semitones (linear between bins). Without it (key lock), they are not turned. Both are tried.
- Score at a position: the mean over the window's frames of the dot product of the query frame and the track frame
  (1 is identical).
- Rough pass, against every track: 5 frames averaged on both sides, 4 tempos (−4.5, −1.5, +1.5, +4.5 %; for live
  −7.5, −2.5, +2.5, +7.5 %), with and without pitch, every position. Keeps the best 300 tracks of the step.
- Exact pass, against those 300: every frame, tempos in 1 % steps over the range (13, or 21 for live), with and
  without pitch, every position. Gives each track's best score, tempo, pitch and position.
- Loops over tracks on the outside and over all steps' queries on the inside, so a track's frames stay in the cache
  while every query is scored against it. Byte dot products with AVX2 (`MultiplyAddAdjacent`), a plain loop when
  AVX2 is missing.
- Runs in the background: `Parallel.For` over blocks of tracks with `MaxDegreeOfParallelism` from the caller
  (default: the processor count minus one), on threads at below-normal priority, cancellable. No locks: each block
  writes its own top-300 list, merged at the end.

Cost estimate for one hour against 28,000 tracks of 5 min: rough pass 240 × 28,000 × 162 positions × 8 variants ×
132 values ≈ 1.1·10¹² byte multiplies; exact pass 240 × 300 × 810 × 26 × 648 ≈ 1.0·10¹². With AVX2 on 8 cores
(about 50·10⁹ a second) that is about 40 s. If it is slower, the exact pass tries only the tempos within 2 % of the
rough pass's best (cuts it about 3 times).

Memory: all fingerprints as bytes, 28,000 × 10 KB ≈ 280 MB, plus the rough frames ≈ 55 MB, freed after the run.

### 5. Name (Coral.Services, `MixNamer`, pure code)

Per step, the exact scores, best first.
- Group: every track within 0.005 of the first. The group's lead is the first score minus the best score outside
  the group.
- A group is named when it is first for 3 steps in a row with a score ≥ 0.985 and a lead ≥ 0.015, or ≥ 0.97 and a
  lead ≥ 0.03; or first for 4 steps in a row with a score ≥ 0.99 while its position in the track moves on with the
  mix (each step about 15 s × s further, within 4 s).
- "First for n steps" means the same group's top track; a group whose members change keeps going when they share a
  track.
- A named run becomes one segment, from the start of its first step to the end of its last. Everything between
  named segments is one unknown segment with its start and end. Where two named runs overlap (a blend), each keeps
  its own times.
- No genre or tag is read anywhere.

### 6. Coral.Cli

- `identify-mix <file> [--live] [--json out.json]`: opens the data folder, loads the fingerprints, prints the
  segments (time, title, artist, score, tempo).
- `mix-test <truth.json>`: runs `identify-mix` on a test mix, leaves out of the search the tracks the truth file
  marks as not owned, and compares: wrong names (must be 0), tunes named, start and end error.
- `mix-bench --tracks 28000 <mix>`: fills the search with copies of the real fingerprints up to that count (each
  reversed in time and turned by 1 to 11 semitones, so it is a different "tune" with real statistics), runs the
  match and prints the time of each pass. A named copy counts as a wrong name.

## Files

New:
- `src/lib/Coral.Inference/ChromaFingerprinter.cs`, `ConstantQ.cs`, `Resampler22050.cs`, `ChromaFingerprint.cs`
- `src/lib/Coral.Services/Mixes/MixMatcher.cs`, `MixNamer.cs`, `MixResult.cs`, `FingerprintIndex.cs`
- `src/server/Coral.Api/Workers/FingerprintWorker.cs`
- `src/tools/Coral.Cli/Commands/IdentifyMixCommand.cs`, `MixTestCommand.cs`, `MixBenchCommand.cs`
- `src/tools/mix-test/make-mixes.py` (the script that makes the test mixes; ffmpeg only)
- Tests: `tests/lib/Coral.Inference.Tests/ChromaFingerprinterTests.cs`,
  `tests/lib/Coral.Services.Tests/MixNamerTests.cs`, `MixMatcherTests.cs`, `FingerprintStoreTests.cs`

Changed:
- `src/lib/Coral.Inference/EmbeddingPipeline.cs`, `SourceConverter.cs` (native-rate tap)
- `src/lib/Coral.Services/EmbeddingService.cs` (table and methods), `InferenceService.cs` (`RunFingerprint`)
- `src/server/Coral.Api/Workers/EmbeddingWorker.cs` (store the fingerprint), `CoralServer.cs` (register the worker
  and `MixMatcher`)
- `src/tools/Coral.Cli/Program.cs` (the commands)

No change to openapi.json, the web, desktop or iOS apps, or config.json.

## How it is tested

Unit tests (CI):
- Fingerprinter: a 440 Hz tone gives A; a tone 30 cents sharp gives A after the tuning step; a C major chord gives
  C, E, G; frame rate 2.69/s; 5 min of audio gives about 9.7 KB; the same file pushed in different chunk sizes gives
  the same bytes; a track from tests/Content gives the same fingerprint from `AnalyseAsync` and `FingerprintAsync`.
- Matcher: fake fingerprints made from a stored one at a known tempo, pitch and offset are found at that tempo,
  pitch and position; byte quantisation changes a score by less than 0.002 (checked against float).
- Namer: a table of score sequences for each rule (3 steps at 0.985/0.015, 3 at 0.97/0.03, 4 at 0.99 with the
  position moving on, 4 at 0.99 with the position standing still is unknown, a group within 0.005, a short or
  weak run is unknown, unknown segments' start and end).
- Store: insert, load, delete with the embedding, old version is made again.

Test mixes (in the box, from /music, results in the PR):
- `make-mixes.py` picks tunes from a library folder and writes a FLAC mix and a truth file (JSON: each tune's path,
  start and end in the mix, offset in the tune, tempo, key lock or not, owned or not). Per mix: 12 to 20 tunes,
  tempos from −6 % to +6 % (live mixes ±10 %), half with key lock (ffmpeg `atempo`), half with the pitch
  (`asetrate` and `aresample`), blends of 8 to 32 s with a low-cut on the incoming tune, some tunes cut short, and
  3 tunes marked not owned. Random seed per mix, so a failure can be made again.
- 10 mixes of 45 to 60 min, 2 of them live. `mix-test` on each, against a scratch copy of coral-lib's data with
  fingerprints made by the branch. Pass: no wrong name in any mix. Report: tunes named of the owned ones, start and
  end error.

Speed:
- `mix-bench --tracks 28000` on a one-hour mix in the box (8 cores, Xeon E-2274G 4 GHz). Pass: under 2 min.
- Sound analysis: time `AnalyseAsync` on 50 coral-lib tracks with and without the fingerprinter, 3 runs each,
  same concurrency as the worker. Report the per-track time. Target: under 5 % slower.

Before the merge, the user compares the result with the prototype on real mixes (`identify-mix --json`).

## Open questions

1. **The prototype's exact chroma.** The settings read like librosa's `chroma_cens` (CQT chroma with
   `tuning=None`, `hop_length=2048`, `win_len_smooth=21`), then every 4th frame. I assume that. The thresholds
   were set on the prototype's numbers, so the C# chroma should be close to it. If the user can share the
   prototype's call (or the script), I copy its settings, and check a few tracks frame by frame against librosa
   run outside the repo (in /job/work). librosa is ISC, so only used to compare.
2. **"2.7 frames/s"**: I read it as every 4th frame of 10.77 frames/s after the smoothing (2.69/s), as CENS does.
3. **Tuning per track or per window.** I correct the tuning once per track, and once per 20 s window for the mix
   (DJs move the pitch). Assumed.
4. **Rough pass tempos.** "4 tempos" is read as 4 evenly spread over the range. With 5 frames averaged, a step of
   3 % covers the gaps.
5. **Where results go.** Nothing is stored and nothing runs on its own: the next design task decides when a mix is
   searched (a long track in the library, an upload) and where the result is shown. Until then it runs only from
   Coral.Cli.
6. **Memory on small servers.** About 340 MB while a match runs for 28,000 tracks. If that is too much, the exact
   pass can read only the 300 tracks it needs from DuckDB.
