# 385 Coral.iOS: library lists are computed once, not in every render

## Goal

Tracks, Albums, Home and playlist pages compute their lists once, when an input changes (the data, the sort, the
filter or the search text). `body` only reads them. This follows `docs/ios-code-rules.md` (Views, State,
Concurrency) and the pattern task 381 set with `ArtistIndex`: a model in `Coral/App` builds the result, a cache keyed
by the inputs, a DEBUG `builds` counter for tests.

Done when:
- Typing in "Find in tracks" with a library of about 28,700 tracks stays smooth.
- Opening Tracks has no main-thread stall from sorting.
- A track change does not re-sort Home's or the Albums tab's lists.
- Unit tests cover the grouping and the sorts, with ties and names that go under #.
- No screen looks different. No copy changes.

## What is wrong today (main at 0ef84247)

1. **Tracks** (`UI/CollectionPages.swift`):
   - `TracksView.body` calls `filtered` and `groups` on every render, so on each keystroke.
   - `filtered` sorts (Artist sort) and folds every track twice (`ArtistGroups.letter` in two `filter`s), then
     searches 3 fields with `localizedStandardContains`.
   - `groups(_:by:)` rebuilds the last group's array for every track: quadratic.
   - `LibraryTracks.loadTracks` maps and sorts all tracks by title on the main actor.
   - `LibraryTracks.shown` sorts the downloaded tracks on every read.
   - `LibraryTracks` is a model in a `UI` file, and the file is past 500 lines.
2. **Albums tab** (`UI/LibraryTabs.swift:170`): `sorted(...)` sorts every album with locale compares in `body`, and
   Downloaded only filters them there. With "Recently played" it reads `app.history`, so every track start re-sorts.
3. **Home** (`UI/HubView.swift`):
   - `favourites` filters all artists and sorts them by play count in `body`. Offline it also filters all albums
     and all artists by downloads.
   - `body` reads `app.history` (Favourites and `.task(id: app.history.lastAlbum)`). `history` is one struct that
     changes at every track start, so Home rebuilds then.
4. **`AppModel.artistCover`** (`App/AppModel.swift:513`) searches all artists, once per artist row (Favourites,
   `Components.swift:101`, Search). The artist page does the same search for its releases (`LibraryPages.swift:402`).
5. **Playlist pages** (`UI/PlaylistViews.swift:407`, `:423`) sort the entries by position in `body`. The Playlists tab
   sorts its summaries in `body` (`:22`).
6. **Recently added** (`CollectionPages.swift`, `RecentlyAddedView.body`) filters every album in `body`. Found while
   reading; same rule, so it is in this task. (While building: `createdAt` is never nil, so the filter kept every
   album. The page now reads `app.albums`.)
7. **Found while building: wrong rows after a search.** Tracks keyed its rows by their place in the list. After a
   search, SwiftUI kept rows from the full list in places: on main, "tone" shows "Buggin' Out" and "Butter" under
   K and N. Rows are now keyed by track (`TrackList.rows`), so they show the matches.

## What changes

### Tracks: `LibraryTracks` and a new `TrackList`

- Move `LibraryTracks` to **`Coral/App/LibraryTracks.swift`** (new file).
- **`struct TrackList: Sendable, Equatable`** (same file) is what the page draws:
  - `tracks: [Track]` in page order: sorted, A to Z, then the # names, as today.
  - `groups: [TrackGroup]`, where `TrackGroup` is `letter` and `range: Range<Int>` into `tracks`. A row's index in
    the whole list (for "start playing here") is its index in `tracks`, as today.
  - `nonisolated static func build(_ tracks: [Track], sort: String) -> TrackList`: the same `sorted` calls as today,
    in the same order, so ties keep the same order. Each name is folded once (`ArtistGroups.letter`); the # split
    and the groups are one linear pass each.
  - `func filtered(_ query: String) -> TrackList`: keeps the order and regroups, linear. Same match as today (title,
    artist line, album name, `localizedStandardContains`, query trimmed).
- **`LibraryTracks`**:
  - `loadTracks` maps the answer and sorts it by title in a detached task (`Task.detached(priority: .userInitiated)`),
    then writes `tracks` on the main actor if the load is still the current one (generation check after `await`).
  - `private(set) var lists: [String: TrackList]` (by sort), built off the main thread when first asked for a sort
    (`func prepare(sort:) async`), and cleared when `tracks` or the downloaded tracks change.
  - The downloaded-tracks fallback (`shown` today) goes through the same path: its list is built off the main
    thread once per change of `downloads.localTracks`.
  - DEBUG `builds` counter, and `design(tracks:)` for previews and shots.
- **`TracksView`**:
  - `body` reads `app.library.lists[sort]` and the page's search result. No sorting, filtering or grouping.
  - `.task(id: sort + source)` asks the model for the list (`prepare(sort:)`). The spinner shows until it is ready,
    as it does today while the tracks load. When the tracks change (the server's list after the downloaded one, a
    reload, a download), the old list stays on screen until the new one is built.
  - A search result remembers the list it came from. After a new sort or track list it is not shown; the spinner
    shows until the same text is found in the new list.
  - Search: `@State private var found: TrackList?`. `.task(id: query + sort)` waits 0.25 s when the query is not
    empty, then filters off the main thread and writes `found` if not cancelled. A new keystroke cancels the wait.
    An empty query shows the full list at once.
  - Rows: `ForEach(g.range, id: \.self)`: the same ids (the index) as today.
  - The track count, Play and Shuffle read the shown `TrackList`.
- `ArtistGroups.letter` is `nonisolated` (it is a pure function), so the builds can call it off the main thread.

### Albums: a new `AlbumOrder` model (`Coral/App/AlbumOrder.swift`)

- `nonisolated static func sort(_ albums: [Album], by: AlbumSort, played: [String: Double]) -> [Album]`: the code
  from `AlbumsPage.sorted`, unchanged.
- `@MainActor @Observable final class AlbumOrder`, owned by `AppModel` (`let albumOrder`), updated from `setAlbums`:
  - `func albums(_ sort: AlbumSort, downloaded: Set<String>?) -> [Album]`: cached by sort and downloaded set; a read
    with the same inputs is a dictionary lookup and one set compare. `AlbumSort` moves here from `LibraryTabs.swift`.
  - **Recently played without a re-sort:** a track start of album X makes X the most recent, and every other album
    keeps its place. So `played(albumId:)` moves X to the front of the cached order (linear). When X is already first,
    nothing changes and nothing redraws.
- `AlbumsPage.body` reads `app.albumOrder.albums(sort, downloaded: downloadedOnly ? app.downloads.localAlbums : nil)`.
  It no longer reads `app.history`.
- `Downloads` gets `localAlbums: Set<String>` (the existing `built.albums`) for the cache key.

### Listening history: a new `Listening` model (`Coral/App/Listening.swift`)

The code rules say a new domain gets its own model, so `history` moves out of `AppModel`.
- Holds `History` (same struct, same `UserDefaults` key, same load and save), `remember(_:)`, `mostPlayed(artist:)`
  and `reset()`. `Player` calls `app.listening.remember`.
- Observed values that change only when their value changes:
  - `lastAlbum: String?` (Home's New to you).
  - `rankedArtists: [String]`: played artists, most played first; ties in the artist list's A to Z order (as today,
    where the sort keeps the A to Z order of ties). Only artists in the library list.
  - A play adds one to each of the track's artists, so each moves up past the artists it now beats: linear, no sort.
    The ranking is sorted once when the artist list changes.
  - `history` itself stays readable for the code that needs the rest (Recently played's greyed row offline, the
    artist page's most played), with the same behaviour as today.
- `remember` also calls `albumOrder.played(albumId:)`.

### Home

- Favourites reads `app.listening.rankedArtists`, maps ids through `artistIndex.byId`, and takes 20. Offline it keeps
  only downloaded artists first (one set lookup per played artist, not per library artist). This moves into a small
  view `FavouriteArtists`, so only it redraws when the ranking changes.
- Offline albums read `app.albumOrder.albums(.added, downloaded: app.downloads.localAlbums)`.
- `.task(id: app.listening.lastAlbum)`. Home no longer reads `history` in `body`, so a track start of the same album
  with no change to the ranking does not rebuild Home.

### Artist covers

- `ArtistIndex` builds `byId: [String: LibraryArtist]` in `update(artists:)`.
- `artistCover(_:)` reads `artistIndex.byId[id]?.cover`. The artist page reads `byId[id]?.albums` for its releases.

### Playlists

- `Playlists` keeps each stored playlist's entries in position order: one `put(_:)` sorts them when they are not
  sorted already (a linear check), for `open`, `change`, the saved file and `move`.
- The page's `trackList` and `editList` read `p.tracks`. `start` and Add to queue read `p.tracks.map(\.track)`.
- The Playlists tab's sorted summaries are cached in `Playlists` by list and sort.

## Files

- New: `Coral/App/LibraryTracks.swift`, `Coral/App/AlbumOrder.swift`, `Coral/App/Listening.swift`
- Changed: `Coral/App/AppModel.swift`, `Coral/App/ArtistIndex.swift`, `Coral/App/Playlists.swift`,
  `Coral/Player/Player.swift`, `Coral/Player/Downloads.swift`
- Changed: `Coral/UI/CollectionPages.swift`, `Coral/UI/LibraryTabs.swift`, `Coral/UI/HubView.swift`,
  `Coral/UI/PlaylistViews.swift`, `Coral/UI/LibraryPages.swift`, `Coral/UI/SearchView.swift`, `Coral/UI/Components.swift`
- New previews: `Coral/UI/LibraryListsDesign.swift` (Tracks, Albums, Home Favourites, a playlist, in one file)
- Tests: `CoralTests/TrackListTests.swift`, `CoralTests/AlbumOrderTests.swift`, `CoralTests/ListeningTests.swift`
  `CoralTests/PlaylistOrderTests.swift` (new), `CoralTests/ArtistIndexTests.swift`, `CoralTests/Shots/ShotCases.swift`
- `xcodegen generate` after adding files. Nothing in `CoralUITests` changes.

## Copy

No copy changes. Every line stays as it is ("Find in tracks", "No tracks yet.", "Nothing downloaded yet", "Show all
albums", the sort labels, the Favourites hint).

## How I test it

- **Unit tests** (fake data, no server):
  - `TrackListTests`: title and artist sorts with ties (same title, same artist), names under # ("2Pac", "!!!",
    "山下達郎", "") last, "Émilie" under E. Groups are runs with the right ranges and global indexes. Filtering keeps
    the order and regroups. Each result equals a copy of the old `filtered` and `groups` code. A timing of `build`
    over 28,742 fake tracks, and that `groups` is linear (2× tracks ≈ 2× time).
  - `AlbumOrderTests`: each sort equals the old code, with ties (same name, same year, same artist). Downloaded only.
    Recently played: moving the played album to the front equals a full sort after `remember`. Same inputs build
    once (`builds`).
  - `ListeningTests`: the ranking equals the old filter and sort after many plays, with ties in A to Z order. A play
    that changes nothing in the ranking writes nothing. `lastAlbum` changes only for a new album. The saved history
    loads as before.
  - `ArtistIndexTests`: `byId` and `artistCover`.
  - Playlists: entries come out in position order from `open`, the saved file and a download. (`open` takes the
    request and `Playlists` the file, so tests give their own; `Listening` takes its settings store.)
- **Previews and shots** (fake data, names from the coral library): Tracks by title, by artist, with a search, and
  with no match; Albums by title and by Recently played; Home's Favourites; a playlist page. Each a `#Preview` and a
  `ShotCases` case, in light and dark. (After only: the cases need the new design hooks, so main can't build
  them. The before and after proof is the real-server shots below.)
- **Simulator screenshots** against `$KIRUNA_SERVICE_CORAL_URL` (`scripts/test-server.sh`, real music), before and
  after: Tracks (title, artist, a search), Albums (each sort, Downloaded only), Home, a playlist page. They should
  match. A local UI test drives the taps; it is not committed.
- **Main-thread numbers**, Release build with `SWIFT_ACTIVE_COMPILATION_CONDITIONS=DEBUG` (for the DEBUG drivers),
  the same build settings before and after:
  - The coral library has 596 tracks and 31 albums. To measure at saturn's size, a DEBUG env value
    `CORAL_DEBUG_TRACK_COPIES=48` repeats `/api/tracks`' answer (about 28,600 tracks, new ids). It is copied into the
    before checkout too.
  - Measured: opening Tracks, switching its sort, and typing "first tone" one letter at a time (driven by the local
    UI test), plus a track change on Home and on Albums (Recently played).
  - First try `sample <pid>` while it runs. If it is blocked (open gap host-sandbox-blocks-sample), use
    `MainThreadMeter` (`CORAL_DEBUG_MAIN_THREAD_LOG`) and `scripts/perf-report.py`. The PR says which one gave the
    numbers, the error if `sample` was blocked, and that the Release build had the DEBUG flag for the drivers.
- **Existing tests**: all unit tests, `LibraryUITests`, `OfflineUITests`, `PlaylistsUITests` and what
  `scripts/ci-smoke-tests.sh` picks.

## Open questions

- **The 0.25 s pause** in Tracks search is the one change a user can notice: the list follows the typing a moment
  later. The task asks for it. I assume 0.25 s.
- **Playlist Edit reorder.** `move` reorders the entries at once, but the page sorts by position, so today the row
  snaps back until the server answers. This task keeps that look (`put` sorts by position). Renumbering on the move
  would fix the snap; I assume that is its own task.
- **`history.save()`** encodes the whole history to `UserDefaults` on the main thread at every track start. It stays;
  task 382 moves app data to SQLite.
- **Album pages** sort their own tracks in `body` (`LibraryPages.swift:247`). An album is small, so this stays.
- **NavigationPerfUITests** (the review note): it came with task 377 and is on main. This task does not add or change
  it.

## Results

- **Main-thread numbers.** `sample` is blocked ("sample cannot examine process … because you do not have appropriate
  privileges"), so the numbers come from `MainThreadMeter` (`CORAL_DEBUG_MAIN_THREAD_LOG`). Both builds were
  Release with `SWIFT_ACTIVE_COMPILATION_CONDITIONS=DEBUG` (for the DEBUG hooks) and `ENABLE_TESTABILITY=YES`. Before
  is 0ef84247 plus the `CORAL_DEBUG_TRACK_COPIES` hook (its own commit); after is this branch. The coral service's
  tracks repeated 48 times: 28,608 tracks. A local UI test drove each step (it is not committed). Two runs each:

  | Main-thread CPU | Before | After |
  |---|---|---|
  | Open Tracks (tap to list shown) | 3,071 / 3,112 ms | 396 / 395 ms |
  | Change the sort (Title to Artist to Title) | 2,248 / 2,223, 3,063 / 3,109 ms | 395 / 422, 356 / 423 ms |
  | Type "first tone", one letter at a time | 6,402 / 6,443 ms over 7.6 s | 1,409 / 1,445 ms over 4.2 s |
  | Worst 250 ms window while typing | 253 / 254 ms (main thread busy all the time) | 136 / 152 ms |

  The UI test's own work in the app (accessibility snapshots after each key) is in both columns.
- **Unit timings** (`TrackListTests`, Debug test build, 28,742 fake tracks): building the Artist sort takes 263 ms and
  a search 207 ms, both off the main thread now.
- **Home and Albums on a track change**: checked by unit tests. A play moves the album to the front of Recently
  played with no sort (`AlbumOrderTests`, the build count does not change). A play by the top artist on the same
  album changes nothing Home reads (`ListeningTests`, with `withObservationTracking`). Not timed: the coral library
  has 31 albums, too few to measure.
- **Screens.** Simulator shots on the coral service, before and after, in Dark: Home, Albums in each sort and
  Downloaded only, Playlists, a playlist page, Tracks by title and artist (top, scrolled, end), three searches, and
  Recently added. They match, apart from scroll positions, Home's random "Not played yet" rail and the search fix
  above. ViewShots wrote the eight new cases in light and dark.
- **Tests.** All 305 unit tests pass. `LibraryUITests`, `OfflineUITests`, `PlaylistsUITests` and the CI smoke
  tests pass on the coral service, with skips for tests that need another library or a password.

