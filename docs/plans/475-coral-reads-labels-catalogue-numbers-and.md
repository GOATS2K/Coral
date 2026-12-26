# 475: Coral reads labels, catalogue numbers, UPCs and full dates from every kind of file

## In the app now

Labels and catalogue numbers are not in the API or the apps. Search uses them, so I tried search. I signed in to the
coral service (main's server, the test library: 31 albums, 33 FLAC, 536 M4A and 27 MP3 files) and called `GET /api/search`:

- An FLAC album's label (in `LABEL`) and its catalogue number: found, 1 album.
- That album's UPC (in `UPC`): nothing found.
- An MP3 album's label (in `TPUB`, ATL's `Publisher`): nothing found.
- An M4A album's label (in `----:com.apple.iTunes:label`, lower case): nothing found.

I read the test library's files with ATL 7.22 (`/job/work/probe`). M4A files use lower-case names (`label` in 235
files, `catalognumber` 94, `upc` 215) and also `PUBLISHER` (104), `LABEL`, `UPC` and `CATALOG`. ATL's names are case
sensitive, so it maps none of them. Every date in the test library is a year alone. None of its track numbers is
above 9999.

**Checked first, as asked:** a rescan never changes an album's label or catalogue number. `GetAlbumBulk` sets them
only in `createFunc`, when the album is new. `UpdateTrackBulk` never touches `Album.LabelId` or
`Album.CatalogNumber`. `AlbumJoins` copies them from one of the joined albums (`AlbumJoins.cs:496`). Which album that
is depends on the scan.

## Builds on #462

#462 (PR #349, loose files get their own cover) also changes the scan. It is finished and waits for the user. Its
branch `kiruna/462-fixed-loose-tracks-showing-another-track` is merged into this branch (merge `de94650a`, no
conflicts), and this task builds on it. The pull request says at the top: "Goes in after #462 (PR #349). Merge that
one first." If #462 changes before it is merged, I merge it again.

What this means for the plan:

- `IndexDirectory` now calls `ReadTracksInDirectory` twice: for the folder's files, and again for loose files stored
  before (`StoredLooseFiles`). The track number rule sits in `ReadTracksInDirectory`, so it covers both.
- `GetAlbumBulk` gives a loose file with its own picture its own album (`LooseFiles.AlbumName`, key `file:<path>`).
  It has no album tag, so it gets no label, catalogue number, UPC or full date (see the folder album rule below).
- #462's correction runs on the first scan after the update (`MusicLibrary.LooseFilesPending`) and reads loose files
  again. This task's data migration runs at start, before any scan (scans wait for data migrations). So the order is
  always: data migration, then #462's correction. Both write the same `Own…` values from the same files.
- The new EF migration comes after #462's `20261223211018_LooseFilesPending`, and the model snapshot is built on it.
- `InheritDate` in #462 is about the added date (`CreatedAt`). This task's `ReleaseDate` is a different column and
  does not touch it.

## Goal

- A scan stores label, catalogue number, UPC and the full release date for FLAC, MP3, WAV, AIFF, M4A and OGG.
- All four follow the files. The result is the same for any scan order.
- Search finds the label, catalogue number and UPC.
- A track number above 9999 counts as no number.
- Libraries that exist get this once, with no change to their files, albums or ids.

## What ATL gives (7.22 source, read in /tmp/atl)

| Value | ATL property | Names it maps | Left in `AdditionalFields` |
|---|---|---|---|
| Label | `Publisher` | Vorbis `PUBLISHER`, ID3v2 `TPUB`/`TPB`, MP4 `©pub`, APE `PUBLISHER` | `LABEL`, `ORGANIZATION`, MP4 `label`, `PUBLISHER` |
| Catalogue no. | `CatalogNumber` | Vorbis `CATALOGNUMBER`, `LABELNO`; ID3v2 `TXXX:CATALOGNUMBER`; MP4 `CATALOGNUMBER` (upper case only) | MP4 `catalognumber`, `CATALOG` |
| UPC | none | none | `UPC`, `BARCODE`, `EAN` (any case) |
| Date | `Date` (DateTime) | Vorbis `DATE`, ID3v2 `TDRC`, `TYER`+`TDAT`, MP4 `©day`, WAV `info.ICRD` | |

WAV and AIFF tags are mostly in their ID3v2 chunk, which ATL reads with the ID3v2 names above.

ATL keeps the date as a `DateTime`. "2021" becomes 1 January 2021 and "2021-05" becomes 1 May 2021. ATL's own
"year only" flag is private. `DateTime.TryParse` fails on a date that can't exist ("2021-02-30"), and then ATL gives
no year at all. So Coral needs the date text as written. `AtlFile` already reads two private ATL members by
reflection. A new `AtlFile.DateText(track)` reads the date text the same way: from the track's tag reader
(`Track.fileIO.Metadata`, the first reader with a date) it takes `RECORDING_DATE`, or `RECORDING_YEAR` with
`RECORDING_DAYMONTH`. If ATL changes and this fails, it returns null and the album keeps its year only. A test fails
when that happens, so an ATL upgrade can't break it quietly.

## What changes

### Reading the tags: `Indexer/ReleaseTags.cs` (new)

One static class turns an `ATL.Track` into a record `ReleaseTags(string? Label, string? CatalogNumber, string? Upc,
string? Date)`:

- **Label:** the first non-empty value of `LABEL`, `ORGANIZATION`, `Publisher`, matched in any case. LABEL comes first
  because it is the most specific name.
- **Catalogue number:** `CatalogNumber`, then `CATALOGNUMBER`, `CATALOG`, `LABELNO` in any case.
- **UPC:** `UPC`, `BARCODE`, `EAN` in any case. Spaces and dashes are taken out. Only digits are kept as a UPC
  (8 to 14 of them). Anything else is ignored.
- **Date:** parsed from `AtlFile.DateText`. Accepted forms: `YYYY`, `YYYY-MM`, `YYYY-MM-DD`, `YYYYMMDD`, `YYYYMM`,
  also with `/` or `.` between the parts, and also with a time after them (`T…` or ` …`, which is dropped). The
  result is "2021", "2021-05" or "2021-05-14". A month or day that can't exist leaves only the year. The date is kept
  only when its year is the year the album is grouped by (`atlTrack.Year`). Otherwise it is that year alone.
- **A date that can't exist counts as its year, for the date only.** ATL gives no year at all for "2021-02-30" (its
  `DateTime.TryParse` fails), so the album is grouped with no year, as now. Grouping never uses Coral's own reading
  of the date: the year it groups by is always ATL's `atlTrack.Year`. So no album splits or joins, now or when a
  folder is read again later (a changed file, the #463 tag editor). Such a track's `OwnReleaseDate` is "2021", and
  its album's `releaseDate` is "2021". `releaseYear` stays null, as ATL gives it.
- **Sorting** uses the year of `releaseDate` when `releaseYear` is null. So an album with "2021-02-30" sorts with
  2021.
- Each value is trimmed and goes through `TextSanitizer`. When a tag has more than one value, the first one is used:
  a tag written twice (ATL joins the values with U+02F5), or two values in one tag ("One;Two" gives "One").

`ReadTracksInDirectory` also sets `TrackNumber` to null when it is above 9999, right after `AtlFile.Read`. Then every
later step (sorting, the file name rule for untagged files) sees no number.

### Stored per track, then per album (order does not matter)

Like the `Own…` fields it has now (`OwnReleaseYear` and others), each track keeps the values of its own tags:

- `Track.OwnLabelId` (a `RecordLabels` id with no foreign key), `Track.OwnCatalogNumber`, `Track.OwnUpc`,
  `Track.OwnReleaseDate`. No foreign key: SQLite adds one by building `Tracks` again, and that drops the triggers that
  keep track search in step (the first trial run lost track search this way). `UnusedLabels` deletes a label only
  when no album and no track has it.
- `Album.ReleaseDate` (new, text). `Album.Upc` exists already.

`CreateTrackBulk` and `UpdateTrackBulk` write the track's values on every read. `GetAlbumBulk` keeps setting a new
album's values from its first track, so a first scan shows them at once.

A new `Indexer/AlbumReleaseInfo.Refresh(context, albumIds)` sets each album's label, catalogue number, UPC and date from
its saved tracks. It follows the pattern of `AlbumTypes.Refresh`:

- For each value: the one most tracks have. Tracks without one don't vote. A tie goes to the smallest value
  (ordinal), and for labels to the smallest name. No value on any track: null. So a removed tag clears it.
- The date: the most precise dates of the album's year win. Among those, the most common one, and on a tie the
  earliest. With no date in that year: the year alone.
- An album without a year takes the year most of its tracks have a date of. When fewer than half of its tracks have
  a date of one year, its date is null. (QA: a folder of 347 loose tracks took a full date from 1 track.)
- Only albums with a name have them. A folder album (no track has an album tag) gets no label, catalogue number,
  UPC or full date at all: its date is its year alone, or null without a year. So one file never decides for a
  folder of loose files. The same goes for a loose file's own album (#462). Albums with a name keep the rule above:
  a label on a few tracks of a release still counts. A track stored before `OwnAlbumTagged` was kept counts as
  untagged when its album is named after its folder. `GetAlbumBulk` also starts such a new album with none.
- It writes only the albums that change, with `ExecuteUpdateAsync` in chunks, and returns their ids.

`RefreshAlbums` in `IndexerService` calls it after `AlbumTypes`, with each batch and after the scan. Joined albums
(`AlbumJoins`) get their values from all their tracks the same way.

### Search

- `AlbumSearchText.Build` gets the UPC. `Refresh` reads `Upc` too. It runs for the albums whose values changed.
- A track's search text uses the track's own label, catalogue number and UPC. The album's values can change after
  the track is saved, and the track's own values can't.
- `UpdateTrackBulk` stops writing the album's search text. That was built from one track's artists and the album's
  old values. `RefreshAlbums` runs `AlbumSearchText.Refresh` after each batch for the batch's albums, and after the
  scan for every album. It writes only the texts that change.
- `Coral.Cli`'s `RebuildSearchTextCommand` uses the same rules: it calls `AlbumSearchText.Build`, and adds the UPC
  and the track's own values.
- `DeleteEmptyArtistsAndAlbums` also deletes labels no album or track uses (`UnusedLabels`, like `UnusedGenres`).

### API

- `SimpleAlbumDto` (and so `AlbumDto`) gets `string? ReleaseDate` next to `ReleaseYear`: "2021", "2021-05" or
  "2021-05-14". `ReleaseYear` stays as it is. Mapperly maps it by name. `SearchService` builds `SimpleAlbumDto` by
  hand in two places, and they get it too. `MergePreviewReleaseDto` stays as it is: the server sorts its releases,
  and Desktop writes that type by hand.
- Rebuild writes `openapi.json`. Then `bun generate-client` and `generate-models.py` for Desktop. `VERSION`
  2.2.0 → 2.3.0 (an addition).
- Label, catalogue number and UPC stay out of the API. No app shows them, and there is no new UI.

### Sorting by release (server, web, desktop)

One rule everywhere releases are sorted by year: year (newest or oldest first, as now), then the date's precision
(full date, then year and month, then year alone), then the date in the same direction, then the name. The year
is `releaseYear`, else the year of `releaseDate`.

- Server: `ArtistListService` (the artist's picture from the newest release), `ArtistNamesService` (merge preview),
  `TrackDeliveryService` (an artist's tracks, album by album).
- Web: `lib/tracks.ts` `newestFirst`, `pages/Library.tsx` (`newest`, the Year sort, Oldest). One compare function in
  `lib/tracks.ts` is used by all of them. The web's newest order now breaks ties by name. Before, it used the date
  the album was added.
- Desktop: `ViewModels/LibraryPages.cs` (Year, Newest, Oldest, Artist), `ViewModels/Pages.cs` (other releases, the
  artist's releases). One helper in Desktop does it.
- The iPhone app gets it in its own task.

### Four-digit track numbers

The number column stays 24 px in the web (`.tr .n` in `index.css`) and in Desktop (`AlbumView.axaml`), so titles
stay where they are on every album. Four digits at today's size are about 40 px wide. A number above 999 is a little
smaller (web: 13 px in place of 16; Desktop: a `Viewbox` that shrinks it to 32 px, about 12 px). It keeps its right
edge at the column's edge and grows into the row's 12 px padding on its left. One to three digits stay centred as
now.

- Web: `.tr .n` is `flex-direction: row-reverse` with `margin: 0 auto` on its child. A child that fits is centred.
  A wider one keeps its right edge. `TrackRow` gives a number above 999 the class `wide`.
- Desktop: Avalonia doesn't arrange a control past a negative margin, so the album's rows get padding 4 on the left
  and a 32 px column. The title starts where 12 + 24 put it. The number, ▶ and the bars are centred in the
  column's right 24 px.

### Libraries that exist: once, with no change to the files

1. **EF migration `TrackReleaseTags`:** adds the columns. It copies each album's `LabelId`, `CatalogNumber` and `Upc`
   to its tracks' `Own…` fields, and `ReleaseYear` as text to `Album.ReleaseDate` and `Track.OwnReleaseDate`. Then a
   track whose file can't be read keeps its album's values. The same pattern as `TrackOwnReleaseFields`.
2. **Data migration `2026_12_24_01_ReadReleaseTags`** (like `ReadKeyAndBpmTags`): for every track whose file exists,
   it reads the tags with `AtlFile.Read`. That reads tags only, no audio. It sets the four `Own…` values, and the
   track number to null when it is above 9999. It reads the tracks in the order of their paths, so a folder's
   files are read one after the other, and reads 4 files at a time (`Parallel.ForEachAsync`, reads only, no
   database). It saves in batches of 500. A track an older scan stored without `OwnAlbumTagged` gets it from its
   file, as a scan sets it. Without it, a real album named after its folder ("Artist/Album/") would count as a
   folder album and lose its label, and a scan never reads its unchanged files again. Then it runs `AlbumReleaseInfo.Refresh`
   for all albums, `AlbumSearchText.Refresh` for those that changed, and rebuilds the search text of the tracks it
   read. Through the trigger `Tracks_fts_au` each track costs about 12 to 30 ms in a big library (its DELETE reads
   all of `TrackSearch`, since `id` is UNINDEXED): 6 to 7 minutes for 28,752 tracks. So
   `TrackSearchText.RefreshMany` does it in one transaction: it drops the trigger, writes the texts, fills
   `TrackSearch` once from `Tracks`, and creates the trigger again. That takes under 4 s for 28,752 tracks.
   Task 507 made the triggers fast and removed `RefreshMany`.
   Stopped in the middle, the transaction is rolled back and the trigger stays. A missing or unreadable file is skipped with a warning. It never moves a track between albums. Album and
   track ids, added dates, plays, playlists and favourites stay. Stopped half way, it runs again from the start, and
   the result is the same.
   The migration never changes `ReleaseYear`, `OwnReleaseYear` or any other grouping field. An album with a date
   that can't exist gets the year in `ReleaseDate` only, as in a scan.
3. Scans wait for data migrations (`DataMigrationStatus.Completed`), as they do now.

### Log lines (before → after)

The log is copy too. New lines only. No existing line changes.

- Data migration name (system info): — → "Read labels, catalogue numbers, UPCs and dates"
- A file that can't be read: — → "Couldn't read the tags of {File}: {Error}" (the same line `ReadKeyAndBpmTags` writes,
  with the error text at the end)
- At the end of the migration: — → "Read the tags of {Count} tracks in {Seconds} s. {Labels} have a label,
  {Catalogs} a catalogue number, {Upcs} a UPC and {Dates} a full date. Skipped {Skipped} missing or unreadable files."
- After a scan or the migration, when albums changed: — → "Updated the label, catalogue number, UPC or date of
  {Count} albums" (like "Updated the type of {Count} albums")
- When ATL's date text can't be read (an ATL change), at the start of the migration: — → "Couldn't read dates as
  written. Albums keep their year only."
- At the start of the migration (the user asked for a line at the start and the end, with the count and the time):
  — → "Reading labels, catalogue numbers, UPCs and dates of {Count} tracks"
- About every 30 s while it reads files: — → "Read the tags of {Done} of {Count} tracks"

**How long for 30,000 tracks:** QA measured 1,133 s for 28,752 tracks on a hard disk, and 6 to 7 minutes of that was
the search text through the trigger. Without the trigger that part takes seconds. About 12 minutes were left for
reading the files in the order of their ids, which jumps across the disk. Read in the order of their paths, 4 at a
time, a hard disk seeks much less, and a network drive answers 4 reads in about the time of one. The box has no hard
disk, so QA measures it again. With the files in the cache, the test library's 300 tracks take 0.9 s in all and
their files 0.12 s (0.4 ms a file). That is 12 s of reading for 30,000 tracks on a fast disk. It runs once, in the background,
after an update. The app works while it runs, and only scans wait. Stopping Coral in the middle is harmless: each
batch of 500 is saved whole, and the next start runs it again from the start. After it, #462's correction reads the
loose files again in the first scan.

## Files

- `src/lib/Coral.Database.Models/Album.cs`, `Track.cs`; a new migration in `src/lib/Coral.Database/Migrations`
- `src/lib/Coral.Services/Indexer/`: `ReleaseTags.cs` (new), `AlbumReleaseInfo.cs` (new), `UnusedLabels.cs` (new),
  `TrackSearchText.cs` (new, the track search text the indexer, the migration and Coral.Cli share), `AtlFile.cs`,
  `IndexerService.cs`, `AlbumSearchText.cs`
- `src/lib/Coral.Services/DataMigrations/ReadReleaseTags.cs` (new)
- `src/lib/Coral.Services/`: `SearchService.cs`, `ArtistListService.cs`, `ArtistNamesService.cs`,
  `Delivery/TrackDeliveryService.cs`
- `src/lib/Coral.Dto/Models/SimpleAlbumDto.cs`, `ArtistNamesDtos.cs`
- `src/tools/Coral.Cli/Commands/RebuildSearchTextCommand.cs`
- `src/server/Coral.Api/openapi.json` (build output), `VERSION`
- `src/clients/Coral.Web/src/api/schema.d.ts` (generated), `src/lib/releaseOrder.ts` (new), `src/lib/tracks.ts`,
  `src/pages/Library.tsx`, `src/index.css`, `e2e/track-numbers.spec.ts`
- `src/clients/Coral.Desktop/Api/Models.g.cs` (generated), `Api/ModelExtensions.cs`, `ViewModels/LibraryPages.cs`,
  `ViewModels/Pages.cs`, `Views/AlbumView.axaml`
- `docs/design/web/README.md` (the number column is 40 wide)
- Tests: `tests/lib/Coral.Services.Tests/` (below)

## How I will test it

Unit and integration tests in `Coral.Services.Tests`. The files are made in a temp folder from the test content, and
their tags are written with ATL, as `IndexerServiceTests` already does. ffmpeg makes the WAV, AIFF and OGG audio. Real
library names never go in the tests.

- `ReleaseTagsTests`: for each format (FLAC, MP3 ID3v2.3 and 2.4, WAV, AIFF, M4A, OGG), each name: `LABEL`,
  `ORGANIZATION`, `Publisher`/`TPUB`/`©pub`, lower-case M4A names, `CATALOGNUMBER`/`CATALOG`/`LABELNO`,
  `UPC`/`BARCODE`/`EAN`. Also the order when several are there.
- Dates: `2021`, `2021-05`, `2021-05-14`, `2021-05-14T10:30:00`, `20210514`, ID3v2.3 `TYER`+`TDAT`, `2021-02-30`
  (gives "2021"), `2021-13` (gives "2021"). Each one in every format. A test fails if `AtlFile.DateText` stops
  working after an ATL change.
- Track numbers: 2145709200 and 6357024 give none. 9999 stays.
- Indexer: change a label, catalogue number, UPC or date in a file and scan: the album has the new value. Remove it
  and scan: null. The album's id, added date and favourite stay.
- Order: an album whose files have different values, scanned with the files in two orders and in two batches. The
  same result both times. Also a joined album.
- Search: by label from `ORGANIZATION` and from `TPUB`, by catalogue number, and by UPC.
- Migration (`IndexerServiceTests.Migration.cs` style): a database from main's scan, then the data migration. Albums get
  the values. Ids, added dates, plays, playlists and favourites stay. No album is made or deleted. A missing file keeps
  its album's values. A second run changes nothing. No file's bytes or write time change (hash before and after).
  An album with no year from "2021-02-30" files gets `releaseDate` "2021" and keeps its id and `releaseYear`.
- Impossible dates in a scan, in every format: "2021-02-30" files group as they do now and get `releaseDate`
  "2021". One such file changed and scanned again stays on its album. Its album sorts with 2021.
- With #462: #462's tests keep passing. A folder album gets no label, catalogue number, UPC or full date, also when
  three of its four files have them (`ScanLibrary_AFolderAlbum_HasNoLabelCatalogNumberUpcOrDate_EvenWhenMostFilesHaveThem`).
- Two labels: "One;Two" in one FLAC tag, two LABEL tags, and a Publisher "One; Two" all give "One".
- Sorting: the server sorts (unit tests), the web compare (`lib/releaseOrder.ts`, a Bun test in
  `tests/clients/Coral.Web.Tests`), and a Desktop view model test.
- Four-digit numbers: a web e2e check at both sizes with a mocked album numbered 1001 (`e2e/track-numbers.spec.ts`):
  the column is 24 px, the number ends at its right edge and stays inside the row. A Desktop view test
  (`TrackNumberViewTests`): the titles of albums 1 to 12 and 1001 to 1012 start at the same x. Before and after
  pictures of a real album, as it is and numbered from 1001, side by side, on the task.

**Trial run:** `.kiruna/scratch-api.sh` on a copy of the test library's data (main's database), with the branch's
server. The data migration runs at start. Then a small query in `/job/work` (the box has no sqlite3) counts albums
with a label, a catalogue number, a UPC and a full date, per format, before and after. That list goes in the PR, with
the time the migration took. It is not merged before the user has seen it.

Result (main's database of the test library, then this branch's server; albums per their files' type). The test
library of this run: 34 albums, 300 tracks.

| Format | Albums | Label before → after | Catalogue number | UPC | Full date |
|---|---|---|---|---|---|
| FLAC | 26 | 21 → 21 | 12 → 12 | 0 → 17 | 0 → 2 |
| MP3 | 7 | 0 → 0 | 0 → 1 | 0 → 0 | 0 → 0 |
| WAV | 1 | 0 → 0 | 0 → 0 | 0 → 0 | 0 → 0 |
| All | 34 | 21 → 21 | 12 → 13 | 0 → 17 | 0 → 2 |

The migration took 0.8 s. The same 34 albums and 300 tracks, with the same ids, names and years. The test library
has no AIFF, M4A or OGG files: tests cover those.

## Open questions

1. **The date text by reflection.** ATL loses a date's precision, and Coral can only read the text through ATL's
   private members. I chose that (one small method in `AtlFile`, which already does this, and a test that fails if it
   breaks). The other choice is to read only ATL's `DateTime`. Then "2021-05" would come out as "2021-05-01", which
   makes up a day.
2. **A date that can't exist.** It counts as its year in `releaseDate` and in sorting. Grouping keeps ATL's year
   (none), because a grouping year from Coral's own reading would split or join albums when a folder is read again.
   So `releaseYear` stays null for these albums. Showing a year for them is for the apps to decide.
3. **UPC with letters or a wrong length.** I keep only 8 to 14 digits (UPC-E, UPC-A, EAN-13, GTIN-14). Anything else
   in `UPC`/`BARCODE`/`EAN` is ignored.
4. **Labels in the API.** Out of scope here (no new UI). The tag editor (#463) can add them.
