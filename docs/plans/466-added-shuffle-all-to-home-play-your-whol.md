# 466: Added Tracks to the sidebar: see and shuffle your whole library

## Goal

A tester with 27,000 tracks wants to shuffle the whole library. Coral can, but only under Playlists > Tracks >
Shuffle, where nobody looks. Agreed with the user:

- Home stays as it is. No Shuffle all button.
- Desktop app and wide web (the sidebar): "Tracks" gets its own sidebar row, between Albums and Playlists. It opens
  the Tracks page that exists, with Play and Shuffle at the top. The row lights while the page is open.
- Where the sidebar has the row, the Playlists page drops its Tracks card. Tablet and phone widths keep the card
  (the rail and the tab bar are full) and change nothing else.
- Shuffle on the Tracks page, with an empty "Find in tracks":
  - starts at once, also with 30,000 tracks;
  - gives a new order every time;
  - plays no track twice before all have played;
  - leaves out tracks over 20 minutes and the user's hidden tracks.
- With text in "Find in tracks", Shuffle plays exactly the tracks shown, also tracks over 20 minutes and hidden
  ones in the list. The 20-minute and hidden rules are only for the empty field.
- A click on a row plays from that row and goes on through the whole list in the same sort and Find, also past the
  rows that are loaded.
- A queue started on web or desktop and moved to another device with Play on takes the next 500 tracks along
  (about 30 hours).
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

### 3. Shuffle all (server)

The order is a keyed hash: each track's place is `hash(seed, trackId)`, sorted. The server keeps no state.

`GET /api/tracks/shuffle?seed=<guid>&after=<trackId>&find=<text>&limit=50` (new)

- No `seed`: the server picks a new one, so each Shuffle has a new order. The answer always holds it.
- `after`: the cursor. The server returns the tracks whose key is above the cursor's key, so no track comes twice in
  one run. Tracks added during a run that land after the cursor still play. A deleted cursor track still has a key.
- Answer `ShuffleDto { Guid Seed; List<SimpleTrackDto> Tracks }`. An empty list means every track has played.
- No `find`: leaves out `DurationInSeconds > 1200` and the user's `ExcludedTracks` (its query filter makes them the
  user's).
- `find`: exactly the tracks the page shows for that text (the track page's Find rule), long and hidden ones
  included. The order and the paging stay the same.
- Each page reads only ids from SQLite, hashes them in memory (SplitMix64's mix of seed and id, ties by id, in a
  static `ShuffleOrder` class; no new package) and loads full rows for the tracks it returns. `limit` is 1 to 200
  (default 50).

### 3b. The list's keys stay in memory (found in the build)

Loading and sorting the keys of 30,000 tracks took 0.5 to 1 s per request, and every page and every Find shuffle
needs them. So `TrackListCache` (a singleton) keeps the keys and the sorted lists (3 sorts, up to 32 Find texts) as one
immutable snapshot, swapped in one step. A migration adds a `TrackListVersion` table and SQLite triggers that raise it
on every change the list sorts or finds on (tracks added, removed, renamed or moved to another album, albums and
artists renamed, credits). Triggers count every way of writing: EF, `ExecuteUpdate` and bulk inserts. A page reads the
version (one row) and loads the keys again only when it changed.

Both endpoints live in `LibraryService`. They add to the API: a minor version bump in `VERSION`, `openapi.json`
from the build, `bun generate-client`, and `generate-models.py` for Desktop. #468 is in main (2.2.0), so this branch
sets 2.3.0. The branch re-checks `VERSION` after each merge of main.

### 4. The Tracks page in the clients

- The page loads the first page of 200 and the total ("30,412 tracks"). Web: the next page as you scroll near the
  end (a sentinel, as `useWindowed`). Desktop: the list has a row for every track from the start, so the scroll bar is
  the whole library's (#469's tests need it). A row whose page hasn't loaded is empty, and its page loads when the row
  is shown. A new sort or Find text starts again from offset 0, with Find debounced 250 ms. The count line stays the
  library's.
- **Shuffle, empty field:** asks `/api/tracks/shuffle` for the first 50 and plays them, with the `Tracks` context (the
  hub has no id for it). Shuffle mode stays off: the order already is random. Then the player fills the queue to 500 tracks
  after the playing one, 200 at a time. When fewer than 450 are ahead, it asks for the next ones and fills back to
  500. Any other play stops this. Autoplay runs only once the server's list is empty.
- **Shuffle, with Find text:** the same server shuffle with `find`, so it starts at once also when one letter
  matches nearly every track. It plays exactly the tracks shown, long and hidden ones included.
- **A click on a row** (and Play, which is a click on the first row): the queue gets that row and the loaded rows
  after it, at most 50, and plays at once. Then it fills to 500 ahead from `/api/tracks/page` at the next offset, in
  the same sort and Find, and tops up the same way as Shuffle until the list ends. The queue never holds more than
  501 tracks, so the hub never gets 30,000 items.
- Web: `player/libraryQueue.ts` (new) holds the source (the next tracks of the shuffle or of the list) and the
  top-up, and runs after each track change (it subscribes to the playing index; `engine.ts` doesn't change). Desktop:
  the same in `Playback/LibraryQueue.cs` (new), on the Player's `QueueChanged`.
- **A click on a row with the shuffle button on:** the clicked track plays first, then the server's shuffle for this
  Find text (a new seed, the clicked track left out), so the whole list plays in random order. With an empty field
  that shuffle follows the Shuffle rule (no tracks over 20 minutes, no hidden tracks).
- A source ends when another play replaces the queue (its last entry leaves the queue). The top-up checks this after
  every answer, before it adds anything, so an album started while the next tracks load keeps only its own tracks.
  Shuffle also doesn't start when another play began while its first tracks loaded.
- Started while this device controls another one with Play on: the next 450 go there once, as Add to queue, so that
  device also has 500.
- Desktop doesn't keep page and shuffle answers in its offline cache (each seed and Find text is a new address).
- Turning the shuffle button on while a list already plays shuffles the queued tracks, as today, and the top-up goes
  on in list order after them.

### 5. Play on

No top-up on the server: no change in `PlaybackCoordinator`, no `Source` field.

- Found in the build: the hub took messages up to SignalR's default of 32 KB, and a queue report is about 130 bytes
  per entry. A 501-entry queue closed the connection (on main, any queue over about 250 entries did). The hub now
  takes up to 1 MB (about 7,500 entries).

- The 500 tracks ahead (section 4) are in the queue the hub already has. A queue moved to another device with Play
  on takes them along, about 30 hours of music. The new device plays them and stops at their end.
- The device that started the queue tops up only while it is the player.
- #467 can make a later queue go on past those 500.

### 5b. Offline

- Desktop offline: Shuffle uses the downloaded tracks, with the same rules: no tracks over 20 minutes, no hidden
  tracks (the cached `ExcludedTracks()` list). The page lists downloaded tracks only, as today.

### 6. Design rules

`docs/design/web/README.md` (done on this branch): the sidebar's nav rows, a Tracks row line, the Playlists tiles
(Tracks left out where the sidebar shows), the Tracks page's Shuffle rules and 30,000-track speed, and the offline
Playlists line. To add: Shuffle with Find text plays exactly what is shown, and a row click goes on through the whole
list.

### Copy

- — → "Tracks" (sidebar row label, web and desktop)

No other new lines. The Tracks page keeps its copy.

## Files

- `src/lib/Coral.Dto`: `ShuffleDto`, `TrackPageDto`.
- `src/lib/Coral.Services`: `LibraryService.GetTrackPage`, `GetShuffle`; `TrackListing.cs` (`TrackListOrder`,
  `ShuffleOrder`, `TrackListCache`).
- `src/lib/Coral.Database`: `TrackListVersion.cs` and its migration.
- `src/server/Coral.Api`: `TracksController`, `CoralServer.cs` (the hub's message size), `openapi.json` (build
  output), `VERSION`.
- `src/clients/Coral.Web`: `ui/Shell.tsx`, `ui/icons.tsx`, `pages/Playlists.tsx`, `pages/Library.tsx` (Tracks),
  `index.css`, `ui/Library.tsx`, `lib/windowed.tsx`, `player/libraryQueue.ts`, `api/schema.d.ts`, `e2e/mock-api.ts`,
  `e2e/tracks.spec.ts`.
- `src/clients/Coral.Desktop`: `Views/MainWindow.axaml`, `Views/PlaylistsView.axaml`, `Views/TracksView.axaml(.cs)`,
  `ViewModels/PageViewModel.cs`, `ViewModels/Pages.cs`, `ViewModels/LibraryPages.cs`, `ViewModels/Rows.cs`,
  `ViewModels/ShellViewModel.cs`, `Playback/LibraryQueue.cs`, `Api/CoralApi.cs`, `Api/Models.g.cs`.
- `docs/design/web/README.md`.
- Tests in `tests/lib/Coral.Services.Tests` and `tests/clients/Coral.Desktop.Tests`.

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

No time limits in tests. Speed is measured by hand (below).

- `tests/lib/Coral.Services.Tests`, in-memory SQLite:
  - Shuffle, empty field: paging gives every eligible track once; long and hidden tracks stay out, another user's
    hidden tracks don't; two seeds give two orders; the same seed and cursor give the same page; a track added after
    the cursor plays; a deleted cursor still pages.
  - Shuffle with `find`: exactly the page's matches, long and hidden ones included, each once.
  - Track page: the three sorts and Find match the web's `localeCompare` order (accents, case, numbers); offset and
    total.
  - The kept keys change with the library: a rename by `ExecuteUpdate`, an artist renamed, a track added and one
    deleted.
- Coral.Web e2e (`e2e/tracks.spec.ts`, routes added to `mock-api.ts`): the sidebar row opens Tracks and lights; the
  Playlists card is hidden at desktop width and shown on the phone; Shuffle plays at once, fills to 500 ahead and tops up; Shuffle
  with Find text plays exactly the matches; a row click plays from that row and fills past the loaded rows;
  scrolling loads the next page.
- Web e2e and Coral.Desktop.Tests: an album started while the next page is held, or while Shuffle's first tracks are
  held, keeps only its own tracks; with shuffle on, a row click plays that track first and then the list out of order.
- Coral.Desktop.Tests: the sidebar row lights on Tracks; the Playlists card shows only in the tablet window; Player
  fills to 500 ahead and tops up, for shuffle and list; offline Shuffle with an empty field leaves out long and hidden downloads, with Find
  text it plays what is shown.
- #469's `ScrollBarTests` (in main) drive the Desktop Tracks page with a fake API of 30,000 tracks. Their fake now
  answers the page call (`Make.ServeTracks`: slices of the same 30,000 by offset and limit, with the total), so the
  tests still scroll a 30,000-track page and the scroll bar sizes from the total.

### Measured by hand, for the report

On a scratch Coral.Api with 30,000 tracks (the test library's 300 tracks copied 100 times in a copy of its
database, so nothing is scanned or analysed again), before (main) and after (this branch), web and desktop, median of
6 runs:

- time until the first row of the Tracks page shows;
- time from the Shuffle click until the first track plays.

Also by hand: two Shuffles give two orders; scrolling stays smooth; a Shuffle moved to a second web tab with Play on
holds 500 tracks ahead there (the iPhone itself needs a Mac).

## Open questions (my picks, unless you say otherwise)

1. When every track has played, the queue ends (autoplay then goes on if it is on).
2. Shuffle mode stays off on start, since the server gives a random order.
3. Wide web keeps the Playlists tiles in 3 columns, so the third stays empty. Two wider tiles is the other choice.
4. A queue moved with Play on ends after the 500 tracks it took along. #467 can go further.
