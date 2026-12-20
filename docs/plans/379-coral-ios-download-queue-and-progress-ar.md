# 379: Coral.iOS, work out the download queue and progress once per change

## Goal

The download queue, each item's counts and its bytes on the phone are worked out once per change to the downloads
(an item added, removed or replanned, or a file landing), not on every redraw. `isOnDisk` builds no URL.
`DownloadPill.body` and the other progress views do the same small amount of work per redraw, however many tracks
are downloaded.

## What happens now

- `DownloadPill.body` (`Coral/UI/DownloadProgressViews.swift:14`) reads `downloads.queue.first` and `isActive(_:)`.
  `DownloadPillLabel` reads `progress(_:)` on every tick (4 a second since #375). There is one pill per library
  tab (`HubView`).
- `queue` (`Coral/Player/Downloads.swift:209`) walks every item and every entry, and calls `isOnDisk` per entry.
- `counts(_:)` (line 174) walks the item's entries and calls `isOnDisk` per entry. `progress(_:)` (line 188)
  calls `counts`, walks the entries again with `isOnDisk`, and then walks them a third time for the downloading
  track. `downloading` and `done` call `counts` for every item.
- `isOnDisk` (line 146) is `local(e.track.id) == file(e)`. `file(e)` builds the URL with `URL.appending(path:)`,
  so every call parses a URL string (`RFC3986Parser`, ~480 samples in 30 s on main).
- `isActive(_:)` (line 200) walks the item's entries to find the downloading track.
- The same calls run in `DownloadCircle` (album, artist and playlist pages), the Downloads page
  (`downloading`, `done`, `counts`, `size`), `LiveDownloads` (once a second) and the runner's `nextEntry`.

## What changes

All in `Coral/Player/Downloads.swift`, with the same names and signatures for callers.

1. **`isOnDisk` compares strings.** The local index (`Downloads.index(_:exists:)`, built once per change to
   `items` or `onDisk`) also keeps each track's container on the phone (`[trackId: container]`).
   `isOnDisk(e)` becomes "the container on the phone for this track is `e.container ?? "audio"`". This gives the
   same answer as now (the file the index found for the track is this entry's file), with no URL.
   URLs are built only while the index is built, once per change, for `local(_:)`.
2. **One summary per change.** The same pass that builds the local index builds a `Summary` (a plain struct,
   `@ObservationIgnored`, cleared with the index in the `didSet` of `items` and `onDisk`, as `localIndex` is now):
   - per item id: its `Counts` (done, total, preparing, failed), its bytes on the phone, its total bytes, and
     the set of its track ids;
   - `queue`, `downloading` and `done`, in the same order as now.
   Reading any of them first reads `items` and `onDisk`, so views still redraw when those change.
3. **The public calls read the summary:**
   - `queue`, `downloading`, `done`: the cached lists.
   - `counts(_:)`, `size(_:)`: one dictionary lookup. An item that is not in `items` (a stale copy) falls back to
     today's walk, so the answer stays right.
   - `isActive(_:)`: `downloadingTrack` in the item's track set.
   - `progress(_:)`: the cached counts and bytes, plus `transfer.bytes` when the item is active. No loop.
4. **No view changes needed.** `DownloadPill`, `DownloadPillLabel`, `DownloadCircle`, `DownloadingRing`,
   `DownloadingProgress`, the Downloads page and `LiveDownloads` keep their code. Each redraw now costs a few
   lookups. The pill's outer part still redraws once per file, and its label 4 times a second.
5. **The `design(...)` hook** builds the summary from its fake files, as it builds the index now.

Copy: no line changes (— no new copy).

## Files

- `src/clients/Coral.iOS/Coral/Player/Downloads.swift`: the container map, `Summary`, and the reads above.
- `src/clients/Coral.iOS/CoralTests/DownloadProgressTests.swift`: new unit tests (below).
- `src/clients/Coral.iOS/Coral/UI/DownloadsView.swift`: the Downloading row's status line moves out of
  `DownloadsPage` into `downloadStatus(_:_:_:active:)`, so the "Queue" preview builds its rows with the page's
  own lines. The lines are the same.
- `src/clients/Coral.iOS/Coral/UI/DownloadProgressViews.swift`: one more design case and `#Preview`, "Queue": an
  item downloading, one waiting and one that failed, in the pill and the Downloading list. Its rows use the
  page's existing status lines.
- `src/clients/Coral.iOS/CoralTests/Shots/ShotCases.swift`: a shot case for that state.
- This plan, updated to match the build.

## How I test it

- **Unit tests** (CoralTests, fake data through `design(...)`):
  - `isOnDisk` matches the old answer, including a track in two downloads with two containers where only one
    file is on the phone.
  - `queue` keeps the order and the filters of today: no job yet, failed or unavailable tracks, a track with an
    error, a finished item.
  - `counts`, `progress`, `size`, `downloading` and `done` give the same values as the old walk on a mixed set.
  - The summary is built once: a `#if DEBUG` build counter stays at 1 over 1,000 reads of `queue`, `progress`
    and `isActive`, and goes to 2 after a change to the items or a file landing.
  - A timing test: 28,742 fake tracks in 20 items, 1,000 reads of `queue.first` + `progress` + `isActive` (what
    the pill does per redraw). Run on main (the test copied into a `kiruna-main-checkout` copy, never committed)
    and on this branch, to give a per-redraw cost before and after.
- **Main-thread numbers, before and after.** Release build on this task's simulator, main vs this branch, the
  same setup as #375 (`DownloadMeter` is on main now, so both runs log the same lines): a password user on the
  coral service, a playlist of the first 8 albums, a TCP proxy that limits each connection to 8 MB/s, and an
  uncommitted UI test that starts the download and stays 40 s on the playlist page, then 40 s on the Playlists
  page with the pill. The meter gives progress updates and main-thread CPU per 10 s. I will also try `sample`
  for the `RFC3986Parser` count. If the sandbox still blocks it (gap host-sandbox-blocks-sample), the meter and
  the timing test give the numbers.
- **Screenshots:** the `#Preview`s / shot cases (Downloading, Waiting, Last track, Queue), light and dark; and the
  simulator against the coral service (`scripts/test-server.sh`) with real music: a library tab with the pill,
  the playlist page's circle, and Settings › Downloads while it runs.
- Existing CoralTests and the download UI smoke test (`testDownloadAlbum`) still pass.

## Results

- **Per redraw** (`DownloadSummaryTests.testPillReadsAgainstALargeLibrary`, 28,760 fake tracks in 20 downloads,
  1,000 pill reads, Debug, simulator): main **485 ms**, this branch **0.8 ms**. That is about 485 µs per pill
  redraw on main and under 1 µs here.
- **Main thread during a download** (`DownloadMeter`, 194-track playlist through the 8 MB/s proxy). The average of
  the three steady 10 s windows on each page:

  | Page | main | this branch |
  |---|---|---|
  | Playlist page (circle and rows) | 18.1% | 12.9% |
  | Playlists page (pill) | 10.9% | 6.0% |

  The windows with a page change (60–80%) include the UI test's own accessibility queries, so they are left out.
  The 194-track library is small. The gap grows with the number of downloaded tracks (see the timing test).
- Build for these runs: `-configuration Release ENABLE_TESTABILITY=YES SWIFT_ACTIVE_COMPILATION_CONDITIONS=DEBUG`.
  CoralTests uses `@testable` and `#if DEBUG` types, so a plain Release `build-for-testing` fails. The code is
  optimized (-O, whole module) as in Release, and the DEBUG flag lets the UI test sign in with a token.
- `sample` was not run (gap host-sandbox-blocks-sample).

## Open questions

- With 28,742 tracks on the phone, the one rebuild per file still walks every entry and checks each file.
  At one file a second that is small next to today's cost per redraw. One directory listing in place of a file
  check per track would make it cheaper. I leave it out unless the numbers show it matters. Task 382 (SQLite)
  changes how downloads are stored.
- `save()` still writes index.json on the main thread once per file. Left for 382, as in #375.
