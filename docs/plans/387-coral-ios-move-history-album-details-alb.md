# 387: Coral.iOS, move history, album details, albums, artists and playlists into SQLite

## Goal

Play history, album details, the album and artist lists and playlists live in the app database
(`Application Support/Coral.sqlite`, task 382). A change writes only the rows it touches, off the main thread.
Launch decodes no store on the main thread. The old files and the `history` default are imported once, then
deleted. A return to the foreground with an unchanged library assigns nothing and writes nothing. Nothing looks
different.

## What happens now (main at baf2dfc4)

- **Launch, on main, before the first frame:**
  - `OfflineLibrary.init` (`Coral/App/OfflineLibrary.swift:25`) reads and decodes `Offline/details.json`.
  - `Playlists.init` (`Coral/App/Playlists.swift:41`) reads and decodes `Offline/playlists.json`.
  - `AppModel.init` (`Coral/App/AppModel.swift:367`) reads `Offline/artists.json` and `Offline/albums.json`.
  - `Listening.init` (`Coral/App/Listening.swift:24`) decodes the `history` blob from `UserDefaults`, with
    `SavedJSON.upgrade` (a JSONSerialization pass over the whole blob).
- **History:** one blob with the full `Track` of every song ever played. `Listening.remember` (`:45`) encodes all of
  it and writes it to `UserDefaults` on main at every track start.
- **details.json:** every album page ever opened, never pruned. `OfflineLibrary.persist` (`:66`) rewrites the whole
  file from unordered detached tasks, so an older snapshot can land last.
- **playlists.json:** `Playlists.persist` (`:52`) rewrites the list and every opened playlist on each load or open.
- **Foreground** (`Coral/App/CoralApp.swift:64`) runs `loadLibrary` (`AppModel.swift:407`):
  - fetches all albums and all artists and always calls `setAlbums`, so `albums`, `albumsById` and `artists` are
    assigned and every view that reads them redraws (and `albumOrder`, `artistIndex`, `listening` rebuild);
  - `loading` and `libraryError` are assigned each time (`HubView` reads `libraryError`);
  - rewrites albums.json and artists.json;
  - `OfflineLibrary.sync` (`:75`) calls `ImageStore.pin` for 3 sizes of every downloaded cover (a `fileExists` each);
  - `Recommendations.load` assigns `hidden` even when it is the same.

## What changes

### 1. `LibraryStore` (new, `Coral/App/LibraryStore.swift`)

The same pattern as `DownloadStore`: one detached task owns its own `Database` connection to `Coral.sqlite` and reads
commands from an `AsyncStream`, in order. The main actor sends small changes. No locks. Two connections to one WAL
file are fine; `Database` already waits up to 5 s for the other's lock. `user_version` stays the downloads' number.
The library tables get their own version row in a `store_version(store, version)` table (`library`, 1).

Tables (values are JSON blobs of the generated types, as `download_entry.track` is):

| Table | Key | Columns |
|---|---|---|
| `played_track` | track_id | plays, track (nullable: old history kept counts for songs whose details no longer decode) |
| `played_album` | album_id | plays, last_played (nullable) |
| `played_artist` | artist_id | plays |
| `album_detail` | album_id | detail, opened (last time its page loaded) |
| `library_album` | album_id | position (server order), album |
| `library_artist` | artist_id | position, artist |
| `playlist_summary` | playlist_id | position, summary |
| `playlist` | playlist_id | the playlist without its tracks |
| `playlist_entry` | (playlist_id, entry_id) | position, entry |
| `pinned_cover` | artwork path (medium) | – |
| `library_value` | key | value: `last_album`, `favourites` (the favourites summary) |

Positions keep the server's order, so ties in the later sorts (same `createdAt`, same name) look as they do now.

Commands and the rows they write:

| Change | Rows |
|---|---|
| a track starts (`remember`) | 1 `played_track`, 1 `played_album`, 1 `played_artist` per artist, `last_album` |
| an album page loads with new details | 1 `album_detail` |
| an album page loads with the same details | `opened` of 1 row |
| album or artist list changed | only the new, changed and removed rows; a row that only moved gets its position |
| playlist list loads | changed `playlist_summary` rows and `favourites` |
| a playlist opens or changes | its `playlist` row and only its changed entry rows |
| delete playlist | its rows |
| a cover pinned | 1 `pinned_cover` |
| prune (once per launch) | details that are kept by nothing (see 6) |
| sign out | albums, artists, details, playlists, favourites. History stays, as now. The pinned list stays too (changed while building): sign out never deleted the cover files in Artwork, so the list still matches what is on the phone. A load still running at sign out writes nothing (`libraryGeneration`). |
| `-uitest-reset` (DEBUG) | the history rows, as `listening.reset()` does now |

The diff for albums and artists runs in a detached task on the main side (old and new arrays are `Sendable` and
`Hashable`), so only the changed rows are sent. Playlist entries are compared in the store's task against the
playlist's stored rows (one playlist, off main).

### 2. Load off the main thread

- `LibraryStore.load()` returns one `Loaded` value: history, details, albums, artists, playlists, favourites and the
  pinned list. `AppModel.init` starts it in a task and applies it on main in one step, in this order: history,
  albums and artists (`setAlbums`, as now), details, playlists. `Listening`, `OfflineLibrary` and `Playlists` no
  longer read anything in `init`; each gets an `apply(...)`.
- **Nothing may look different while it loads.** Now the launch screen stays until the files are decoded. After the
  change, the first frame comes earlier. Signed in, `RootView` draws only `Theme.ground` until the load is applied
  (`app.restored`), so no empty Home flashes. Signed out (sign-in screen) it does not wait. I check that the ground is
  the launch screen's colour, and the screenshots below compare the screens after launch.
- Commands sent before the load (the `-uitest-reset` clear) are in the stream first, so the load sees them.
- (Added while building.) Signed out, the saved album and artist rows still become what the first load compares
  with (`serverAlbums`, `artistList`), so a later sign-in writes only what differs. The first load shows the lists
  even when they equal the rows.

### 3. History

- `Listening` keeps `History` in memory as now (Home, Albums' Recently played, the artist page's Most played and the
  Playlists tab read it). `remember` sends `.played(track, at:)`; no whole-history encode.
- `History` stays `Codable` for the import and `SavedJSONTests`.

### 4. Album details, albums, artists

- `OfflineLibrary.save(_:)` sends one detail. `persist()` and the detached whole-file writes go.
- `OfflineLibrary.save(albums:)`, `save(artists:)`, `savedAlbums()` and `savedArtists()` go. `AppModel` keeps the
  server's album list (`serverAlbums`) and `artistList` and sends their diff.

### 5. Foreground refresh

- `loadLibrary` fetches as now, then in a detached task compares the answer with `serverAlbums` and `artistList`.
  Same: nothing is assigned and nothing is sent. Different: `setAlbums` runs and the changed rows are sent.
- `loading` becomes `@ObservationIgnored` (no view reads it). `libraryError` is assigned only when it changes.
- `OfflineLibrary.sync` pins only covers not in the pinned list (loaded with the store), and adds each one after all
  its sizes are pinned. So only covers of downloads added since the last run are fetched. A failed pin is tried
  again on the next sync. `ImageStore.pin` returns whether the file is there.
- `Recommendations.load` assigns `hidden` only when it differs (it runs from `loadLibrary`).
- Album details are still fetched only for downloaded albums with none saved.

### 6. Pruning album details: what I keep

Once per launch, after the downloads have loaded, `OfflineLibrary` sends `.prune(keep:)` with the album ids of every
download's tracks. The store deletes `album_detail` rows that are in no download and whose page was not opened in
the last **90 days**, and memory drops them. Kept:
- every album with a track in any download (done, queued or failed), whatever its age;
- every album whose page loaded in the last 90 days.
Imported details get the import time as `opened`, so nothing is pruned in the first 90 days after the upgrade.

### 7. Playlists

- `Playlists.persist` and its `DispatchQueue` go. `load()` sends the list and favourites; `open` and `change` send
  the one playlist; `delete` sends its removal; `reset` sends the clear. The in-memory model and its sorting stay.

### 8. Import once (in the store's task, when the database opens)

Each source is decoded with `SavedJSON.decode`, written with `INSERT OR IGNORE` in one transaction (rows already in
the database are newer and win), then deleted:
- `Offline/details.json` → `album_detail`
- `Offline/playlists.json` → `playlist_summary`, `playlist`, `playlist_entry`, `favourites`
- `Offline/albums.json` → `library_album`; `Offline/artists.json` → `library_artist`
- the `history` default → `played_*` and `last_album`, then `removeObject(forKey: "history")`
A file that can't be read is kept and logged, as 382 does. A failed transaction or delete is logged and the next
launch tries again. The empty `Offline` folder is removed.

### 9. Measurement hooks (DEBUG only)

- `CORAL_DEBUG_FAKE_STORES=<scale>`: writes the old files and the `history` default with a large fake library, then
  exits. The same hook is copied into main's checkout for the "before" run (in `work/`, not committed to main).
  Size: 2,400 albums, 3,000 artists, 1,000 album details (12 tracks each), 10,000 played songs, 30 playlists of
  200 tracks: about the user's library of 28,742 tracks.
- `MainThreadMeter` writes a `first-frame <seconds since process start> <main CPU ms>` line when the first frame
  is drawn (and a `restored` line when the saved library is applied).

Copy: no line changes (— no new copy).

## Files

- `Coral/App/LibraryStore.swift` (new): tables, commands, load, prune. `Coral/App/LibraryImport.swift` (new): the
  five imports, so neither file passes 500 lines.
- `Coral/App/Listening.swift`: no load in `init`, `apply`, `remember` sends one change, `reset` sends the clear.
- `Coral/App/OfflineLibrary.swift`: file code goes; `apply`, `save` sends, `prune`, `sync` with the pinned list.
- `Coral/App/Playlists.swift`: file code goes; `apply`; each change sends its rows.
- `Coral/App/AppModel.swift`: async restore and `restored`, `serverAlbums`, the diff, `loadLibrary(fetch:)` for
  tests, `loading`/`libraryError` guards.
- `Coral/App/CoralApp.swift`: `RootView` draws the ground until `restored`.
- `Coral/App/Recommendations.swift`: assign `hidden` only on change. `Coral/UI/Images.swift`: `pin` returns a Bool.
- `Coral/App/MainThreadMeter.swift` and a DEBUG fake-store writer (DEBUG only).
- `CoralTests/LibraryStoreTests.swift` (new), `ListeningTests.swift`, `SavedJSONTests.swift`, the playlist tests
  updated for the store.
- `xcodegen generate` for the new files. This plan, updated with the results.

## How I test it

- **Unit tests** (`LibraryStoreTests`, a database in a temp folder and a `UserDefaults` suite):
  - **One import test per store:** a fixture `details.json` (one saved before `genres`/`sortIndex`),
    `playlists.json` (a playlist with a track twice), `albums.json`, `artists.json` and a `history` default (with
    an old UUID-keyed count and a song whose details don't decode). Each loads with the same values as the old code
    decoded, and the file or default is gone. A second open imports nothing. An unreadable file is kept and nothing
    is imported from it. A row already in the database is not replaced by the import.
  - **Rows per change:** a track start changes 3 + artists rows; one album detail 1 row; an album list with one
    changed album writes 1 row; the same list writes 0. All writes run off the main thread (the store's `Stats`,
    as `DownloadStoreTests` does).
  - **Relaunch:** play, open albums and playlists, close; a new store loads the same values.
  - **Prune:** a detail opened 100 days ago with no download goes; one in a download and one opened yesterday stay.
  - **Pins:** a second `sync` with the same downloads pins nothing; a new download pins only its cover.
  - **Foreground, nothing redraws:** `loadLibrary(fetch:)` twice with the same answer. `withObservationTracking`
    over `albums`, `albumsById`, `artists`, `libraryError`, `albumOrder`, `artistIndex`, `listening.rankedArtists`,
    `offlineLibrary.details` and `recommendations.hidden` fires on the first call only, and the second writes 0
    rows.
- Existing CoralTests pass. UI tests: `LibraryUITests`, `PlaylistsUITests`, `OfflineUITests` and what
  `scripts/ci-smoke-tests.sh` picks.
- **On the simulator, no redraw on foreground:** a temporary `Self._logChanges()` in Home, Albums, Artists and
  Playlists bodies (not committed), `log stream` of SwiftUI's changes while the app goes to Home and back, on main
  and on the branch. Main shows lines after the foreground; the branch shows none.
- **Launch time and main-thread numbers:** Release build with `SWIFT_ACTIVE_COMPILATION_CONDITIONS=DEBUG` and
  `ENABLE_TESTABILITY=YES`, main (`kiruna-main-checkout`) and this branch, with the fake large stores. 5 cold
  launches each: time to the first frame and main-thread CPU until then, from `MainThreadMeter`; and main-thread
  time per track start. For the branch, the first launch is the import (reported apart) and launches 2 to 6 are
  measured. I try `sample` first; if it is still blocked (gap host-sandbox-blocks-sample), I say so and use the
  meter.
- **Screenshots, before and after,** against the coral service (`scripts/test-server.sh`), real music, same steps
  on main and the branch: Home, Albums (Recently played), Artists, an album page, an artist page with Most played,
  Playlists tab, a playlist page, and offline: an album page and search from the saved details.
- **Upgrade:** install main's build, play tracks, open albums and a playlist, download an album; install the branch
  over it. The same screens show the same history, details and playlists, and the old files and the default are
  gone.
- `#Preview`: no view's look changes. The existing Home, Albums and Playlists previews render the same (they use
  `design(...)`, which writes nothing).

## Results

- **Unit tests:** `CoralTests` 291 tests pass (1 skipped: ViewShots without `CORAL_SHOTS`). New
  `LibraryStoreTests`: an import test per store (details, playlists, albums with artists, history), unreadable
  files kept, rows already in the database win, rows per change (a track start with 2 artists: 5 rows; one detail:
  1; one changed album of 200: 1; one changed playlist entry of 50: 1; the same playlist: 0; no write on main),
  relaunch, sign out, prune, pins, and the foreground refresh (`withObservationTracking` sees no change, 0 writes).
- **UI tests** against the coral service: `StoredLibraryUITests` (new), `LibraryUITests`, `OfflineUITests` and the
  7 CI smoke tests: 14 passed, 8 skipped (each needs an album, artist or password this library does not have).
- **Before and after screenshots** (`StoredLibraryUITests`, main with the test file copied in, and the branch): Home,
  Albums, Albums by Recently played, Artists, the album page, the artist page at Your most played, Playlists, the
  playlist page, and offline Home, Playlists and Search. Pixel compare: the album, artist and playlist pages are
  identical. The others differ only in the dot grid's phase (known to move between runs) and Home's "Not played
  yet", which `shuffled()` picks again at every launch.
- **Upgrade:** main's build ran first (play, album page, playlist), then the branch was installed over it. The log
  shows `imported 1 rows from details.json`, `playlists.json`, `albums.json`/`artists.json` (0 rows: the database
  already had newer ones) and `imported the history`; Home shows the imported plays in Favourites. The next launch
  imports nothing.
- **Launch with a large library** (`CORAL_DEBUG_FAKE_STORES`, Release build with the DEBUG flag and
  `ENABLE_TESTABILITY=YES`, signed in to a server that does not answer so the saved library stays; 5 cold launches
  each, `MainThreadMeter` marks, seconds since the process started):

  | | First frame | Main-thread CPU to first frame | Library on screen | Main-thread CPU to library |
  |---|---|---|---|---|
  | main | 1.34–1.41 s | 1,253–1,290 ms | same frame | same |
  | branch | 0.60–0.61 s | 514–523 ms | 1.07–1.09 s | 725–735 ms |
  | branch, first launch (import) | 0.63 s | 535 ms | 2.00 s | 772 ms |

  About 530 ms less main-thread time per launch, and the first frame 0.75 s sooner. `sample` is still blocked
  ("cannot examine process … you do not have appropriate privileges", gap host-sandbox-blocks-sample).
- **A track start** with 10,000 played songs (Release, 20 plays, on the main thread): main 107 ms median (encode
  and `UserDefaults` write of the whole history), branch under 0.03 ms (one change sent to the store).
- **Foreground redraws:** a temporary log in the bodies of `HubView`, `HomePage`, `FavouriteArtists`,
  `LibraryStatus`, `ArtistsPage`, `ArtistListRow`, `AlbumsPage`, `AlbumListRow` and `PlaylistsPage`, Home and back.
  The branch logs `library loaded … unchanged` and no body. Main also logs no body on the foreground: Swift's
  `@Observable` now skips a set with an equal value, so main's re-assignment did not redraw. Main still re-sorted
  and re-grouped the lists on the main thread, rewrote albums.json and artists.json and checked every pinned cover.
  At launch main ran these bodies 22 times, the branch 9.

## Open questions

- **90 days** for unopened album details not in a download. Say if you want a longer time or no pruning.
- Sign out now also clears the saved artist list (main leaves artists.json behind but never reads it signed out).
  No screen changes.
