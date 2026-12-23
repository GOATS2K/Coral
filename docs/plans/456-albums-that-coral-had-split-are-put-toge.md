# 456: albums that Coral had split are put together after the update, without a new scan

## Goal

#455 joins the pieces of one release (compilations, iTunes `Artist/Album` folders, iPod `F00`..`F49` folders) at the
end of a scan, but only when that scan wrote or deleted a track. A library scanned before #455 keeps its pieces: an
ordinary scan reads no file there (nothing changed), so the join step never runs.

After this task, the first start of the new version joins them from the database alone, with #455's rules
(`AlbumJoins.Plan` and `AlbumJoins.Apply`, unchanged). The main test: a scan right afterwards changes nothing, also
one that reads every file again.

Never:
- Lose plays, favourites, playlists, hidden tracks, analysis or downloads, also in the apps' own download lists.
- Start without a database backup.
- Leave half an album when it is stopped in the middle.

## What is there already

- `IDataMigration` and `DataMigrationRunner` (`src/lib/Coral.Services/DataMigrations`): one-time work on the data,
  run once per install at startup by `DataMigrationWorker`, recorded in the `DataMigrations` table, in Id order.
  Scans wait for it (`ScanWorker` awaits `DataMigrationStatus.Completed`). A failed one is not recorded and runs again
  on the next start. Each must be idempotent and safe to stop.
- `DateFirstScanAlbums` (#453, Id `2026_12_23_01_…`) dates albums by their files. The join step must run after it,
  so a joined album keeps the oldest date of its pieces.
- The EF migration `TrackOwnReleaseFields` (#455) fills each track's own release fields from its current album. For a
  library scanned before #455 that is exactly what the old scan made, so `AlbumJoins.Apply` can plan from the
  database. `OwnAlbumTagged` stays null there and `Apply` guesses it (`Tagged`: a numbered track, an album artist tag
  or an album name that is not the folder's name counts as tagged).
- `CoralServer.BackUpBeforeMigrating` copies `coral.db` to `backups/coral-before-<last migration>.db` (`VACUUM INTO`),
  but only when an **EF** migration is pending. It throws `DatabaseBackupException` and the server stops when the copy
  can't be made.
- `AlbumJoins.Apply` already moves all tracks, favourites and artwork of one library in **one transaction**. Track
  ids never change, so plays, playlists, hidden tracks, track favourites, key/BPM/mood and embeddings (all keyed by
  track) stay. Every other album-keyed row (album favourites, artwork, album artists) is moved or rebuilt by `Apply`,
  `DeleteEmptyArtistsAndAlbums` and `RefreshAlbums`.

## What changes

### 1. `IndexerService.JoinAlbums` (the join step, shared)

Move the join part of `FinalizeIndexing` into one public method on `IIndexerService`:

```csharp
/// <summary>Joins the split albums of this library and splits joins that no longer hold (AlbumJoins), then
/// deletes emptied albums, refreshes credits, types and order, and the search text of every joined album.</summary>
Task<AlbumJoinResult> JoinAlbums(MusicLibrary library, CancellationToken cancellationToken);
```

Steps, as `FinalizeIndexing` does them today: `AlbumJoins.Apply`, `DeleteEmptyArtistsAndAlbums`,
`RefreshAlbums(null)` (and the second `DeleteEmptyArtistsAndAlbums` when credits changed), `AlbumSearchText.Refresh`,
then clear `AlbumJoinsPending`. `FinalizeIndexing` calls it where it runs these steps now (after `MoveFavorites`, only
when `joinsPending`). No change in behaviour for scans.

One change for safety when stopped: `AlbumSearchText.Refresh` gets the changed albums **and every `join:` album of the
library**. Today, a crash after `Apply` commits but before the search text is written leaves the search text old,
and the next run's `Apply` changes nothing, so it would stay old. With this, a second run repairs it. It is a few
hundred albums at most, so the cost is small.

### 2. New data migration `JoinSplitAlbums`

`src/lib/Coral.Services/DataMigrations/JoinSplitAlbums.cs`, Id `2026_12_23_02_JoinSplitAlbums`, description
"Join albums that a scan split". For each library that has been scanned (`LastScan != default`), in `CreatedAt`
order, it resolves `IIndexerService` from the scope and calls `JoinAlbums(library)`. It logs one line per library.
`Apply` already logs each join (`Joined {Count} albums into {Album}`).

- From the database alone: no file is read, and an offline music folder works too.
- Idempotent: a second run plans the same joins, finds the albums already joined (`Apply` returns no change) and
  writes nothing new.
- Stopped in the middle: each library's tracks move in one transaction (`Apply`), so no album is half joined. The
  cleanup after it (empty albums, credits, search text) is repeated in full by the next run, which happens on the next
  start because the migration is recorded only after every library is done. Scans wait until then.
- A fresh database records it without running (the runner does this already).
- A new album `Apply` makes with no artwork resets its files' `UpdatedAt`, so the next scan reads them and finds the
  artwork. This is what #455 does after a scan. In the migration it is rare: the target is usually one of the pieces,
  which has artwork.

### 3. A backup before data migrations too

Today the backup is only made when an EF migration is pending. A database already on #455's schema (main builds after
#345, or a second start after the EF step) would run the data migration with no backup. Change:

- `CoralServer.BackUpBeforeMigrating` also makes the copy when a data migration is pending on a database with tracks
  (`DataMigrationRunner.Discover()` Ids minus the `DataMigrations` table, the same "new database" rule the runner
  uses). The name stays `coral-before-<last EF migration>.db` when an EF migration is pending, else
  `coral-before-<first pending data migration Id>.db`. One copy per start, made before anything changes, and the
  old-copy rule stays (only the newest is kept).
- Next to each copy, `<copy>.pending` lists the data migrations still to run when it was made. When a data migration
  failed or was stopped, the next start keeps that copy and makes none: a new one would hold the half-migrated
  database and delete the only copy from before the update (found in review).
- It still runs in `InitializeDatabases`, before the hosted services start. When the copy fails, the server stops
  with `DatabaseBackupException`'s existing lines, as today. No new copy.

### 4. An old album id opens the joined album

iOS and Desktop save album downloads under the album id (`album:<id>`, Desktop's `downloads.json`, iOS's
`download_item`), and the saved tracks keep their album id. A join keeps one piece's id. The other pieces are
deleted, so their ids answer 404 today. The server has a redirect for merged artists (`ResolveArtistId`), none for
albums. User decision: the server only, no app change.

- New table `AlbumRedirects` (model `AlbumRedirect`): `FromAlbumId` (key), `ToAlbumId`, and the own key of the album
  that went away (`Name`, `ReleaseYear`, `DiscTotal`, `TrackTotal`, `GroupKey`). No foreign key: the target can go
  away too, and then the chain goes on from its own redirect. One EF migration (`AddAlbumRedirects`), which also makes
  the start take a backup.
- Written in `AlbumJoins.Apply`, in its transaction: every album it leaves empty gets a redirect to the album that got
  most of its tracks (the same pick as for its favourites). So it works for joins after a normal scan (#455) and for
  the migration, and when a joined album is emptied by a split.
- Also written at the end of a scan by `MoveFavorites`, for an album that indexing emptied (a tag change moved its
  tracks, for example a year fixed so a piece can join). Found by the tests: without it, a piece emptied this way
  answered 404. Not in a stopped scan (`CutShort`): there the context can hold unsaved changes.
- **Split again**: when `Apply` or a scan (`GetAlbumBulk`) makes a new album for a key, and a redirect has that key,
  the album is made again with the old id, and the redirect goes (`AlbumRedirects.DeleteGivenBack` at the end of each
  scan). When an album with that key already exists, the redirect points to it. So the old ids open the pieces again.
  A joined album's own id opens the piece it was before the join (as a joined album it had another key).
- `AlbumRedirects.Resolve(context, id)`: the id itself when the album exists, else it follows the redirects (at most
  16 steps, as for artists), else null (404 as today).
- Used by every endpoint an app calls with a saved album id: `GET /api/albums/{albumId}`, `/{albumId}/tracks`,
  `/{albumId}/recommendations`, `POST /api/albums/{albumId}/analyse`, `POST /api/downloads/albums/{albumId}`,
  `POST` and `DELETE /api/favorites/albums/{albumId}`, and `GET /api/artwork?albumId=` (Desktop's covers). The answer
  has the joined album's id. Same routes and shapes, so `openapi.json` and the client models don't change.
- Artwork by artwork id (`/api/artwork/{artworkId}`, what iOS saves) gets no redirect: a piece's artwork row goes
  with it unless it moves to the target.

What a downloaded piece looks like in the apps after the join (from reading the app code; not run here):
- **Plays**: yes. Files are named by track id, and track ids stay.
- **iOS**: the Downloads row keeps its saved title, artist line and artwork (downloads pin the cover file). Album
  details for offline use stay under the old id, as saved. The library list loses the old id at its next refresh, so a
  tap from the downloaded track to its album opens the joined album only online (`GET /api/albums/{old}` answers it).
  A re-plan (`POST /api/downloads/albums/{old}`, after an expired link) gets the joined album's tracks, so the row
  then downloads the whole joined album.
- **Desktop**: the row keeps its saved title. Its cover comes from `/api/artwork?albumId=<old>` and shows the joined
  album's cover. Downloads with the built-in server don't exist, so testers don't see this.

## Files

- `src/lib/Coral.Services/Indexer/IndexerService.cs`: `JoinAlbums` out of `FinalizeIndexing`, on `IIndexerService`.
- `src/lib/Coral.Services/Indexer/AlbumJoins.cs` or `AlbumSearchText.cs`: the `join:` albums of a library for the
  search text refresh (small helper).
- `src/lib/Coral.Services/DataMigrations/JoinSplitAlbums.cs` (new).
- `src/server/Coral.Api/CoralServer.cs`: the backup also for pending data migrations.
- `src/lib/Coral.Database.Models/AlbumRedirect.cs` (new), `src/lib/Coral.Database/CoralDbContext.cs`, and the
  migration `…_AddAlbumRedirects.cs` (new).
- `src/lib/Coral.Services/Indexer/AlbumRedirects.cs` (new): `Resolve`, `Add`, `OldIds` and `DeleteGivenBack`.
- `src/lib/Coral.Services/Indexer/IndexerService.cs`: also `GetAlbumBulk` gives an old id back, and `MoveFavorites`
  writes redirects at the end of a scan.
- `src/lib/Coral.Services/Indexer/AlbumJoins.cs`: write redirects, reuse an old id on a split.
- The services behind those endpoints resolve the album id first (the controllers stay as they are):
  `LibraryService.GetAlbum` (album and tracks) and `GetRecommendationsForAlbum`, `AnalysisRequests.AnalyseAlbum`,
  `TrackDeliveryService` (album downloads), `FavoritesService.AddAlbum` and `RemoveAlbum`,
  `ArtworkService.GetAlbumArtwork`.
- `tests/lib/Coral.Services.Tests/IndexerServiceTests.Migration.cs` (new): the migration and redirect tests below.
- `tests/lib/Coral.Api.Tests/ScanAnalysisQueueTests.cs`: its fake indexer gets `JoinAlbums`.
- `tests/lib/Coral.Api.Tests/DatabaseVersionTests.cs`: backup cases for data migrations.
- One schema change (`AlbumRedirects`). No new endpoint, DTO, `openapi.json` or client model change.

## Copy

Log lines only, no UI text.

| Before | After |
|---|---|
| — | `Joined {Joined} and split {Split} albums in {Path}` |
| — | Data migration description: `Join albums that a scan split` |
| — | `Kept the database copy {Backup}` (a start that keeps the copy from before a data migration that runs again) |

## Tests

`IndexerServiceTests.Migration.cs`, migration part (real files with invented tags, real scan, the test database):

- **Old library**: a helper makes the state a scan before #455 left. It scans the three layouts (iTunes `Music/Ana`,
  `Music/Bo`, `Music/Cy` "Hits Mix"; iPod `F03`/`F17`/`F41` "Road Songs"; one folder "VA - Summer Hits" with an album
  artist per track), plus normal albums, a Downloads folder of untagged files and two "Greatest Hits" in one folder.
  Then it puts each track back on the album of its own key (as the old scan did), deletes the `join:` albums, and sets
  `OwnAlbumTagged` to null (as the EF migration leaves it).
- Running the migration gives the same albums (as path sets, with name, year, artists) as one scan with #455.
- **Main test**: after the migration, (a) a normal scan writes nothing and changes nothing, (b) a scan that reads
  every file again (all `UpdatedAt` reset) also gives the same album ids, track albums, added dates, artists, search
  text and favourites.
- Kept: a play, a playlist entry, a hidden track, a track favourite, an album favourite on a piece (moves to the
  joined album), the key/BPM of a track and its embedding row, and the oldest added date.
- Runs twice: the second run changes nothing.
- Stopped in the middle: a run cancelled before it starts changes nothing and the next run joins, and a run where
  `Apply` committed but the rest did not (call `AlbumJoins.Apply` alone, then the migration) ends equal to one clean
  run, with no empty albums and the right search text.
- An offline library (its folder removed) still joins.
- A fresh database records it without running it: the runner's existing rule, tested in `DataMigrationRunnerTests`.

Redirect part (real scans):
- After the migration: each piece's old id gives the joined album in `Resolve`, `LibraryService.GetAlbum` and a
  favourite by old id. An id that never existed stays null.
- A join by a normal scan (Bo's year fixed), then a split again (the year contradicts again): the emptied piece's id
  opens the joined album, then is a real album again with the same id, and the joined album's id opens its piece.
- The end-to-end run checks the endpoints over HTTP (album, tracks, download, artwork by album id).

`DatabaseVersionTests`:
- A database with tracks, its EF migrations applied and one data migration not recorded: the copy is made, named after
  that data migration. With none pending: no copy. A new database: no copy. No space: `DatabaseBackupException`, and
  the data migration has not run.

Existing tests: `dotnet test tests/lib/Coral.Services.Tests` and `tests/lib/Coral.Api.Tests`.

End to end, by hand in `/job/work` (not in the repo):
1. Build main before #455 (`8be100a4`) in a worktree. Run it on a scratch data folder with an invented library of the
   three layouts and scan it. Its pieces show as separate albums.
2. Stop it. Start this branch on the same data folder: the backup appears in `backups/`, the log shows the joins, the
   album list shows one album per release, the favourite and the play counts are still there.
3. Scan again, then force a full re-read. The album list and ids stay the same.
4. Also run `.kiruna/scratch-api.sh` on the coral-lib copy (real albums with analysis): the migration runs and no
   album changes there.

## How the user can try it on a copy of a database (for the pull request)

1. Stop Coral. Copy the data folder (`coral.db`, plus `embeddings.db` and `Extracted Artwork` if you want covers and
   radio) to a new folder.
2. Start this build on the copy with its own port, for example:
   `CORAL_Paths__Data=/path/to/copy ASPNETCORE_URLS=http://127.0.0.1:5099 dotnet run --project src/server/Coral.Api --no-launch-profile -p:SkipFrontendBuild=true`
   The music folders must be at the same paths only for step 4.
3. The log shows `Copied the database to …backups/…`, the `Joined … albums into …` lines, and
   `Data migration 2026_12_23_02_JoinSplitAlbums done`.
4. Scan the library in Settings. No `Joined` or `Split` line follows, and the album count stays the same.
5. Compare: album count before (in the copy's backup) and after, with `sqlite3 coral.db "select count(*) from Albums"`.

## Open questions

- **Downloads in the apps**: decided, the server only (section 4). No follow-up task for the app lists for now.
- **Redirects from regroups during indexing** (`_albumMoves`, a changed tag): added after all (see section 4), because
  a join after a normal scan often comes from such a change.
- **Which libraries**: all scanned libraries, also ones whose folder is offline. Never-scanned libraries have no tracks.
- **Backup when only a data migration is pending**: I assume every future data migration should get one too (simpler
  than a flag per migration). It costs one copy of `coral.db` per start that has a pending data migration.
