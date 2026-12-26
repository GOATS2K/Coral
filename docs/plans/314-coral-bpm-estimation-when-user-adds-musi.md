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
2. Remove the slow trend (subtract a 1 s moving mean), then autocorrelate (G. Percival and G. Tzanetakis,
   "Streamlined tempo estimation based on autocorrelation and cross-correlation with pulses", IEEE/ACM TASLP 22(12),
   2014). Each tempo in 90 to 180 BPM scores the autocorrelation at 1 to 8 of its beat periods. One octave folds
   half and double tempos into the range, as DJ software does.
3. Precision: a lag of 21 or 22 frames is 178.6 or 170.5 BPM, too coarse. Refine around the best tempo (±2 %, steps
   of 0.02 BPM) with a pulse train: the score of a tempo is the best mean onset strength at its beat times over all
   phases, with the envelope read between frames. Round the result to 0.1 BPM.
4. Return `BpmEstimate(Bpm, Confidence)`, or null for a track shorter than 10 s, with almost no onsets, or with a
   weak pulse (confidence under 0.03: intros, skits, ambient tracks).

### 1b. As close to the library's tags as possible (the user's change)

The user asked that the estimate be as close as possible to the BPMs the library already has. A tempo has more
than one reading (87 or 174, 92 or 184), and each DJ tool and genre writes one of them. So the estimate is written as
the reading (×1, ×2 or ×½) that the most tag BPMs nearby agree with (within 4 %): the tracks of the same album when
it has at least 3 with a BPM tag, else the tracks of the same genre. With no tags nearby, the estimate stays as it is
(90 to 180). Code: `LibraryTempo.Choose` (`src/lib/Coral.Inference/LibraryTempo.cs`), called in
`TrackAnalysisStore` with the album's and genre's tag BPMs from SQLite. 3/2 and 2/3 readings were tried and left
out: they fixed some drum and bass tracks and broke more trip hop ones.

### Measured on the `coral` library (300 tracks, 273 with a BPM tag)

Each tagged track is estimated with its own tag left out of the library (leave one out).

| | Within 1 BPM of the tag | Within 4 % | Half, double or 3/2 off | No tempo |
|---|---|---|---|---|
| Estimate alone (90 to 180) | 246 (90 %) | 246 | 18 | 6 |
| With the library's tags | **258 (95 %)** | 259 | 5 | 6 |

Of the 267 tracks that get a tempo, 258 (97 %) are within 1 BPM of the tag. The range was set by the same
measurement: 80 gave 17 %, 85 gave 26 %, 88 gave 89 % and 90 gave 90 % alone. Scoring 8 periods did better than 2, 3,
4 or 6. The tempo adds about 20 ms per track on top of the decode the analysis already does. Most misses left are
hip hop tracks Serato tagged at 180 to 192 on an album with few tags, intros, and drum and bass with a 2/3 feel.
The bench (a console that saves each track's onset envelope, then estimates from them) is in `/job/work/bench`,
outside the repo.

### Follow-up: drum and bass at 2/3 (after 314 merged)

"Head of the Buccaneer" (Response, 175 BPM) came out at 116.7, 2/3 of its tempo. In a drum and bass two-step the
kicks on 1 and the "and" of 3 are 1.5 beats apart, so the autocorrelation at 116.7 can just beat 175 (4.42 against 4.35
on this track). Fix: the estimator also refines the tempo at 3/2 of the best one and returns it as
`BpmEstimate.Faster` when its autocorrelation score is at least 0.8 of the best one's. `LibraryTempo.Choose` writes that
tempo when strictly more of the album's (or genre's) tags agree with it. With no tags nearby the estimate stays as it is.
Only drum and bass and jungle then get their usual tempos (165 and 174) in place of tags (`LibraryTempo.UsualTempos`).
The tags of the track's artists come between the album's and the genre's: a genre like "Electronic" says little, and some
files have none. Measured on 26 December on 1184 tagged tracks (300 of them drum and bass or jungle): 1096 → 1119 within
1 BPM (92.6 % → 94.5 %), 23 fixed, 0 broken. With every album's tags left out, artists before genre fixed 20 and broke 7,
all 7 half or double.
First measured, with the album's and genre's tags only:
Measured on 797 tagged tracks of the user's library (leave one out): 709 → 726 within 1 BPM (89.0 % → 91.1 %), 17
fixed (drum and bass and jungle at 2/3, techno 128 at 170.7), 0 broken. The same gate from 0.6 to 0.8 gave the same
count. Also offering the 2/3 tempo broke trip hop, downtempo and house tracks, so it is left out.

`EmbeddingPipeline` gets a `MelTee` that sends each mel frame to the mood model (when there is one) and the BPM
estimator, so BPM works without the mood models too. `TrackAnalysis` gets a `Bpm` field.

### 2. Storing it without replacing tags

- `Track.BpmSource` (`BpmSource?`, new enum `Tag` / `Estimated`, as `MusicalKeySource`). EF migration
  `TrackBpmSource`: existing rows with a `Bpm` get `Tag` (all of today's BPMs come from tags).
- `MusicalKeys.Apply`: a BPM tag sets `Bpm` and `BpmSource = Tag`. When the tag is gone and the source was `Tag`,
  clear both (the next analysis estimates one). An estimated BPM stays when the file has no BPM tag. The same rule as
  the key today.
- `ReadKeyAndBpmTags` sets `BpmSource = Tag` through `Apply`.
- `TrackAnalysisStore.SaveAsync`: store the estimated BPM only where `BpmSource != Tag`, in the same way as the key,
  after `LibraryTempo.Choose` with the album's and genre's tag BPMs.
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

- Web: an "Analyse again" item (waveform glyph) in `trackMenu` (rows and Queue) and `albumMenu`, for admins only
  (as "Merge with…" checks `userAtom`), and only online (`offlineAtom`). On tracks it follows "Track details" in that group, only for tracks from 1
  to 15 minutes long. On albums it is a last group. It calls the endpoint and shows a toast (`src/lib/analysis.ts`).
- Track rows and Track details mark an estimated BPM as they mark an estimated key: "≈ 174 BPM" in the row
  (the BPM column grows from 64 to 80), "≈ 174" in Track details, where the note "≈ Estimated by Coral." already
  shows for an estimated key and now also for an estimated BPM.
- Desktop: the same item in `Menus.TrackMenu` (first in the recommend group, since Desktop has no Track details) and
  `Menus.AlbumMenu` (a last group), admins only (`IsAdmin`, online), calling new `CoralApi.AnalyseTrack` /
  `AnalyseAlbum`, with the shell's toast. Desktop still shows no key or BPM; that is its own task.
  `Models.g.cs` gets only `AnalysisQueuedDto` by hand: the generator also rewrites stale and hand-written models
  (known gaps desktop-models-stale, desktop-models-generator-clashes).
- When the analysis ends, lists show the new values the next time they load. No live refresh.
- The menu item and toasts follow the existing menu and toast designs. Screenshots of the Web track menu and the
  album with "≈ 174 BPM" and the toast, from a real run, are on the task. The design rules
  (`docs/design/web/README.md`) describe the item, the toasts and the estimated BPM.

### Copy (before → after)

- — → "Analyse again" (track and album menu item)
- — → "Analysing this track." (toast, one track)
- — → "Analysing 12 tracks." / "Analysing 1 track." (toast, an album)
- — → "No tracks to analyse." (toast, an album with no track from 1 to 15 minutes)
- — → "Only tracks from 1 to 15 minutes are analysed." (API error, a track out of range)
- — → "This track isn’t in the library." / "This album isn’t in the library." (API 404 errors)
- "174 BPM" → "≈ 174 BPM" (row, estimated BPM only)
- "174" → "≈ 174" (Track details, estimated BPM only)
- Screen reader description: "174 BPM." → "Estimated 174 BPM." (estimated BPM only)

## Files

Server and libraries:
- `src/lib/Coral.Inference/BpmEstimator.cs` and `LibraryTempo.cs` (new), `EmbeddingPipeline.cs` (`MelTee`,
  `TrackAnalysis.Bpm`).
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
- Web: also `src/lib/analysis.ts` (new).
- Desktop: `Api/CoralApi.cs`, `Api/Models.g.cs` (the one added DTO), `ViewModels/Menus.cs`,
  `tests/clients/Coral.Desktop.Tests/MenuTests.cs`.

## Tests

- `tests/lib/Coral.Inference.Tests/BpmEstimatorTests.cs`: a drum pattern made in the test at 95, 124, 128, 172.5
  and 174 BPM gives that BPM within 0.5; 70 folds to 140 and 200 to 100; silence, a steady tone and 5 s give null.
  A WAV through the whole pipeline gives its BPM. `LibraryTempoTests`: album tags, too few album tags (genre), no
  tags, ties.
- `tests/lib/Coral.Services.Tests`: `MusicalKeys.Apply` keeps an estimated BPM without a tag, a tag replaces it, a
  gone tag clears a tag BPM; `TrackAnalysisStore` does not touch a tag BPM or key; `NeedsReanalysis` with no BPM;
  `AnalysisRequests` queues an album's in-range tracks with `Reanalyse` and clears their failed entries.
- `tests/lib/Coral.Api.Tests`: the two endpoints (202 with count, 404, 403 for non-admins).
- `tests/lib/Coral.Dto.Tests`: `BpmSource` through both DTOs.
- Web e2e (`key-bpm.spec.ts`, phone and desktop): the admin sees "Analyse again" on a track and an album and gets
  the toast, a non-admin does not see it; an estimated BPM shows "≈".
- The whole mocked e2e suite runs clean (the user asked for it). It also failed on `main` on a busy box, so these were
  fixed here:
  - Search: after fast typing, Back to Home could keep the text in the sidebar's field. The router may not have
    rendered the typed URL yet, so Back lands on the location it still shows and the field's effect never runs.
    `SearchField` now also sets the text on `popstate`.
  - Play on tests with a fake clock that keeps running: the volume test pauses the clock before it counts the 1 s;
    "one writer after stopHub" starts counting after stopHub; "taking over" counts from the take over on; the hot
    update test treats a page that is loading again as not loaded yet.
  - `key-bpm.spec.ts`'s long settings test is marked slow (it can pass 30 s on a busy machine).
- Desktop `MenuTests`: the item shows for an admin only and on tracks from 1 to 15 minutes, and the toasts.
- Accuracy: measured on the `coral` library's tagged tracks (above).
- A scratch server (done): `tests/Content` tracks are 2 s long and are never analysed, so the run used 4 tagged drum
  and bass tracks from the `coral` library and the same 4 with the BPM and key tags removed, in another album. The
  untagged copies got 174, 175, 172 and 173, the same as their tags (`Estimated`). "Analyse again" on the tagged album
  queued 4 tracks (202) and their tag BPMs and keys stayed. An unknown track answered 404.

## Open questions

1. Existing libraries: I assumed no automatic re-analysis of every track (it decodes the whole library again).
   Tracks get a BPM when they are new, when the file changes, or by "Analyse again". Should Settings also get
   "Analyse library again"?
2. The tempo range is 90 to 180 BPM when no tags are nearby, set from the measurement. A setting for it is out of
   scope.
3. "Analyse again" is admin only, since every user shares the result. Is that right?
4. iOS gets the menu item in its own task.
