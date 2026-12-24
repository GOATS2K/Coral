# 466: Added Tracks to the sidebar: see and shuffle your whole library

## Goal

A tester with 27,000 tracks wants to shuffle the whole library. Coral can, but only under Playlists > Tracks >
Shuffle, where nobody looks. Agreed with the user:

- Home stays as it is. No Shuffle all button.
- Desktop app and wide web (the sidebar): "Tracks" gets its own sidebar row, between Albums and Playlists. It opens
  the Tracks page that exists, with Play and Shuffle at the top. The row lights while the page is open.
- Where the sidebar has the row, the Playlists page drops its Tracks card. Tablet and phone widths keep the card
  (the rail and the tab bar are full) and change nothing else.
- Shuffle on the Tracks page, with an empty "Find in tracks": up to 500 random tracks from the library, in another
  order each time, without tracks over 20 minutes and hidden tracks. It starts at once, also with 30,000 tracks.
- With text in "Find in tracks", Shuffle plays exactly the tracks shown (up to 500), long and hidden ones included.
- A click on a row: that row and the next 500 of the list, in its sort and Find, and up to 100 rows before it for
  Previous. The queue starts at the clicked row. With the shuffle button on, that row plays first. Play starts at the
  first row.
- The queue holds at most 600 tracks (500 from the row on), from one request, and is never refilled. After the last one it ends like any
  queue (Autoplay goes on as now). Play on takes them along.
- The Tracks page opens quickly and scrolls smoothly with 30,000 tracks.

## Today

- Web `Tracks()` (`pages/Library.tsx`) and Desktop `TracksPageViewModel` (`ViewModels/LibraryPages.cs`) load
  `GET /api/tracks`: every `TrackDto`, about 1.1 KB each (596 tracks are 680 KB on the coral service, so 30,000 are
  about 34 MB). Sort and Find run in the client. The web shows 200 rows and adds 200 as you scroll
  (`useWindowed`). Desktop uses a `VirtualizingStackPanel`.
- Play and Shuffle put the whole shown list in the queue. Shuffle shuffles in the client. The queue then goes to the
  Play on hub in full on every change.

At 30,000 tracks the page waits for 34 MB before it shows a row, and Shuffle sends a 30,000-item queue to the hub.

## What changes

### 1. Sidebar row and Playlists card (UI, done on this branch for review)

- Web `ui/Shell.tsx`: `sideNav` adds `{ to: '/tracks', label: 'Tracks', Icon: I.Tracks }` after Albums for the
  sidebar only. The rail and the tab bar keep `nav`. `ui/icons.tsx`: `Tracks`, the note glyph with the nav icons'
  active stroke.
- Web `pages/Playlists.tsx` + `index.css`: the Tracks tile gets `tracks-tile` and is hidden at 1024 and wider,
  where the sidebar shows.
- Desktop `Views/MainWindow.axaml`: a Tracks nav row (`Icons.Note`, `GoTracksCommand`) between Albums and Playlists,
  lit by the new `NavSection.Tracks`. `TracksPageViewModel.Section` returns it.
- Desktop `PlaylistsView.axaml` / `LibraryCard.SidebarRow`: the Tracks card shows only in the tablet window.

### 2. A paged track list (server)

`GET /api/tracks/page?sort=title|artist|album&find=<text>&offset=0&limit=200` (new, `TracksController`)

- Answer `TrackPageDto { int Total; List<SimpleTrackDto> Tracks }`.
- The order must stay the web's today: `localeCompare` with `sensitivity: 'base'` and `numeric: true` (accents and
  case ignored, "2" before "10"). SQLite's NOCASE and BINARY can't do that. So SQLite returns only the sort keys
  (id, title, artist line, album name) for all tracks, and C# sorts them in memory with a `CompareInfo` comparer:
  `CompareOptions.IgnoreCase | IgnoreNonSpace | IgnoreKanaType | IgnoreWidth | NumericOrdering`. Ties by title.
  Find filters the same keys in memory (accent- and case-insensitive `IndexOf`, as `toLowerCase().includes` today,
  plus accents). Then full rows load for the 200 ids of the page only.
- A test pins the order on names with accents, case and numbers against the web's current order. Desktop sorts
  with its own comparer today; it gets the server's order.
- `SimpleTrackDto` is the row's data (about half a `TrackDto`). A page of 200 is about 100 KB.
- `limit` is 1 to 200.
- `GET /api/tracks` stays for other callers.

### 3. Shuffle (server)

`GET /api/tracks/shuffle?find=<text>&limit=500` (new) answers up to `limit` (1 to 500) tracks in random order. No
`find`: SQLite picks them (`ORDER BY random()`), without `DurationInSeconds > 1200` and the user's `ExcludedTracks`.
With `find`: exactly the track page's matches, shuffled in memory. No seed, no cursor. `/api/tracks/page` takes a
`limit` up to 600 (100 before a row and 500 from it).

Both endpoints live in `LibraryService`, with a minor version bump (2.3.0), `openapi.json`, `bun generate-client` and
`generate-models.py`.

**Measured without a cache** (30,000 tracks, Release build): a page took 0.5 to 0.75 s, almost all of it loading the
sort keys. So `TrackListCache` keeps the keys in memory for 30 s. A scan empties it when its tracks are saved
(`IndexingFinished`, before the apps hear it) and when it ends (`ScanReporter`). Keys from a load that began before
a clear are never used (a version counter). With it a page takes 0.11 to 0.18 s. No triggers, no migration.

### 4. The Tracks page in the clients

- The page loads 200 rows at a time (web: a sentinel; desktop: a row for every track from the start, each page loads
  when its rows show, so the scroll bar is the whole library's and #469's tests still scroll 30,000 tracks).
- Shuffle and a row click each make one request and play its answer. An answer that arrives after the user started
  something else (another Tracks click, or any play that replaced the queue) is dropped.
- A request that fails shows a toast, as other failed actions do.
- Desktop offline: Shuffle uses the downloaded tracks with the same rules. The page lists downloaded tracks only.

### 5. Play on

The hub took messages up to SignalR's default of 32 KB; a 500-entry queue report is about 65 KB and closed the
connection. The hub now takes up to 1 MB. Nothing else changes for Play on.

### 6. Design rules

`docs/design/web/README.md` (done on this branch): the sidebar's nav rows, a Tracks row line, the Playlists tiles
(Tracks left out where the sidebar shows), the Tracks page's Shuffle rules and 30,000-track speed, and the offline
Playlists line. To add: Shuffle with Find text plays exactly what is shown, and a row click goes on through the whole
list.

### Copy

- — → "Tracks" (sidebar row label, web and desktop)
- — → "Can’t shuffle. Try again." (web toast, Shuffle on Tracks fails)
- — → "Can’t play. Try again." (web toast, a row or Play on Tracks fails)

No other new lines. The Tracks page keeps its copy.

## Files

- Server: `TrackListDtos.cs`, `LibraryService`, `TrackListing.cs` (`TrackListOrder`, `TrackListCache`),
  `TracksController`, `ScanReporter`, `CoralServer.cs` (hub size), `openapi.json`, `VERSION`.
- Web: `ui/Shell.tsx`, `ui/icons.tsx`, `pages/Playlists.tsx`, `pages/Library.tsx`, `ui/Library.tsx`,
  `lib/windowed.tsx`, `index.css`, `api/schema.d.ts`, `e2e/mock-api.ts`, `e2e/tracks.spec.ts`.
- Desktop: `MainWindow.axaml`, `PlaylistsView.axaml`, `TracksView.axaml(.cs)`, `PageViewModel.cs`, `Pages.cs`,
  `LibraryPages.cs`, `Rows.cs`, `CoralApi.cs`, `Models.g.cs`.
- `docs/design/web/README.md`.

## Designs (screenshots on the task)

Kept under the earlier titles, so they replace the Home shots:

- Web at desktop width and the desktop app, dark and light: the Tracks page with its sidebar row lit, and Playlists
  without the Tracks card. Before from the base branch.
- Web phone, dark and light: Playlists keeps its Tracks card.

All from the coral service (`$KIRUNA_SERVICE_CORAL_URL`): web through `bun dev`, desktop through
`RealServer.SignIn()` in a headless view test. In the build, a scratch Coral.Api on a folder that links the test
library about 50 times (about 30,000 tracks, symlinks in /job/work) is used for the large-library shot of the Tracks
page and its timings.

## Tests

No time limits in tests. The rules a user notices:
- Server: the page's order matches the web's `localeCompare` (accents, case, numbers), offset, total and Find;
  Shuffle leaves out long and the user's hidden tracks, gives another order each time, and with Find plays exactly
  the matches.
- Web e2e and Desktop: the sidebar row and the Playlists card; paging; Shuffle plays 500 without long tracks; with
  Find exactly what is shown; a row plays the next 500 from there; with shuffle on they are shuffled; an album started
  while the answer loads keeps its own queue. Desktop also: offline Shuffle. #469's ScrollBarTests answer the page
  call with slices of their 30,000 tracks (`Make.ServeTracks`).

### Measured by hand, for the report

On a scratch Coral.Api with 30,000 tracks (the test library's 300 tracks copied 100 times in a copy of its
database, so nothing is scanned or analysed again), before (main) and after (this branch), web and desktop, median of
6 runs:

- time until the first row of the Tracks page shows;
- time from the Shuffle click until the first track plays.

Also by hand: two Shuffles give two orders; scrolling stays smooth; a Shuffle moved to a second web tab with Play on
holds its 500 tracks there (the iPhone itself needs a Mac).

## Open questions (my picks, unless you say otherwise)

1. When every track has played, the queue ends (autoplay then goes on if it is on).
2. Shuffle mode stays off on start, since the server gives a random order.
3. Wide web keeps the Playlists tiles in 3 columns, so the third stays empty. Two wider tiles is the other choice.
4. A queue from Tracks ends after its 500 tracks, also after Play on. #467 can go further.
