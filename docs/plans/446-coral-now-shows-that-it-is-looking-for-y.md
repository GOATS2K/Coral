# 446: Coral shows that it is looking for your music right after you add a folder

## Goal

Right after a folder is added, its row (Settings › Music folders, the setup step in Coral.Web and Coral.Desktop) and
Home's scan card in Coral.Desktop show what the scan does: it waits, it lists files, or it reads tracks. Today a
new folder reads "0 tracks" until its files are counted, and a large drive gives no number that moves for minutes.

The texts (approved, exact words):

| State | Row | Desktop Home card |
|---|---|---|
| Queued, not started | Waiting to scan | Waiting to scan |
| Listing, nothing found yet | Scanning | Scanning |
| Listing | Scanning · 12,400 files found | Scanning · 12,400 files found |
| Reading | Scanning · 3,240 of 8,300 | Scanning · 3,240 of 8,300 tracks |

Layout stays the same. Until the files are counted, the card shows the app's existing spinner in the ring's place (see
Coral.Desktop below).

## What the code does today (read on main)

- Every scan goes through `IScanChannel` (Coral.Services). Seven places write to it: `LibraryService.AddMusicLibrary`,
  `GpuRuntimeService.ReleaseHeldScans`, `ScanController.RunIndexer`, `ScheduledTasksWorker`, `DirectoryEventTracker`
  (index and rename jobs), and a test runner. `ScanReporter` (Coral.Api) first hears of a scan in
  `ScanWorker` → `ScanStarted`. A queued scan is invisible to the API and the hub.
- `MusicFoldersController.LoadFolders` only lists scans with `Counted && !IndexingDone`. So while a scan counts files,
  the row reads "0 tracks" too.
- `ScanWorker` calls `DirectoryScanner.CountFiles` (lists the whole folder into a list, then counts), then
  `ScanLibrary`, which **lists the whole folder a second time**. On a slow drive the row then sits at
  "Scanning · 0 of 8,300" for the length of a second listing.
- `ScanWorker` returns without telling the reporter when the library is gone or `ScanHeld` is set.
- Desktop: `MusicFoldersPageViewModel.Load` starts `Watch()` only for a running scan; `AddFolderOnThisComputer` sets
  `ScanExpectedUntil` (30 s) so Home waits for a scan it can't see yet. Web: `useMusicFolders().watch()` refreshes for
  6 s after an add for the same reason.
- `LibraryService.RemoveMusicLibrary` has no caller in the API. A folder can only disappear under a queued scan by other
  means (the CLI, the database), so "removed while waiting" is handled where the scan is dequeued.

## What changes

### Server

1. **Queue through one method.** `IScanChannel` gets `ValueTask Queue(ScanJob job, CancellationToken ct = default)`
   and loses `GetWriter()`, so nothing can skip it. `ScanChannel` takes an optional `IScanQueueListener` (new interface
   in Coral.Services: `Task Queued(ScanJob job)`). `Queue` awaits the listener first, then writes to the channel, so the
   "waiting" event always goes out before the worker can report the start. The CLI registers no listener. All seven
   writers call `Queue`.
2. **ScanReporter knows queued scans.** It implements `IScanQueueListener`. For an `Index` job with a RequestId it adds
   a `ScanJobProgress` with `Phase = Waiting` (one `TryAdd`, as today; no lock). Index jobs from `Manual` and
   `LibraryAdded` send a `LibraryScanProgress` event at once. `Scheduled` and `FileSystemEvent` scans stay quiet as now:
   no event and no row until their files are counted. Rename jobs are not tracked (as now).
3. **New fields (additions only)** on `ScanJobProgress` and `ScanProgressDto`:
   - `phase`: `ScanPhase` enum `Waiting | Listing | Reading | Analysing` (string in JSON, like the other enums).
     Derived from the state the reporter already keeps (`Started`, `Counted`, `IndexingDone`).
   - `filesFound`: files found so far while listing.
   - `trigger`: the `ScanTrigger` (Manual, FileSystemEvent, LibraryAdded, Scheduled), for Home's card rule below.
   Existing fields keep their meaning. `Counted` stays.
4. **Listing reports a count.** `DirectoryScanner` gets `ListFiles(library, incremental, ListingCount count, ct)`. It
   reads the folder once with the same filter `CountFiles` uses (audio, not yet indexed or changed since the last scan),
   so the number found is the number `ExpectedTracks` gets and doesn't jump at the end. Each kept file does one
   `Interlocked.Increment` on `ListingCount` (a tiny class with an `int`). It still runs in `SlowDisk.Read`, still
   throws when a part can't be read and on cancellation (`ReadFolder`/`ListFiles` stay as they are). A folder that
   can't be reached (the drive is not mounted) keeps today's result: an empty list with no error, the log line
   "Library … is unreachable. Kept its tracks." once, and no tracks deleted (`DeleteMissingTracks` returns early for
   it, as now).
5. **One owner sends the ticks.** While listing, `ScanWorker` runs a loop with a 500 ms `PeriodicTimer` that reads the
   count and calls `reporter.FilesFound(requestId, n)` when it changed (state swap + event; quiet triggers get the swap
   only). The worker stops that loop and waits for it before it calls `FilesCounted`, so a late tick never follows the
   final count. The loop uses the scan's token, so quitting stays as quick as now.
6. **Fewer listings.** A scan lists the folder three times today: `CountFiles`, then `IndexDirectoryGroups` →
   `DeleteMissingTracks` (every file, to delete tracks whose files are gone), then `ScanLibrary`. `ScanLibrary` gets
   an overload that groups an already-listed file list, and `ScanWorker` uses the list from step 4 for counting and
   for indexing. So the count and the scan share one listing.
   - A folder with no indexed files and no skipped files in the database (its first scan, or a first scan stopped
     before it saved anything) skips `DeleteMissingTracks`' listing: there is nothing to delete. Decided by asking
     the database for a file of this library, never by `LastScan`. A first scan lists the folder exactly once, and
     the first track comes right after the count.
   - A folder with only skipped files keeps the check, so a skipped file that is gone is still removed.
   - Every other scan keeps `DeleteMissingTracks` and its own listing as they are: #444's path spelling and its
     "can't read, delete nothing" safety depend on it. A rescan lists twice. The two lists are not merged here.
     While it lists, the row reads "Scanning · 0 of 8,300" as today. `CountFiles` and the old
   `ScanLibrary(library, incremental, ct)` stay (the CLI and tests use them) and call the same code.
   Approved by the user. The list can be older when a file is read: a file deleted or moved after the listing is
   handled as today (`IndexerService.ReadTracksInDirectory`: skipped with a log line, and the scan goes on). Before
   building I checked what a missing file gives: ATL reads it as a track without audio, so it is skipped with one
   warning ("no audio could be read from it"), with no retries, and stored as a skipped file that the next scan's
   `DeleteMissingTracks` removes. A test pins it. Moving to one listing does not change that code.
7. **No stale "Waiting".** In `ScanWorker`, a dequeued scan whose library is gone, or whose library has `ScanHeld`,
   ends in the reporter (`FailScan(requestId, "The folder was removed")` / `CompleteScan`, both send their end event).
   A failed scan already ends with `FailScan`; a scan stopped by shutdown dies with the process, and the reporter is in
   memory only, so a restart starts clean. Held scans in the database are released at start, as now.
8. **Rows, with the old shape kept for older apps.** `MusicFolderDto.scan` keeps exactly today's meaning: the
   folder's newest scan that is counted and still reading (`Counted && !IndexingDone`). The released iOS app
   (`MusicFoldersPage.swift`) shows any `scan` without `completedAt` as "Scanning · 0 of 0" with a bar, and it reads
   only `api/music-folders` (no hub). So a waiting or listing scan must never be in `scan`. A new field
   `MusicFolderDto.pendingScan` (a `ScanJobProgress`, an addition) holds the folder's newest scan that is `Waiting`
   or `Listing`, when `scan` is null. Quiet scans (scheduled, file watcher) that are not yet counted are left out of
   both, so they look as they do now. New apps read `scan ?? pendingScan`; older apps never see `pendingScan`, so
   they keep showing what they show today ("0 tracks", then "Scanning · n of m"). The hub's `LibraryScanProgress`
   already sends uncounted scans today (`ScanStarted`), so a "waiting" event looks to an older desktop app like the
   start event it already handles ("Scanning").

GPU question (`ScanHeld`), changed after the user's report from 2.1.0-beta.2 (Windows, NVIDIA): they added a folder
on this computer and said Yes to the download. While "Downloading: cuDNN" ran, Home behind the dialog said "Add your
music" with "Add a music folder". Cause: the scan is held (`ScanHeld`), and Home's `Scanning()` believes in a coming
scan only for 30 s (`ScanExpectedUntil`). The download takes minutes, then Home sets `NoMusic`.

Rule: once a folder is added, Home never offers "Add your music" while that folder's scan is queued, held or running.
Home says what the folder rows say. So a held folder reads "Waiting to scan" too:

9. **Held is a state of the folder.** `MusicFolderDto` gets `scanHeld: bool` (an addition), read from
   `MusicLibrary.ScanHeld` in `LoadFolders`. It is true while the question is open, during the download, and until
   the restart that follows it. Older apps don't read it and keep showing "0 tracks", as today. Held scans are
   released at every server start (`GpuRuntimeService.RunAsync`), and the web and desktop dialogs can only be closed
   with an answer, so "Waiting to scan" on a held folder lasts until an answer or the next start. It is not forever.
10. **No gap when a hold ends.** `ReleaseHeldScans` today clears the flag, then queues. Between the two the folder has
   neither a hold nor a scan, and a Home poll in that moment would see an empty library. It now queues first (the
   reporter has the Waiting scan), then clears the flag. The job is marked `ReleasedFromHold`, so `ScanWorker`'s
   ScanHeld drop (step 7) skips it when it is dequeued before the flag is cleared. Only the GPU loop clears the flag,
   so an update that finds nothing means the folder was removed: the worker ends that scan as for any removed folder.
11. **After the restart.** At start the folder is still held until `RunAsync` releases it, then it is a queued scan.
   Both read "Waiting to scan", and `scanHeld` comes from the database, so the first `music-folders` read after a
   start already has it. Home does not rely on `RestartEnded(back: true)`: the branch
   `fix/restart-after-gpu-download` makes Coral.Desktop restart itself after the download when it uses the built-in
   server, and may be merged first. After a full restart Home starts from nothing, reads the folders in its first
   `Load`, and finds the held or queued folder there. With the app open, Home keeps following through the restart:
   a read that fails while `ServerRestarting` is set is waited out, and the card keeps "Waiting to scan" (found while
   building: the follow loop used to stop at the first failed read, and nothing started it again). I stay out of
   `ViewModels/Gpu.cs` and the restart path, so the two branches don't clash.

After "No" (`Decline` → `ReleaseHeldScans`) the row goes from "Waiting to scan" (held) to "Waiting to scan" (queued),
then "Scanning".

### Coral.Web

- `folderStatus` (`src/lib/folders.ts`) reads `f.scan ?? f.pendingScan`: `waiting` → "Waiting to scan"; `listing` → "Scanning" or
  "Scanning · 12,400 files found"; else as now. A server without `phase` falls back to today's "Scanning".
- `useMusicFolders`: remove `watch()` and its timer. Busy is "any folder has a scan". Settings and setup call `reload()`
  after add, scan now and the GPU offer closing. The 2 s refetch and the hub reload stay.
- Regenerate `src/api/schema.d.ts` (`bun generate-client`).

### Coral.Desktop

- `MusicFoldersPageViewModel.Detail` reads `Scan ?? PendingScan`, with the same texts as the web rows. `Load` starts `Watch()` when any folder has a scan,
  including a waiting one; `Watch` ends when none has one. The setup step (`SetupViewModel`) uses the same `Detail` and
  watch rule.
- `ScanProgress` (Playback/LibraryHub.cs) gets `Phase`, `FilesFound` and `Trigger`. `LibraryScans` (Home card):
  - Shows a `LibraryAdded` scan from `Waiting` on. Shows a `Manual` or `Scheduled` scan only once it found files to
    read (`FilesFound > 0` or counted with `ExpectedTracks > 0`). File watcher scans never show (as now). So a rescan
    with nothing new never shows a card.
  - Text: any scan reading → summed "n of m tracks" (as now, ring fills); else any listing with files → summed
    "files found" (empty ring); else any listing → "Scanning"; else "Waiting to scan".
  - From a server without `phase`: today's rule.
- Remove `ShellViewModel.ScanExpectedUntil`: Home's `Scanning()` becomes "a folder has `Scan`, `PendingScan` or
  `ScanHeld`", with no time limit.
- Found while building: Home stayed in its loading state ("Loading your library…") while it waited for a first
  scan's albums, and the loading state hides the card. So Home now shows its content during a first scan: the card
  with what the rows say, and no "Add your music" beside it. It reads the folders and albums every 2 s in the
  background and loads again once albums are in. The design rule "stays in its loading state until the first albums
  are in" changes to this.
- Home's card also shows "Waiting to scan" when the hub has no scan to show but the folders Home polls have a held or
  pending one (a held scan sends no hub events). The poll (`ScanPoll`, 2 s) runs while any folder is held or scans.
- **Home follows a scan that starts after it loaded.** Seen on 2.1.0-beta.2 (Windows, built-in server, busy hard
  drive), after closing and opening Coral while the scan was held: Home loaded 0.3 s after sign-in with no scan known
  yet and set `NoMusic`. Then the hub's scan came and the card read "Scanning" with an empty ring, above the whole
  empty state ("Add your music", "Choose the folder…", "Add a music folder"). Nothing loads Home again when a scan
  starts. Two changes:
  - The empty state shows only when `NoMusic` is true and the scan card has no line. The card and "Add your music"
    are never on screen together.
  - When a shown scan arrives over the hub (`ScansRunning` or `ScanMoved`, any trigger the card shows) and Home is
    open with `NoMusic`, Home loads again. It then goes into `WaitForFirstAlbums` and follows the scan to its first
    albums. This also covers a scan that no folder had held or pending when Home loaded, for example "Scan all
    folders now" from another client.
- **The card's ring while there is no total.** The empty ring track is hardly visible on Home's red wash. Until the
  files are counted, the card shows the app's existing spinner (`Arc.spinner` in Views/Styles.axaml, 22 px, as in
  PageStateView) in the ring's place, in the ring's foreground colour. Once there is a total, the ring shows and
  fills as now. No new design. The screenshots show both.
- **Older server fallback for the rows.** An older server has no `pendingScan` and no `scanHeld`, and lists a scan
  only once it is counted. So Settings › Music folders and the setup step also reload their folders on the hub's
  scan events (`ScanMoved`, `ScansRunning`, `ScanEnded`, at most once a second), when that page is open. With an
  older server the row then reads "0 tracks" until the files are counted, and "Scanning · n of m" from the count on
  (the count sends an event), with `Watch()` from there. With a new server the same reload makes the rows follow
  scans started from another client. The setup step has no hub connection, so both pages also read the folders
  again for 30 s after an add whose answer has no `scanHeld` (an older server).
- Found while building: `Models.g.cs` makes every field the spec requires `required`, and an older server's answer
  without `phase`, `filesFound`, `trigger` or `scanHeld` would then fail to decode. They go into the generator's
  `OPTIONAL` list, as earlier additions did, so they are nullable.
- Regenerate `Api/Models.g.cs` with `generate-models.py`.

### Docs

`docs/design/web/README.md` lines on the folder rows (setup step 2, desktop setup, Music folders page) and Home's scan
card get the four texts, the spinner until the files are counted, and the rule that the empty state never shows
beside the card.

### Copy (before → after)

- Folder row, scan queued: "0 tracks" → "Waiting to scan"
- Folder row, scan held for the GPU question or download: "0 tracks" → "Waiting to scan"
- Home (desktop), a held scan after 30 s: "Add your music" and "Add a music folder" → the card with "Waiting to scan"
- Folder row, listing: "0 tracks" → "Scanning", then "Scanning · 12,400 files found"
- Folder row, reading: "Scanning · 3,240 of 8,300" → unchanged
- Home card (desktop), scan queued: "Scanning" or no card → "Waiting to scan"
- Home card (desktop), listing: "Scanning" → "Scanning", then "Scanning · 12,400 files found"
- Home card (desktop), reading: "Scanning · 3,240 of 8,300 tracks" → unchanged
- Server end message for a removed folder (log and `LibraryScanFailed.errorMessage`, not shown in the apps): — → "The folder was removed"

## Files

- `src/lib/Coral.Services/ChannelWrappers/ScanChannel.cs` (Queue, IScanQueueListener)
- `src/lib/Coral.Services/Indexer/DirectoryScanner.cs` (ListFiles with count, ScanLibrary over a list)
- `src/lib/Coral.Services/LibraryService.cs`, `GpuRuntimeService.cs` (call Queue)
- `src/server/Coral.Api/ScanReporter.cs`, `ScanModels.cs` (phase, filesFound, trigger, Queued, FilesFound)
- `src/server/Coral.Api/Workers/ScanWorker.cs`, `ScheduledTasksWorker.cs`, `DirectoryEventTracker.cs`,
  `Controllers/ScanController.cs`, `Controllers/MusicFoldersController.cs`, `ServiceCollectionExtensions.cs`
- `src/tools/Coral.Cli` (list once if it is simple, else unchanged)
- `src/server/Coral.Api/openapi.json` (build output)
- `src/clients/Coral.Web/src/lib/folders.ts`, `src/pages/Settings.tsx`, `src/pages/Auth.tsx`, `src/api/schema.d.ts`,
  `e2e/mock-api.ts`, a new `e2e/folder-scan.spec.ts`
- `src/clients/Coral.Desktop/ViewModels/Settings.cs`, `SetupViewModel.cs`, `LibraryScans.cs`, `Pages.cs`,
  `ThisComputerShell.cs`, `Playback/LibraryHub.cs`, `Api/Models.g.cs`
- `docs/design/web/README.md`
- Tests below

## Tests

Server (`tests/lib/Coral.Api.Tests`, `tests/lib/Coral.Services.Tests`):
- ScanReporterTests: queued → Waiting with an event; Listing with growing `filesFound`; Reading; done. A quiet
  (scheduled) scan sends nothing before it is counted.
- ScanWorker with a real channel and test folders: two folders added at once, the second reads Waiting while the
  first scans; `GET music-folders` shows both rows right after add.
- Failed scan (unreadable folder), library removed while waiting, `ScanHeld` at dequeue: none leaves a scan in
  `GetActiveScans`, and each sends one end event.
- GPU hold: a folder added with the hold has `scanHeld: true` and no scan. After `Decline`, every read of
  `music-folders` shows it held or waiting, never neither (`ReleaseHeldScans` queues before it clears the flag). A
  held folder at start is released and reads Waiting. The `ReleasedFromHold` job runs even if dequeued before the
  flag is cleared.
- A first scan lists the folder once (a subfolder locked after the scanner's listing doesn't stop it); a first scan
  stopped after saving some files runs the delete check on the next scan; a rescan deletes a removed file; a folder
  with only skipped files still has them checked. The unreachable and unreadable tests still delete nothing.
- A file deleted between the listing and its read: the scan goes on, the file is skipped with a log line, the other
  tracks are in (a new test in `IndexerServiceTests` if none covers it).
- DirectoryScanner: the count during listing ends at the number `CountFiles` gives; a folder that can't be read still
  throws; a cancelled listing still throws; a folder that can't be reached gives an empty list, logs "is
  unreachable", and the scan deletes no tracks.
- The existing quit test (`Coral.Api.EmbeddedTests`, StopWhileScanning) still passes.

Desktop (`tests/clients/Coral.Desktop.Tests`):
- First the repro on main: Add with a fake API whose add answers before the scan starts; the row must leave "0 tracks"
  without opening the page again. It fails on main (no Watch).
- Older server: a fake API whose folders have no `phase`, `pendingScan` or `scanHeld`. After Add the row reads
  "0 tracks"; a hub scan event with the count comes and the folders answer the counted scan; the row reads
  "Scanning · 0 of 120" without opening the page again. Same for the setup step.
- Then each state on the row: Waiting to scan, Scanning, files found, n of m, track count.
- Home card (HomeScanViewTests): Waiting → files found → n of m tracks → gone; a manual rescan with nothing new shows no
  card; a file watcher scan shows none.
- Held scan on Home (fake API, a fake `TimeProvider` moved 31 s and more, many `ScanPoll`s): folders answer
  `scanHeld: true` the whole time, Home shows the card with "Waiting to scan" and never `NoMusic`. Then the answer
  (No) or the end of the download: `scanHeld` false and a waiting scan, then listing, reading, albums in. And the
  restart after the download with the app open: the host's `RestartEnded(back: true)`, then the folders answer held, then waiting,
  then scanning; Home shows "Waiting to scan", then the scan, never "Add your music". On main this test fails once
  the 30 s have passed.
- Home loads with an empty library and no scan (`NoMusic`, "Add your music"). Then a scan starts over the fake hub
  (a `Manual` scan with files, as from another client): the empty state goes, the card shows, Home follows to the
  first albums. On main the empty state stays under the card.
- Restart: a new shell and Home from nothing (no `RestartEnded`), the first folders answer has `scanHeld: true`,
  then a waiting scan, then listing. Home reads "Waiting to scan", then the scan, and never "Add your music".
- The card shows the spinner while there is no total, and the ring once there is one.
- View renders (CORAL_VIEW_OUT) of each state for the screenshots on the task.

Web e2e (`bun run e2e`, phone and desktop): each state in the Settings folder list and the setup step, from the mock
API's `music-folders` answers.

By hand: `.kiruna/scratch-api.sh` plus a generated folder of 50,000+ small audio files in /job/work. Add it, watch
the rows in the web app and the desktop render, and take screenshots of each state for the task.

Speed: time the listing of that folder with and without the counter, and a whole scan's listings on main (three)
against the branch (two), in
a small timing program in /job/work. Also the time from adding the 50,000-file folder to its first track in the
library (`GET /api/albums/recently-added` or the track count), on main and on the branch, on the same box. All
numbers go in the pull request.

## Open questions

1. GPU question: settled by the user's report. A held folder reads "Waiting to scan" on its row and on Home. If the
   app or browser is closed while the question is open, the hold lasts until the next server start, which releases it.
Settled by the user: listing once (step 6) is in. With an older server, the new desktop app no longer waits 30 s for
a scan it can't see; Home follows the scan when its hub event comes. The file watcher's `SpecificDirectory`, which
`ScanWorker` never uses, stays out of scope and its scans stay quiet.

2. A file gone between the listing and its read: no retries, one warning, and a skipped-file row the next scan
   removes. Kept as it is (step 6).
3. Coral.Web's Home has no scan card and shows "Add your music" as soon as the library is empty, also while a first
   scan runs. The task's Home card is the desktop app's, so it is not changed here.

## Measured (for the pull request)

60,001 FLAC files in 1,201 folders, warm page cache, 8 cores (`/job/work`, not in the repo):
- Listings: three before (count, delete check, scan), one on a first scan, two on a rescan.
  - main, three listings: 383–393 ms (count and scan) + 135–148 ms (delete check), about 530 ms.
  - branch, first scan, one listing: 199–247 ms.
  - branch, rescan, two listings: 199–247 ms + 135–148 ms, about 350 ms.
- The counter alone, the same listing without and with it: 171–191 ms against 176–194 ms (noise).
- Add to first track, scratch server with an empty data folder: main 23.7 s, branch 23.0 s (one listing). Both wait
  for the first batch of 2,450 tracks to be read; listing is about 0.2 s warm, so the saved listings hardly show here. On a cold or
  network drive each listing costs far more, and the branch makes one fewer.
- By hand on the branch, 480,008 files plus a second folder added at once: the second folder read "Waiting to scan";
  the first read "Scanning · 119,995 files found", then 258,695, then 407,442 (one step every 0.5 s), then
  "Scanning · 0 of 480,008" and the count went up.
