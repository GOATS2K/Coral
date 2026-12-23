# 454: Coral shows the progress of the sound analysis on Home, and how long it will take

## Goal

The first sound analysis of a large library takes hours. Today only Settings › Sound analysis shows it ("6,200 of
27,000"), and nobody can tell how long it will take.

1. Settings › Sound analysis also says "About 2 h 45 min left". The server works the time out from the speed of the
   last 10 minutes. It sends nothing until that speed means something. Every app gets it from the same endpoint.
2. Home (Coral.Web and Coral.Desktop) shows the first analysis, and says the music is ready to play now. It can be
   closed for good, and a few new tracks don't bring it back.

## Assumptions

- **Admins only.** `GET /api/sound-analysis` is admin-only today, and Settings › Sound analysis is too. Home's notice
  uses the same endpoint, so only admins see it. On "This computer" the owner is the admin.
- **"First analysis"** means: the notice appears when analysis runs (`analysing: true`), at least 100 tracks wait,
  **and** fewer tracks are analysed than wait (`analysedTracks < remainingTracks`). So a new folder of 2,000 tracks on a
  27,000-track library doesn't bring it back, and 40 new tracks never do.
- **Once shown** is kept on the device, next to the closed flag: web `localStorage` `coral.analysisNoticeShown` (per
  server origin), desktop the preferences file (per server). So a reload, a restart, or a return to Home past the
  halfway point still shows it. The flag goes when `remainingTracks` reaches 0, so a later run starts from the first
  rule again. A device that first opens Home past the halfway point doesn't show it; that run is mostly done.
- While the shown flag is set it stays while tracks remain, also in the short gaps of a first scan when analysis catches up and
  `analysing` is false for a moment. It goes when `remainingTracks` is 0, when it is closed, or when `analysing` has
  been false for 1 minute (the analysis stopped).
- **Analysis can't run** (osx-x64, an embeddings database that won't open, a model download that keeps failing):
  `analysing` stays false, so Home shows no notice. Home shows nothing else for it either. Settings › Sound analysis is
  unchanged in that case.
- **Closed for good** is kept on the device: web in `localStorage` (`coral.analysisNoticeClosed`, per server origin),
  desktop in its preferences file (per server). Closing it on one device leaves it on another.
- **No "done" state.** The notice goes away when the analysis ends. Settings keeps "Up to date".
- **Never with the scan card.** On desktop the scan card (#446) wins: the notice shows once the card is gone. The tracks
  are in by then, so "ready to play" is true. Coral.Web has no scan card on Home.
- **iOS** is out of this task's area. The new field is there for it; its Settings page can use it in a later task.

## What changes

### Server

- **`AnalysisSpeed`** (new, `src/server/Coral.Api/Workers/AnalysisSpeed.cs`, made by `EmbeddingWorker` with its
  `TimeProvider` and offered as `EmbeddingWorker.Speed`, so it needs no registration of its own):
  - `Finished()`: called by `EmbeddingWorker.RunJobAsync` each time the analyser ends a track (stored or failed). A track
    cut short by a stop doesn't count. Skipped tracks (already analysed, too short, too long) never reach it.
  - Keeps the finish times of the last 10 minutes in an `ImmutableQueue<DateTimeOffset>`, swapped in one step with
    `ImmutableInterlocked.Update`. No locks (the user's rule).
  - No reset on `InFlight` = 0: during a first scan the queue empties between index batches whenever analysis catches
    up, and a reset there would clear the window mid-run. Old times age out of the 10-minute window by themselves.
  - A real idle gap: when `Finished()` comes more than 2 minutes after the last finish, the window starts again from
    this track, so a new run after a pause isn't slowed by the time before it. Shorter gaps (waiting for the next index
    batch) stay in the window and count in the speed, as they are part of how long the run takes.
  - `SecondsLeft(int remaining)`: null until the window holds at least 10 tracks spread over at least 2 minutes, and
    null when nothing remains, and null when the last finish is more than 2 minutes old (stalled). Otherwise `remaining / ((n − 1) / (last − first))`, rounded to whole seconds.
- **`SoundAnalysisStatusDto`** gets `SecondsLeft` (`int?`): "About this many seconds left, from the speed of the last 10
  minutes. Null until that speed is known, and while idle." `SoundAnalysisController` fills it from `AnalysisSpeed` with
  `RemainingTracks`.
- `openapi.json` from the build, `bun generate-client` (`schema.d.ts`), `generate-models.py` (`Models.g.cs`).
- `VERSION` stays 2.1.0: the CI check skips pre-release tags, and 2.1.0 is already a higher minor than the newest
  release tag (`v0.2.1`).

No endpoint, hub message or name changes. Nothing is missing on the server for this task.

### Clients

The time left is written with the apps' total length format ("24 sec", "39 min", "2 h 45 min", "2 h"): web
`totalLength` (`src/lib/format.ts`), desktop `ModelExtensions.Length`.

- **Settings › Sound analysis** (web `pages/Settings.tsx`, desktop `SoundAnalysisView.axaml` and
  `SoundAnalysisPageViewModel`): one 15px secondary line under the bar, 8 below it, only while `secondsLeft` is set.
- **Home** (web `pages/Home.tsx` with a new `ui/AnalysisNotice.tsx`; desktop `HomeView.axaml` and
  `HomePageViewModel`): the approved card (below). It reads `GET /api/sound-analysis` on load, beside the rows (it never holds them up), and every 10 s while Home
  is open (admins, not closed) and the last answer says tracks remain or analysis runs. An idle Home asks nothing more:
  when the library hub says a scan saved a batch or all its tracks, Home reads the status again, and the 10 s reads
  start if tracks wait (web `scanMoved`, desktop `HomePageViewModel.ScanSaved`). Desktop stops while Home isn't the
  page, as Settings does now, and a failed read doesn't stop the next one. Hide closes it for good and stops the reads.
- **Web: Home learns of new music during a scan.** The card shows only with albums on Home, and a first scan ends
  (LibraryScanComplete) only when every track is analysed, hours later. So Coral.Web reads `LibraryScanProgress` as
  desktop does (`LibraryUpdates.ScanMoved`): a new `BatchesSaved` reloads Home's Recently added, at most every 3 s, and
  the first `IndexingDone` of a scan refreshes every library list once (`scanMoved` in `api/queries.ts`, from
  `App.tsx`). A new user's Home goes from "Add your music" to the albums and the card while the scan runs.
- **Design rules** (`docs/design/web/README.md`): Home gets an "Analysis notice" line after "Scan card"; Settings ›
  Sound analysis gets the time-left line.

## Design (Home): A. Card, approved

It shows only in the conditions above, at the scan card's place (under the h1, 32 above the rows): the scan card's look
(56 min, r12, card fill and hairline). The 22px progress ring, then "Your music is ready to play." 15/600 and a 15px
secondary line, then a 36px ✕ (Hide). On desktop it shows once the scan card is gone.

The design screenshots on the task were taken on the `coral` service while it analysed again (288 tracks, all albums
sent to `POST /api/albums/{id}/analyse`, 1 track at once). That was the wrong server: CLAUDE.md says a fresh analysis
run uses the copy from `.kiruna/scratch-api.sh`. Every later screenshot and check (after approval, and any new design
shot) re-analyses on the script's copy, with `bun dev` pointed at it through `CORAL_API` and the desktop view test
through `KIRUNA_SERVICE_CORAL_URL` set to the script's URL. The `coral` service is only read. The design screenshots added a fixed time
to the real answer, because the server didn't send one yet. The build removed every design-only piece: no
`DesignSecondsLeft`, no cast of the status in `Settings.tsx` or `AnalysisNotice.tsx`, and no added `secondsLeft`. The
apps read `secondsLeft` from the generated types, and the built screenshots show the server's own time. A set
`secondsLeft` stays only in the tests' mocked answers (`e2e/analysis.spec.ts`, `HomeAnalysisTests.cs`), which check
the exact text.

## Copy (before → after)

Settings › Sound analysis:
- — → "About 2 h 45 min left" (also "About 39 min left", "About 2 h left", "About 24 sec left")

Home:
- — → "Your music is ready to play."
- — → "Coral is finding music that sounds alike · About 2 h 45 min left"
- — → "Coral is finding music that sounds alike · 6,200 of 27,000" (until the time is known)
- — → "Hide" (the ✕ button's name and tooltip)

## Files

- `src/server/Coral.Api/Workers/AnalysisSpeed.cs` (new), `Workers/EmbeddingWorker.cs`,
  `Controllers/SoundAnalysisController.cs`, `openapi.json`
- `src/clients/Coral.Web/src/api/schema.d.ts`, `src/lib/analysisNotice.ts` (new: the rule, no imports),
  `src/ui/AnalysisNotice.tsx`, `src/state/atoms.ts` (the shown and closed flags), `src/pages/Home.tsx`,
  `src/pages/Settings.tsx`, `src/index.css`, `e2e/mock-api.ts` (`server.analysis`, `analysisStatus`), a new
  `e2e/analysis.spec.ts`
- `src/clients/Coral.Desktop/Api/Models.g.cs`, `ViewModels/AnalysisNotice.cs` (new: the same rule),
  `ViewModels/Pages.cs`, `ViewModels/Settings.cs`, `Services/PreferencesStore.cs` (`AnalysisNotices` per server),
  `Views/HomeView.axaml`, `Views/SoundAnalysisView.axaml`
- `tests/lib/Coral.Api.Tests/AnalysisSpeedTests.cs` (new), `SoundAnalysisProgressTests.cs`
- `tests/clients/Coral.Web.Tests/analysisNotice.test.ts` (new)
- `tests/clients/Coral.Desktop.Tests/HomeAnalysisTests.cs` (new), `AnalysisNoticeViewTests.cs` (real-server render)
- `docs/design/web/README.md`

## Tests

- **`AnalysisSpeedTests`** with `FakeTimeProvider`: null before 10 tracks and before 2 minutes; 1 track per 3 s and
  3,000 left gives 9,000 s; tracks older than 10 minutes drop out, so a speed-up shows within 10 minutes; a run that
  drains and refills (batches of 50 tracks with 30 s waits between them, as in a first scan) keeps its window and gives
  a time left that counts the waits; a gap of more than 2 minutes starts a new window; a stall of more than 2 minutes
  gives null; nothing remaining gives null; parallel `Finished()` calls lose no track.
- **`SoundAnalysisProgressTests`**: `secondsLeft` is null while idle and at the start of a run.
- **Notice rules** (web e2e and desktop): no notice while `analysing` is false with every track waiting (analysis
  unavailable); a shown notice stays through a short `analysing: false` and goes after 1 minute of it.
- **Web e2e** (`mock-api.ts` gets `/api/sound-analysis` states): Home shows the notice for a first analysis; an idle Home (nothing remains) reads the status once and not in the
  next minute, then a saved batch from the hub brings the card and the 10 s reads; the notice also shows for a new
  user: Home opens with an empty library, the fake library hub sends a saved batch, and the albums and the card come;
  saved batches reload Home at most every 3 s and `IndexingDone` refreshes every list once; not for 40
  new tracks, not for non-admins; Hide keeps it closed after a reload;
  once shown, it still shows after a reload past the halfway point, and the flag clears when the run ends; Settings shows "About 2 h 45 min left" only with
  `secondsLeft`. Phone and desktop sizes.
- **Desktop** with `Make.Api()`: the same rules (also: an idle Home reads once, and a scan that saves tracks brings the card), never together with the scan card, shown and closed both survive a new
  shell; the view test draws Home and Settings.
- **Real check**: `.kiruna/scratch-api.sh`, re-analyse all albums with 1 track at once, and watch
  `GET /api/sound-analysis` give `secondsLeft` after about 2 minutes, then fall. Screenshots of both apps against it.

## Open questions

- Admins only (as the endpoint is now), or should everyone see it? Everyone would need a new non-admin endpoint.
- Is "closed on this device" enough, or should closing it count for the user on every device (a server setting)?
