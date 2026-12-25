# 507: Changing many tracks at once is faster in large libraries

## In the app now

I ran main's server twice with the test library: once as it is (300 tracks), once grown to 28,752 tracks. In each I
added a folder with 300 short files, changed all their titles, and scanned again. Search found all 300 new titles.

| | 300 tracks in the library | 28,752 tracks |
|---|---|---|
| Add 300 new files | 6.3 s | 21.3 s |
| Scan 300 changed files | 2.1 s | 10.1 s |

One run each, and the two servers ran at the same time. The files and the work are the same. Only the library differs.

I also started the server on a database that a killed migration leaves behind: Entity Framework's row in
`__EFMigrationsLock` is still there. **Coral was not up after 45 s** (a normal start takes 6 s), and the log stops after
the backup. So "survives a kill" needs a fix of its own.

## Why it is slow

`TrackSearch`, `AlbumSearch` and `ArtistSearch` are FTS5 tables with `id UNINDEXED`. The update and delete triggers run
`DELETE FROM TrackSearch WHERE id = old.Id`. FTS5 finds a row fast only by its text or its rowid, so SQLite reads the
whole table. The plan says `SCAN TrackSearch VIRTUAL TABLE INDEX 0:`. On the grown test library this costs 7.6 ms a
track. Deletes and artists have the same fault.

## Goal

- A change of one track costs well under 1 ms in the search table at 28,752 tracks.
- Search gives the same hits in the same order.
- The migration takes seconds, and Coral starts again after a kill at any moment.
- The workaround of #475 is gone.

## What changes

### 1. A small table that knows each search row

One for each search table, for example:

```sql
CREATE TABLE TrackSearchRows (SearchRow INTEGER PRIMARY KEY, Id TEXT NOT NULL);
CREATE INDEX IX_TrackSearchRows_Id ON TrackSearchRows (Id);
```

The triggers find the search row there and use its rowid:

```sql
CREATE TRIGGER Tracks_fts_au AFTER UPDATE OF SearchText ON Tracks BEGIN
    DELETE FROM TrackSearch WHERE rowid IN (SELECT SearchRow FROM TrackSearchRows WHERE Id = old.Id);
    DELETE FROM TrackSearchRows WHERE Id = old.Id;
    INSERT INTO TrackSearchRows(Id) VALUES (new.Id);
    INSERT INTO TrackSearch(rowid, id, search_text)
        SELECT max(SearchRow), new.Id, new.SearchText FROM TrackSearchRows WHERE Id = new.Id;
END;
```

All nine triggers (insert, update, delete for tracks, albums, artists) change this way.

**Why not the rowid of `Tracks`:** its key is a Guid, so SQLite may give its rows new rowids in a `VACUUM` or when a
migration builds the table again. Coral's backup before a migration is a `VACUUM INTO`. A restored backup could then point
search at the wrong tracks. `SearchRow` is an `INTEGER PRIMARY KEY`, which never changes this way.

**Prototype** (28,752 made-up rows, SQLite 3.46 in Python):

| | Old | Lookup table | Change the row in place | Index inside FTS5's own table |
|---|---|---|---|---|
| Edit 1 | 11.8 ms | 0.45 ms | 0.31 ms | 0.40 ms |
| Edit 1,000, each | 10.9 ms | 0.18 ms | 0.09 ms | 0.15 ms |
| Delete and add, each | 10.9 ms | 0.22 ms | 0.22 ms | 0.22 ms |
| Fill or build once | | 0.05 s | 0.05 s | 0.02 s |
| 50 searches the same at once | | yes | yes | yes |
| 50 searches the same after edits | | yes | **no** | yes |

The lookup table is my choice. In place is faster, but hits with the same score change their order after an edit. An
index inside FTS5's own table depends on how FTS5 stores its data.

### 2. The migration

`SearchRows` creates the three tables, fills them from the rowids the search tables have now, and replaces the triggers.
The search tables are not written, so hits, scores and order stay. Rows that are double or left over in an old database
are kept and handled as before (the index on `Id` is not unique). `Down` puts the old triggers back.

It runs in one transaction, so a kill leaves the old state. Then `CoralServer.InitializeDatabases` removes a leftover
row of `__EFMigrationsLock` before it migrates. This is safe there: the server holds `coral.lock`, so no other
server is migrating this folder. Coral.Cli does not take `coral.lock`, so it does not remove the row.

### 3. The workaround goes

- `SearchIndex.UpdateTracks` and `UpdateAlbums` (drop the trigger, write, create it again) go.
- `TrackSearchText.RefreshMany` and `RefreshRows` go. `Refresh` does it for any number of tracks: it reads 500 at a
  time and writes in one transaction, or in the caller's.
- `ReadReleaseTags`, `AlbumSearchText.Refresh` and the regroup in `IndexerService` use that.
- `ReadReleaseTags` then fills the search tables once more (`SearchIndex.Refill`). It reads files by their paths, so
  without this, tracks with the same score would change their order in an upgrade from before #475.
- Coral.Cli's two commands that empty and fill the search tables must also fill the new tables. They share that
  method, in one transaction.

No API, name or copy changes. `openapi.json` stays the same.

## Files

- `src/lib/Coral.Database/Migrations/*_SearchRows.cs` (new, with its Designer file). It holds the SQL, and the tests use the same SQL.
- `src/server/Coral.Api/CoralServer.cs`: the leftover lock.
- `src/lib/Coral.Services/Indexer/SearchIndex.cs`, `TrackSearchText.cs`, `AlbumSearchText.cs`, `IndexerService.cs`,
  `src/lib/Coral.Services/DataMigrations/ReadReleaseTags.cs`
- `src/tools/Coral.Cli/Commands/RebuildSearchTextCommand.cs`, `BenchmarkCommand.cs`
- `tests/lib/Coral.TestProviders/TestDatabase.cs`: uses the migration's SQL, not its own copy. It also fills the search
  tables a second time after the triggers did. That goes.
- `docs/plans/475-…md` and `489-…md`: one line each, that this task replaced the workaround.

## Tests

- **Reads the whole table again** (`SearchRowsTests`, new): takes every statement of the nine triggers from the
  database, asks SQLite for its plan, and fails on a full read. It also runs on the old triggers, where it must fail.
- **Same hits:** the old and the new triggers get the same edits, deletes and inserts. 50 searches must give the
  same ids in the same order.
- **Migration:** from the version before, with double and leftover rows. 50 searches are compared before and after.
  An edit and a delete after it reach search. `Down` works.
- **Backup:** after a `VACUUM INTO` copy, an edit still changes the right row.
- **Kill:** a database with a leftover lock row starts. By hand: `kill -9` at several moments of the migration on the
  28,752-track library, then a start and the 50 searches.
- **`AlbumNamesSpeedTests`:** today it reports every `SearchText` update as a full read, because a trigger exists. It
  will read the trigger's real plan.
- **Existing tests:** Coral.Services.Tests, Coral.Api.Tests and Coral.Api.EmbeddedTests.
- **Measured before and after** at 28,752 tracks: an edit of 1 and of 1,000 tracks, a scan with 1,000 changed files, the
  migration, and the refresh of all search texts (the workaround took under 4 s).
- **In the app:** the table at the top again, and 50 searches through `/api/search` on the test library before and after.

## Results

28,752 tracks, main and this branch. Other work kept the machine busy, so compare the two columns and not the times alone.

| | main | this branch |
|---|---|---|
| Edit 1 track, in SQLite | 6.3 ms | 0.05 ms |
| Edit 1,000 tracks, in SQLite | 6.6 s | 0.23 s |
| Scan 1,000 changed files | 47.2 s | 15.2 s |
| Tag editor, 1,000 tracks, until search finds all | 48.9 s | 21.2 s |
| Tag editor, 1 track, until search finds it | 2.1 s | 2.1 s |
| Add 1,000 new files | 40.4 s | 39.4 s |
| Write all search texts again (main: the workaround) | 2.1 to 3.8 s | 6.1 to 6.2 s |
| The migration | | 0.1 to 0.3 s, once 2.5 s |

- New files cost the same, because the insert trigger never read the whole table.
- `kill -9` at 11 moments, 4 of them while `SearchRows` was pending or running: each next start worked, and 50 searches
  on the search tables gave the same.
- 50 searches through `/api/search` on the test library: the same answers from main and this branch on one database.
  After an upgrade from a version before #475, 48 are the same. In the other two, albums with the same score are now in
  the order they were added. Main's upgrade mixed them.

## Risks

- **All search texts at once** may be slower than with the workaround: about 5 s in the prototype for 28,752 rows, against
  under 4 s. It runs once per library. If the real number is above 15 s, I say so before I remove `RefreshMany`.
- **The tag editor (#463)** is in main since the plan was written. This migration comes after its own.
- **A scan has other costs.** The 2.1 s for the small library stays.

## Open questions

None that stop the work. Assumptions:

- Albums and artists get the same fix as tracks.
- The fix for the leftover lock belongs here, because the task asks that the migration survives a kill.
- Notes 528 and 554 are not in the repo or in this box, so I can't remove them. When the code is done I suggest one note
  that replaces both.
