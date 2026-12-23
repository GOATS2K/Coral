# 453: "Recently added" follows the dates of your files on a folder's first scan

## Goal

After a folder's first scan, every album was "added" at the moment Coral read it, so Home's "Recently added"
(`GET api/albums/recently-added`, `LibraryService.GetRecentlyAddedAlbums`, ordered by `Album.CreatedAt`) showed a
random slice of the library. A tester with 27,000 tracks asked for real dates.

- On a folder's **first scan**, a new album's `CreatedAt` is the oldest date of its files.
  - A file's date is the older of its created and modified time (UTC).
  - Dates before 1995-01-01 and dates in the future are ignored.
  - An album with no usable file date keeps the time Coral found it.
- Music found **after** the first scan keeps the time Coral found it, as today.
- Libraries that are already scanned get the same dates once, after the update. This uses only the file dates on disk and
  reads no audio or tags.
- **Never** change the date of an album that came in after its folder's first scan. When Coral can't tell, it leaves the date.
- No new sort options, endpoints, DTO fields or copy.

## What changes

### 1. File date (new, `src/lib/Coral.Services/Indexer/FileDates.cs`)

One small static helper that both the scan and the migration use:

```csharp
/// The file's added date: the older of created and modified, or null when neither is from 1995 up to now.
public static DateTime? Added(DateTime createdUtc, DateTime modifiedUtc, DateTime nowUtc)
public static DateTime? Added(FileInfo file)
```

- The floor is 1995-01-01 UTC, and the ceiling is now plus 1 day, which allows for clock skew between a NAS and the server.
- On Linux, .NET's `FileInfo.CreationTimeUtc` is the birth time when the file system has one, else the older of the change
  and modify times (checked in the runtime's `FileStatus.Unix.cs`). Taking the older of the two dates is safe either way.
- A copied library has new birth times and kept modified times (as `/music` in the box does). The older date wins.

### 2. First scan (`IndexerService.cs`)

- In `IndexDirectoryGroups`, a scan is a first scan when the stored library's `LastScan == default`. `FinalizeIndexing` sets
  `LastScan` only when a scan finishes, so a first scan that was stopped and started again still counts as first.
- `IndexDirectory` already has each folder's `FileInfo`s from the listing, so the dates cost no extra disk access. It passes
  each file's date with its track.
- `GetAlbumBulk`'s `createFunc` notes the albums it creates during a first scan in a new field
  `Dictionary<Guid, DateTime> _albumDates` (album id → oldest file date so far). Albums that already exist,
  for example from another folder, are never added, so their dates stay.
- Every track indexed into an album in `_albumDates` lowers that album's date. This covers an album spread over CD1/CD2
  folders or over batches.
- After each batch save (next to `MarkFilesRead`) and in `FinalizeIndexing`, the new dates are written with one
  `ExecuteUpdate` per album: `CreatedAt = date WHERE Id = id AND CreatedAt > date`. A date only ever moves back. The field is
  cleared with the other per-scan fields.
- In `FinalizeIndexing` the dates are written right after `MarkFilesRead`, **before** favourites move, empty albums go and
  albums are refreshed. #455, built at the same time, joins pieces of an album in that later part of `FinalizeIndexing`,
  so the joined album can take the oldest date. Whoever merges second checks that both still hold.
- Track and AudioFile `CreatedAt` stay as they are. Only the album's date shows in "Recently added".
- Known limit: when a first scan is stopped and run again, an album saved in the first run is not lowered by its tracks
  read in the second run. Its date is still a file date, from the files read first.

### 3. Libraries already scanned (new data migration, `src/lib/Coral.Services/DataMigrations/DateFirstScanAlbums.cs`)

`IDataMigration` with Id `2026_12_23_01_DateFirstScanAlbums`, run once by the `DataMigrationWorker`, as
`ReadKeyAndBpmTags` is. Coral stores no record of when a first scan ended, so the migration finds it from the albums'
own dates:

1. For each library with `LastScan != default`, take the albums whose tracks are **all** in that library. An album that
   shares tracks with another folder is left as it is.
2. Order them by `CreatedAt`. The first scan starts with the first album added at or after the library's `CreatedAt` (minus
   1 minute), and only when that album came less than **10 minutes** after the library's `CreatedAt`. Otherwise Coral
   can't tell where the first scan is, for example when its albums were made again or merged away later. Then the
   library is left as it is, and the log says so. The walk goes on while each next album came less than 10 minutes after
   the one before, and not after `LastScan`. During a scan, albums come seconds apart. In the test library, all 34 albums
   came within 16 s of the folder.
3. Those albums get the oldest file date of their tracks, using `FileDates.Added` on the file on disk (a stat, no read).
   When a file is missing (a folder that is offline), the stored `AudioFile.UpdatedAt` is used as its modified time, and
   that is the file's modified time once it is read. A date only moves back, never forward.
4. It saves in batches of 500 albums and logs one line per library: how many albums got dates and how many were left.

Why this is safe for the library with years of real dates:
- An album that came in after the first scan is more than 10 minutes after the burst. It is never touched.
- A burst that starts more than 10 minutes after the folder was added is never taken as the first scan. So when the first
  scan's albums are gone, a later import is not dated.
- First scan albums only move back, before the library's `CreatedAt`. So every later album stays above them, in the same
  order as before.
- A folder with no added date of its own (an old install) is left alone: its first album is never within 10 minutes of
  that date. The user checked this on two real libraries.
- After the first gap the walk stops, so a gap from a restart in the middle of a scan leaves the rest of the albums as they were.

The migration is idempotent. On a second run, the albums it already moved come before the library's `CreatedAt`, and the
rest of the burst is found as before.

### 4. Not changed

- `GetRecentlyAddedAlbums`, the API, `openapi.json`, `schema.d.ts`, `Models.g.cs`, Coral.Web, Coral.Desktop and Coral.iOS.
- No schema migration and no config version.

## Files

- `src/lib/Coral.Services/Indexer/FileDates.cs` (new)
- `src/lib/Coral.Services/Indexer/IndexerService.cs`
- `src/lib/Coral.Services/DataMigrations/DateFirstScanAlbums.cs` (new)
- `tests/lib/Coral.Services.Tests/FileDatesTests.cs` (new)
- `tests/lib/Coral.Services.Tests/IndexerServiceTests.cs`
- The scan and migration tests are in `IndexerServiceTests.cs`, which has the helpers to make dated test files.

## Tests

Unit and integration tests (xUnit, in-memory SQLite, temp folders with copies of `tests/Content` files, dates set with
`File.SetLastWriteTimeUtc`):

- `FileDates`: the older of the two dates wins, dates before 1995 are ignored, future dates are ignored, and with no usable
  date the result is null.
- First scan: an album gets its oldest file's date. An album over two folders (CD1, CD2) gets the older of the two
  folders. An album whose files all have bad dates keeps the scan time.
- Rescan: a new album gets the scan time. The first scan's albums keep their file dates. A changed file does not move its album.
- A second folder's first scan dates its own new albums. An album that already exists from the first folder keeps its date.
- First scan stopped and run again: the albums saved in the first run keep a file date, and the new ones get theirs.
- Migration: a library whose first album came 2 hours after the folder was added is left as it is, and the log says so.
- Migration: the burst's albums get file dates. An album added 2 hours after the burst keeps its date, as does an album
  with tracks in two folders. A missing file uses the stored modified time. A date never moves forward. A second run
  changes nothing. A library that was never fully scanned (`LastScan == default`) is skipped.

By hand, with the branch's API on the test library (`.kiruna/scratch-api.sh`, a copy of coral-lib):
- Its data was scanned on main, so the migration runs on start. Check that `GET api/albums/recently-added` is now in
  file-date order, from 2026-10 files back to the 2015 files, compared with `find /music -printf '%T+'`.
- Add a second scratch folder with one new album and trigger a scan. The new album must come first, with today's date.
- `dotnet test tests/lib/Coral.Services.Tests` and `tests/lib/Coral.Api.Tests` pass.

## Open questions

- **The 10 minute gap** is a guess about how far apart albums come during one scan. A smaller gap is safer, because it stops
  sooner and leaves more albums as they were. Albums found by the file watcher within 10 minutes after a first scan
  ends would get file dates too. I think that is rare enough to accept.
- **Held first scans**: a first scan held for the GPU answer or download can start more than 10 minutes after the folder was
  added. Coral stores no record of how long a scan was held, so such a library is left with its scan dates. That is the
  safe side. It gets file dates only when the user scans the folder again from the start (removes and adds it).
- **Track dates**: only albums get file dates. Nothing in Coral lists tracks by `CreatedAt` today, so I leave tracks as
  they are.
- Missing: nothing. No endpoint, name or copy is needed.
