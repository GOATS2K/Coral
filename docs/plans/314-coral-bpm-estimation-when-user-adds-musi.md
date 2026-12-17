# 314 Coral: BPM estimation when the user adds music

## Goal

1. Coral estimates a track's BPM when it analyses a track, in the same pass that already gives the embedding, the
   estimated key and the mood. New music gets a BPM without a BPM tag.
2. An admin can analyse one track or a whole album again from Coral.Web and Coral.Desktop. This fills in key, BPM
   and mood on tracks analysed before Coral estimated them.
3. A key or BPM from a tag (Serato, rekordbox, Mixed In Key) is never replaced by an estimate.

## What is there today

- `EmbeddingPipeline.AnalyseAsync` (`src/lib/Coral.Inference`) decodes a track once with ffmpeg to 16 kHz mono, and
  feeds the embedder, `KeyEstimator` and (through the embedder's mel frames, `IMelSink`) `MoodClassifier`. It
  returns `TrackAnalysis(Embedding, Key, Mood)`.
- `EmbeddingWorker` (`src/server/Coral.Api/Workers`) runs the jobs from `IEmbeddingChannel`, stores the embedding in
  DuckDB and calls `TrackAnalysisStore.SaveAsync`. That stores the mood, and the estimated key only when
  `MusicalKeySource != Tag`.
- `ScanWorker.IndexAndQueueAnalysis` queues created tracks, and changed tracks with no key or mood
  (`EmbeddingJob.NeedsReanalysis`, `Reanalyse: true`).
- `Track.Bpm` (`double?`) comes only from the `BPM` / `TBPM` tag (`MusicalKeys.Apply`, `ReadKeyAndBpmTags`). There is
  no source column for it, and `Apply` always overwrites it with the tag's value (null when the tag is gone).
- `TrackDto` / `SimpleTrackDto` have `Bpm`. Coral.Web shows it in rows (when on in Settings) and in Track details.
  Coral.Desktop shows no key or BPM yet.
- Nothing lets a user analyse a track again. A track that failed once is never retried.

## What changes

### 1. BPM estimation (`src/lib/Coral.Inference/BpmEstimator.cs`, new)

An `IMelSink`, fed the same mel frames as the mood model (96 log-mel bands, hop 256 at 16 kHz = 62.5 frames per
second). No extra decode and no model, so it adds very little time per track.

Method, own code from the papers (no GPL code is copied):
1. Onset strength per frame: the sum over the bands of the rise since the last frame, `max(0, mel[t] − mel[t−1])`
   (spectral flux on a log-mel spectrum, as in D. Ellis, "Beat tracking by dynamic programming", JNMR 36(1), 2007).
   The envelope is kept for the whole track (at most 15 min = 56,000 floats, a buffer reused across tracks).
2. Remove the slow trend (subtract a moving mean of about 1 s), then autocorrelate over the lags for 50 to 220 BPM
   (G. Percival and G. Tzanetakis, "Streamlined tempo estimation based on autocorrelation and cross-correlation
   with pulses", IEEE/ACM TASLP 22(12), 2014).
3. Octave choice: fold the best candidates into one tempo range (default 88 to 176 BPM, so 174 drum and bass and
   124 house both stay as DJ tools show them). The range is set by measuring against the tags (below).
4. Precision: a lag of 21 or 22 frames is 178.6 or 170.5 BPM, too coarse. Refine around the candidate (±3 %, steps
   of 0.05 BPM) with a pulse train: the score of a tempo is the best mean onset strength at its beat times over all
   phases, with the envelope read between frames (linear interpolation). Round the result to 0.1 BPM.
5. Return `BpmEstimate(Bpm, Confidence)`, or null for a track with no clear pulse (too little onset energy).

`EmbeddingPipeline` gets a `MelTee` that sends each mel frame to the mood model (when there is one) and the BPM
estimator, so BPM works without the mood models too. `TrackAnalysis` gets a `Bpm` field.

### 2. Storing it without replacing tags

- `Track.BpmSource` (`BpmSource?`, new enum `Tag` / `Estimated`, as `MusicalKeySource`). EF migration
  `TrackBpmSource`: existing rows with a `Bpm` get `Tag` (all of today's BPMs come from tags).
- `MusicalKeys.Apply`: a BPM tag sets `Bpm` and `BpmSource = Tag`. When the tag is gone and the source was `Tag`,
  clear both (the next analysis estimates one). An estimated BPM stays when the file has no BPM tag. The same rule as
  the key today.
- `ReadKeyAndBpmTags` sets `BpmSource = Tag` through `Apply`.
- `TrackAnalysisStore.SaveAsync`: store the estimated BPM only where `BpmSource != Tag`, in the same way as the key.
- `EmbeddingJob.NeedsReanalysis`: also true when `Bpm == null`.
- DTOs: `TrackDto` and `SimpleTrackDto` get `BpmSource? BpmSource` next to `Bpm` (one added nullable field). Rebuild
  `openapi.json`, `bun generate-client`.

### 3. Analyse again (server)

- `POST /api/tracks/{trackId}/analyse` and `POST /api/albums/{albumId}/analyse`. Admin only (analysis is shared by
  every user, like Sound analysis). Answer 202 with `AnalysisQueuedDto { Tracks }`, the number queued. 404 with
  `ApiError` when the track or album is not there.
- Both clear the tracks' entries in `failed_embeddings` (so a manual request retries a failed track), then queue
  `EmbeddingJob(track, null, Reanalyse: true)` for each track from 1 to 15 minutes long. Shorter and longer tracks
  are not counted.
- The work runs in the existing `EmbeddingWorker` queue, so it follows "Songs at once" and shows in Sound analysis
  progress. Tags still win: the store skips the key and BPM of a track whose value came from a tag.
- Code: a small `AnalysisRequests` service in `Coral.Services` used by both controller actions, so the logic is
  tested without HTTP.

### 4. Analyse again (Coral.Web and Coral.Desktop)

- Web: an "Analyse again" item in `trackMenu` (rows and Queue) and `albumMenu`, for admins only (as "Merge with…"
  checks `userAtom`), in the group with "Track details". On a track, only for tracks from 1 to 15 minutes long.
  It calls the endpoint and shows a toast.
- Track rows and Track details mark an estimated BPM as they mark an estimated key: "≈ 174 BPM" in the row
  (the BPM column grows from 64 to 80), "≈ 174" in Track details, where the note "≈ Estimated by Coral." already
  shows for an estimated key and now also for an estimated BPM.
- Desktop: the same item in `Menus.TrackMenu` and `Menus.AlbumMenu`, admins only (`IsAdmin`, not offline), calling a
  new `CoralApi` method, with the shell's toast. Desktop still shows no key or BPM; that is its own task.
- When the analysis ends, lists show the new values the next time they load. No live refresh.
- The menu item and toasts follow the existing menu and toast designs. Before wiring them, I take screenshots of the
  Web menus (track and album, wide and phone) and the Desktop menus with the item, and of a row with "≈ 174 BPM",
  for approval.

### Copy (before → after)

- — → "Analyse again" (track and album menu item)
- — → "Analysing this track." (toast, one track)
- — → "Analysing 12 tracks." (toast, an album)
- — → "No tracks to analyse." (toast, an album with no track from 1 to 15 minutes)
- — → "Only tracks from 1 to 15 minutes are analysed." (API error, a track out of range)
- — → "This track isn’t in the library." / "This album isn’t in the library." (API 404 errors)
- "174 BPM" → "≈ 174 BPM" (row, estimated BPM only)
- "174" → "≈ 174" (Track details, estimated BPM only)
- Screen reader description: "174 BPM." → "Estimated 174 BPM." (estimated BPM only)

## Files

Server and libraries:
- `src/lib/Coral.Inference/BpmEstimator.cs` (new), `EmbeddingPipeline.cs` (`MelTee`, `TrackAnalysis.Bpm`).
- `src/lib/Coral.Database.Models/Track.cs`, `BpmSource.cs` (new); migration in `src/lib/Coral.Database/Migrations`.
- `src/lib/Coral.Services/Helpers/MusicalKeys.cs` (`Apply`), `TrackAnalysisStore.cs`,
  `ChannelWrappers/EmbeddingChannel.cs` (`NeedsReanalysis`), `AnalysisRequests.cs` (new), DI registration.
- `src/lib/Coral.Dto/Models/TrackDto.cs`, `SimpleTrackDto.cs`, `AnalysisQueuedDto.cs` (new), `Mapping/DtoMapper.cs`
  and the projections that fill `Bpm`.
- `src/server/Coral.Api/Controllers/TracksController.cs`, `AlbumsController.cs`; `openapi.json` (build output).

Clients:
- Web: `src/api/schema.d.ts` (generated), `src/lib/menus.tsx`, `src/lib/musicalKey.ts` (`bpmText`),
  `src/ui/TrackRow.tsx`, `src/ui/TrackDetails.tsx`, `src/index.css` (BPM column width), `e2e/mock-api.ts`,
  `e2e/key-bpm.spec.ts`, `docs/design/web/README.md` (Analyse again, estimated BPM).
- Desktop: `Api/CoralApi.cs`, `Api/Models.g.cs` (regenerated or the one added DTO), `ViewModels/Menus.cs`.

## Tests

- `tests/lib/Coral.Inference.Tests/BpmEstimatorTests.cs`: a synthetic click track at 90, 124, 128 and 174 BPM
  gives that BPM within 0.5; a 60 BPM click folds to 120; silence and a steady tone give null. A real fixture file
  through the whole pipeline gives a BPM (and the embedding test stays the same, since the BPM sink only reads).
- `tests/lib/Coral.Services.Tests`: `MusicalKeys.Apply` keeps an estimated BPM without a tag, a tag replaces it, a
  gone tag clears a tag BPM; `TrackAnalysisStore` does not touch a tag BPM or key; `NeedsReanalysis` with no BPM;
  `AnalysisRequests` queues an album's in-range tracks with `Reanalyse` and clears their failed entries.
- `tests/lib/Coral.Api.Tests`: the two endpoints (202 with count, 404, 403 for non-admins).
- `tests/lib/Coral.Dto.Tests`: `BpmSource` through both DTOs.
- Web e2e (`key-bpm.spec.ts`, phone and desktop): the admin sees "Analyse again" on a track and an album and gets
  the toast, a non-admin does not see it; an estimated BPM shows "≈".
- Desktop view test: the menus show the item for an admin only.
- Accuracy, measured once and written into this plan: download the `coral` service's tracks that have a BPM tag
  (about 270), run the estimator from a small console in `/job/work`, and report: within 1 BPM of the tag, within
  4 %, and half or double errors. Tune the tempo range and the refine step on these numbers. Target: at least 85 %
  within 1 BPM. Also the added time per track.
- A scratch server: add `tests/Content`, call "Analyse again" on an album, check the tracks get an estimated BPM and
  a tag BPM stays.

## Open questions

1. Existing libraries: I assumed no automatic re-analysis of every track (it decodes the whole library again).
   Tracks get a BPM when they are new, when the file changes, or by "Analyse again". Should Settings also get
   "Analyse library again"?
2. Default tempo range 88 to 176 BPM. Fine for drum and bass and house. Half-time music under 88 shows doubled.
   I will set it from the measurement. A setting for it is out of scope.
3. "Analyse again" is admin only, since every user shares the result. Is that right?
4. iOS gets the menu item in its own task.
