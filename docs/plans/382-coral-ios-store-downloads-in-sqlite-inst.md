# 382: Coral.iOS, store downloads in SQLite in place of index.json

## Goal

The download list lives in a SQLite database. A change writes only the rows it touches, off the main thread. A file
that lands writes one row, with its size, so nothing rescans the folder per finished track. The total bytes on the
phone is kept as a number and the views read it with no folder scan. The user's downloads in index.json are
imported once, then index.json is deleted, with nothing lost or downloaded again.

## What happens now

- `Downloads.init` (`Coral/Player/Downloads.swift:81`) reads and decodes `Downloads/index.json` on the main thread.
- `save()` (line 90) encodes every item with every entry (full `Track`, container, size, status, link, error) and
  rewrites the whole file on main. It runs after `start`, `remove`, `removeTrack`, `stopQueue`, `apply` (a job's
  plan), `mark` (a failed track) and once per finished file in `fetch` (line 461).
- A file landing does `onDisk += 1` (line 458), which clears the cache. The next read rebuilds it with
  `Downloads.index(_:exists:)` (line 123): a URL and a `FileManager.fileExists` per entry of every download, on main.
- `bytesOnDisk` (line 272) lists the Downloads folder with file sizes. It runs in view bodies: Settings' Downloads
  row (`Coral/UI/SettingsView.swift:66`), the Downloads page's storage bar (`Coral/UI/DownloadsView.swift:304`) and
  its Remove all sheet (`:299`). The page redraws all through a download.

## SQLite layer: the system `sqlite3`

I pick the SQLite that ships with iOS (`import SQLite3`), with a small wrapper of our own (open, exec, prepare,
bind, step, transaction; about 150 lines).
- **Licence:** SQLite is public domain. Nothing to add to the app's licences.
- **No new package.** GRDB.swift (MIT) is good, but it is a large dependency for 3 tables and a handful of queries,
  and this task's setup does not add packages.
- **Release build:** `libsqlite3` is part of the iOS SDK and autolinks from the `SQLite3` module. I check it with a
  Release build of the app (`kiruna-xcodebuild -configuration Release build`) and the Release run used for the
  measurement below.

## What changes

1. **`Database`** (`Coral/App/Database.swift`, new): the app's SQLite database at
   `Application Support/Coral.sqlite` (the "app's SQLite database" the iOS code rules name). WAL mode,
   `PRAGMA user_version` for the schema version, one connection. Other stores can move into it later.
2. **`DownloadStore`** (`Coral/Player/DownloadStore.swift`, new): owns the connection for downloads. Writes go into
   an `AsyncStream` that one task reads in order, off the main thread (one owner of the connection, no locks). The
   main actor only sends small commands. Tables:
   - `download_item`: id (`album:<id>`), scope, scope id, title, kind, artist line, artwork (JSON), quality, job id,
     added, and an order number (newest first, as `items` is now).
   - `download_entry`: item id, position, track id, track (JSON of `Track`), container, size, status, link, error.
     The key is (item id, position), since a playlist can hold a track twice.
   - `download_file`: track id (key), container, size in bytes. One row per file in the Downloads folder.
   Commands and the rows they write:
   | Change | Rows |
   |---|---|
   | `start` (new download) | 1 item row, its entry rows (replacing an earlier copy) |
   | `apply` (the server's plan) | the item's job id, its entry rows replaced |
   | `mark` (a track failed) | 1 entry row |
   | file landed | **1 `download_file` row** |
   | `remove`, `removeTrack`, `stopQueue` | the rows of that item or track, and the file rows of deleted files |
   | `mark` and `removeTrack` | every entry of the track in a download (a playlist can hold it twice), in memory too |
   | `removeAll` | every row |
3. **What is on the phone is a map, filled when a file lands.** `Downloads` keeps
   `files: [trackId: OnDisk(container, size)]` in memory, loaded with the items. `fetch` gets the file's size in the
   download's completion handler (off main, right after the move) and the main actor sets `files[track]` and sends
   one write. `Downloads.index(_:)` reads `files` in place of `fileExists`, so a rebuild after a file lands builds
   no URL and touches no file. `local(_:)` builds the one URL it returns from the map.
   `onDisk` stays as the change signal views observe.
4. **Files are deleted off the main thread.** `remove`, `removeTrack`, a failed fetch and Remove all update
   `files` and `bytesOnDisk` at once, and send the files to delete to the store. Its task deletes them (Remove all:
   every file in the folder but index.json) next to their rows.
4c. **Rows that can't be read keep their data.** Track rows are decoded with `SavedJSON.decode`, as the import
   does. A download with a track row that still can't be read is logged and left out of memory, so no write
   replaces its rows. A cover that can't be read is logged and the download loads without it.
4b. **Total bytes on the phone is a stored number.** `bytesOnDisk` becomes a stored property: the sum of
   `files` sizes, changed when a file lands (+size) or is removed (−size), and 0 after Remove all. The three views
   read it as now, with no `FileManager` call. The `storage` bar's volume capacity call
   (`DownloadsView.swift:306`) is also a resource-value read in a view body; it moves into the same model as a value
   read once when the page appears (`.task`), so no file call is left in those views.
5. **Load off the main thread.** `Downloads.init` starts the load in the store's task and sets `items` and `files`
   once it returns. `resume()` and `run()` wait for the load, and so does Stop in the Live Activity (iOS can launch
   Coral just to run it). A download started before the load ends is added in
   front of the loaded items. At load, the store lists the Downloads folder once and drops `download_file` rows
   whose file is gone (a phone restored from a backup keeps the database but not the excluded music folder). That
   is one listing per launch, off main.
6. **Import index.json once.** When the database opens and `Downloads/index.json` exists:
   - decode it with `SavedJSON.decode([Item].self, …)` as today;
   - write the downloads that are not in the tables yet, with their tracks, in one transaction, and commit;
   - then delete index.json.
   The files come from the launch check (5): one row per file in the folder, with its size.
   If index.json can't be decoded, it is kept, the import is skipped and logged, and the app starts with no
   downloads (as today). An index.json found on a later launch (a crash before the delete, or an older build that
   ran in between) adds only the downloads that are new, so nothing is added twice. `user_version` 1 marks the
   tables. Audio files stay where they are, so nothing is downloaded again: the imported entries keep their status
   and links, and their files are in `files`.
   An import that fails (its transaction, or the delete of index.json) is logged. The connection stays open, so
   the session's changes are still written, and the next launch imports what is new in index.json.
   (Changed while building: the first version skipped any index.json once the version was 1. An older build that
   ran in between would then lose its new downloads.)
7. **`design(...)`** (DEBUG) takes the fake files with sizes and sets `files` and `bytesOnDisk` the normal way.
   It writes nothing to the database.
8. `Downloads.Item` and `Entry` stay `Codable` (the import and `SavedJSONTests` use it). Names, endpoints and
   callers stay the same.

Copy: no line changes (— no new copy).

## Files

- `src/clients/Coral.iOS/Coral/App/Database.swift` (new): the SQLite wrapper and the app database.
- `src/clients/Coral.iOS/Coral/Player/DownloadStore.swift` (new): tables, the write stream, load, import.
- `src/clients/Coral.iOS/Coral/Player/Downloads.swift`: `save()` goes; each change sends its command; `files`,
  `bytesOnDisk` as a value; `index(_:)` reads `files`; `fetch` passes the size; async load.
- `src/clients/Coral.iOS/Coral/UI/DownloadsView.swift`, `Coral/UI/SettingsView.swift`: read the stored values (no
  `FileManager` or resource values in the body).
- `src/clients/Coral.iOS/Coral/UI/DownloadsView.swift`: a "Downloads page" `#Preview` with fake data (storage bar,
  Downloading and Downloaded lists), and a shot case in `CoralTests/Shots/ShotCases.swift`.
- `src/clients/Coral.iOS/CoralTests/DownloadStoreTests.swift` (new), and `DownloadProgressTests.swift` updated for
  the design hook.
- `xcodegen generate` for the new files. This plan, updated with the results.

## How I test it

- **Unit tests** (`DownloadStoreTests`, a database and Downloads folder in a temp folder):
  - **Import:** a fixture index.json (an album, a playlist with a track twice, a track; some files on disk, one at
    another container, one missing, an old index.json without `sortIndex`/`genres`) imports with the same items,
    order, entries and on-disk files; index.json is deleted; a second open imports nothing; the audio files are
    untouched; `nextEntry` would fetch only the missing file.
  - **Undecodable index.json** is kept and nothing is imported.
  - **Relaunch:** start a download, apply a plan, land files, mark one failed, close; a new store on the same
    folder loads the same items and files.
  - **One row per finished track:** landing a file changes one row (`sqlite3_total_changes` goes up by 1) and the
    write runs off the main thread (the store records `Thread.isMainThread` for each write in DEBUG).
  - **Total bytes:** `bytesOnDisk` equals the sum of the real file sizes in the folder after files land, after
    `removeTrack`, after `remove` of a download, and after `removeAll` (0).
  - **Launch check:** a file row whose file was deleted is dropped at load.
- Existing `DownloadSummaryTests`, `SavedJSONTests` and the other CoralTests still pass; the download UI smoke
  test (`testDownloadAlbum`) still passes.
- **Release build** of the app links and runs with SQLite.
- **Main-thread time, before and after:** Release build on this task's simulator (the same build flags as #379),
  main (`kiruna-main-checkout`) and this branch. A large playlist on the coral service (every track of the
  library), downloaded through the 8 MB/s proxy as in #379, with Settings › Downloads open. `DownloadMeter`'s
  main-thread CPU per 10 s, and `sample` of the app on the simulator for the time in `save()`, `index(_:)` and
  `bytesOnDisk`. If the sandbox still blocks `sample` (gap host-sandbox-blocks-sample), I say so and give the meter
  numbers.
- **Screenshots:** the new "Downloads page" preview and the existing download previews, light and dark; and the
  simulator against the coral service (`scripts/test-server.sh`) with real music: Settings with the Downloads row
  value, Settings › Downloads during a download and after a relaunch (downloads still listed, same total).
  An upgrade check: install main's build, download an album, install this branch over it, and show the same
  downloads after the import, with no new transfers.

## Other JSON stores (for the PR, not changed here)

- `OfflineLibrary`: `albums.json`, `details.json`, `artists.json` (whole-file rewrites after each sync).
- `Playlists`: `playlists.json`.
- `AppModel` history: a JSON blob in `UserDefaults` ("history").
All would gain from rows in the same database.

## Results

- **Tests:** CoralTests 160 passed, 1 skipped (ViewShots without a folder). New `DownloadStoreTests` (10):
  - `testIndexJsonIsImportedOnceAndDeleted`: an old index.json (no `sortIndex`/`genres`) with an album, a playlist
    holding a track twice, a track and an artist. Same items, order and entries; index.json deleted; audio files
    untouched; the queue holds only the downloads with a missing file. A second launch imports nothing. An
    index.json back in the folder adds only its new download.
  - `testAnIndexJsonThatCantBeReadIsKept`, `testDownloadsSurviveARelaunch`, `testBytesOnDiskFollowsTheFiles`
    (after a download, a removed track, a removed download and Remove all, against the folder's real sizes),
    `testTheFolderIsCheckedOncePerLaunch`, `testRemoveAllBeforeTheLoadEndsKeepsNothing` (the UI tests' reset),
    `testRemoveTrackTakesEveryEntryOfIt` (a track twice in a playlist, also after a relaunch),
    `testChangesLandWhenIndexJsonCantBeDeleted` (a read-only folder: the change after the import is written).
    Both new tests failed on the code before the review fixes.
    `testTheRunnerWaitsForTheLoad` (a track planned again before the load ends is not fetched again; it failed
    with the runner not waiting), `testStopAtLaunchStopsTheSavedQueue` (Stop right after launch, before the load ends, stops the saved queue;
    it failed with Stop called before the load).
  - `testAFinishedTrackWritesOneRowOffTheMainThread`: one landed file changes 1 row (`sqlite3_total_changes`),
    and no write ran on the main thread.
- **Release build:** `-configuration Release build` succeeds with `import SQLite3` (no package, no linker flag).
- **Main thread per finished file, 28,760 tracks in 20 downloads, half on the phone** (an uncommitted timing test,
  Release flags as in #379, simulator): main's `save()` plus the rebuild with a file check per entry
  **~680 ms** (668–687 ms over 5 runs); this branch **~18 ms** (18.2–18.9 ms), with 0 writes on main.
- **Main thread during a large playlist download** (`DownloadMeter`, Release flags as in #379, "Everything" with
  all 596 tracks of the coral service, through an 8 MB/s proxy, about one file a second, 80 s per page):

  | Page | main | this branch |
  |---|---|---|
  | Playlist page (596 rows, circle) | 23.6% (97 files) | 22.7% (86 files) |
  | Settings › Downloads | 15.1%, rising 1.0 → 1.75 s per 10 s | 13.7%, 1.1 → 1.5 s per 10 s |

  The library is small, so the gap here is small. The per-file cost above is what grows with the downloads.
  The UI test waits without UI queries while it measures: on main, its accessibility snapshots alone kept the main
  thread 99% busy.
- `sample` was not run (gap host-sandbox-blocks-sample).
- **Upgrade from main's build** (simulator): main's `testDownloadAlbum` left index.json with "All Eyez On Me"
  (27 tracks, 288,019,284 bytes with index.json). This branch installed over it: index.json deleted, the album in
  the database with 27 entries, 27 file rows totalling 287,991,028 bytes (the folder without index.json), and the
  album "On this iPhone" with nothing to download. A relaunch after a fresh download lists it again with the same
  288 MB.
- **Shots:** "Downloads page" preview and shot case `downloads-page`; simulator shots against the coral service
  (upgrade, download, relaunch).

## Open questions

- Load at launch is async. It did not show in the screenshots, so it stays async.
- A downgrade to a build without the database, then Remove there, then this build again: the old build clears
  only index.json and the folder, so the database still lists those downloads and they download again. Only
  TestFlight builds can downgrade.
- `DownloadSheet` (the quality sheet) still reads the free space in its body. It is outside this task's views.
- The size recorded is the real file size on the phone, which can differ a little from the server's
  `fileSizeInBytes` used for progress. The storage numbers use the real size, as the folder scan did.
