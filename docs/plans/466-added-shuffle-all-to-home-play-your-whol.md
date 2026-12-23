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
- A queue started on web or desktop and moved to an iPhone with Play on goes on past the first 50 tracks.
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
- Each page reads only ids from SQLite, hashes them in memory (`XxHash64` of seed and id, ties by id, in a static
  `ShuffleOrder` class) and loads full rows for the 50 it returns.

Both endpoints live in `LibraryService`. They add to the API: a minor version bump in `VERSION`, `openapi.json`
from the build, `bun generate-client`, and `generate-models.py` for Desktop. The bump is one minor above the
`VERSION` on main when this merges: #468 raises it from 2.1.0 to 2.2.0, so if #468 is in first this branch merges
main and sets 2.3.0. The CI version check compares with the last `v*` tag, so the branch re-checks `VERSION` after
each merge of main.

### 4. The Tracks page in the clients

- The page loads the first page of 200 and the total ("30,412 tracks"), then the next page as you scroll near the end
  (the web's `useWindowed` sentinel, Desktop's scroll position). A new sort or Find text starts again from offset 0,
  with Find debounced 250 ms.
- **Shuffle, empty field:** asks `/api/tracks/shuffle` for the first 50 and plays them, with the `Tracks` context and
  `Id` = the seed. Shuffle mode stays off: the order already is random. When the playing track is 5 or fewer from the
  end, the player asks for the next 50 and appends them. Any other play stops this. Autoplay runs only once the
  server's list is empty.
- **Shuffle, with Find text:** the same server shuffle with `find`, so it starts at once also when one letter
  matches nearly every track. It plays exactly the tracks shown, long and hidden ones included.
- **A click on a row** (and Play, which is a click on the first row): the queue gets that row and the loaded rows
  after it, at most 50. Near the end it tops up from `/api/tracks/page` at the next offset, in the same sort and Find,
  until the list ends. The queue never holds more than it needs, so the hub never gets 30,000 items.
- Web: `player/libraryQueue.ts` (new) holds the source (`shuffle`: seed, find, cursor; or `list`: sort, find, next
  offset) and the top-up. `player/engine.ts` calls it after each track change. Desktop: the same in
  `Playback/Player.cs`, beside `LineUpAuto`.
- Turning the shuffle button on during a list source shuffles the queued tracks, as today, and the top-up goes on in
  list order after them.

### 5. Play on: the server keeps the queue going

The iPhone app can't fetch the next tracks itself (that is #467). It doesn't need to: it already runs the hub's
`AddToQueue` command with the tracks the server fills in (`RemoteControl+Playing.swift`). So the server tops up for
any player that doesn't do it itself.

- `PlaybackStateReportDto` gets an optional `Source` (`LibrarySourceDto`: kind shuffle or list, seed, sort, find,
  cursor track id or next offset). Web and desktop send it while their queue comes from the library. Older apps
  and iOS send nothing; the field is optional, so nothing breaks. `PlaybackStateDto` (sent to every app) gets no
  new field, and no enum gets a new value (Desktop and iOS decode `PlaybackContextKind` strictly).
- `PlaybackSessions` keeps the session's last source. A report with a source replaces it. It ends when the queue
  is replaced: the server forgets it once the reported queue no longer holds the source's last track.
- When the active player reports without a source, the session has one, and the current item is 5 or fewer from
  the queue's end, `PlaybackCoordinator` loads the next tracks (a service scope with the user's id set, so the
  hidden-tracks filter applies) and sends `ExecuteCommand` `AddToQueue` with `TrackIds` and `Tracks` to that player.
  It sends one top-up at a time, and the next only after a queue report holds it.
- So a queue moved from web or desktop to an iPhone, or to a web or desktop that has no source, goes on. The device
  that started the queue keeps topping up itself, also while the hub is away.
- Remote control from web or desktop (playing on an iPhone from the start): the remote's `PlayTracks` command gets
  the same optional `Source`. The server keeps it when it routes the command and tops up from then on. The iPhone
  ignores the field it doesn't know.
- iOS needs no change for this. #467 can make the iPhone fetch on its own and send `Source` too.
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

- `src/lib/Coral.Dto`: `ShuffleDto`, `TrackPageDto`, `LibrarySourceDto`, `PlaybackStateReportDto.Source`.
- `src/lib/Coral.Services`: `LibraryService.GetTrackPage`, `GetShuffle`, `ShuffleOrder`;
  `RemoteControl/PlaybackSessions.cs` (the source and when to top up).
- `src/server/Coral.Api/RemoteControl`: `PlaybackCoordinator` (loads and sends the top-up), `PlaybackHub`.
- `src/lib/Coral.Dto`: `PlaybackCommandDto.Source` too.
- `src/lib/Coral.Database`: a migration for sort indexes, only if needed.
- `src/server/Coral.Api`: `TracksController`, `openapi.json` (build output), `VERSION`.
- `src/clients/Coral.Web`: `ui/Shell.tsx`, `ui/icons.tsx`, `pages/Playlists.tsx`, `pages/Library.tsx` (Tracks),
  `index.css`, `player/libraryQueue.ts`, `player/engine.ts`, `api/schema.d.ts`, `e2e/mock-api.ts`, `e2e/tracks.spec.ts`.
- `src/clients/Coral.Desktop`: `Views/MainWindow.axaml`, `Views/PlaylistsView.axaml`, `ViewModels/PageViewModel.cs`,
  `ViewModels/Pages.cs`, `ViewModels/LibraryPages.cs`, `Playback/Player.cs`, `Api/CoralApi.cs`, `Api/Models.g.cs`.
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
  - `PlaybackSessions`: a report with a source keeps it; a replaced queue drops it; an active player without a source
    near the queue's end gets one `AddToQueue` with the next tracks, and no second one before its queue report; a
    player that sends a source gets none; a `PlayTracks` command with a source sets it.
- `tests/lib/Coral.Api.EmbeddedTests` or the hub's tests: a top-up `AddToQueue` reaches the player with `Tracks`
  filled in, with the user's hidden tracks left out.
- Coral.Web e2e (`e2e/tracks.spec.ts`, routes added to `mock-api.ts`): the sidebar row opens Tracks and lights; the
  Playlists card is hidden at desktop width and shown on the phone; Shuffle plays and tops up near the end; Shuffle
  with Find text plays exactly the matches; a row click plays from that row and tops up past the loaded rows;
  scrolling loads the next page.
- Coral.Desktop.Tests: the sidebar row lights on Tracks; the Playlists card shows only in the tablet window; Player
  top-up for shuffle and list; offline Shuffle with an empty field leaves out long and hidden downloads, with Find
  text it plays what is shown.
- #469's `ScrollBarTests` (if merged first, else when #469 rebases on this) drive the Desktop Tracks page with a
  fake API that returns 30,000 tracks from today's full track list. This plan updates that fake to answer the new
  page call (slices of the same 30,000 tracks by offset and limit, sort and Find applied) with the total of 30,000,
  so the tests still scroll a 30,000-track page and the scroll bar sizes from the total.

### Measured by hand, for the report

On a scratch Coral.Api with about 30,000 tracks (the test library linked about 50 times, symlinks in /job/work),
before (main) and after (this branch), web and desktop, median of 5:

- time until the first row of the Tracks page shows;
- time from the Shuffle click until the first track plays.

Also by hand: two Shuffles give two orders; scrolling stays smooth; a Shuffle moved to another device with Play on
goes on past 50 tracks (a second web tab with no source stands in for the iPhone; the iPhone itself needs a Mac).

## Open questions (my picks, unless you say otherwise)

1. When every track has played, the queue ends (autoplay then goes on if it is on).
2. Shuffle mode stays off on start, since the server gives a random order.
3. Wide web keeps the Playlists tiles in 3 columns, so the third stays empty. Two wider tiles is the other choice.
4. The iPhone gets its top-ups from the server. If that can't work for a case, the report says so and #467 takes it.
