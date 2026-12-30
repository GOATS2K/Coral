# Sort albums and tracks by "Recently modified" (web)

## In the app now

Ran this branch's API on the test library (34 albums, 300 tracks) with Coral.Web, at 1280x800.

- Albums › Sort: Recently added (default), Title, Artist, Year. I picked Year and reloaded: Year was still picked.
- Tracks › Sort: Title (default), Artist, Album.
- Nothing shows which music changed last. "Seventeen" was added before "Anseo & Anois", and its files changed two days
  after them. No sort shows that.
- The server has the dates: all 300 files have a date in `AudioFile.UpdatedAt`, from 2015 to October 2026.

## Goal

Both sort menus get "Recently modified", newest first, by the music file's own modified date. An album has the date of
its most recently modified track. Equal dates go by title. The defaults stay.

## The problem to solve first

`AudioFile.UpdatedAt` has two jobs: the file's date, and the mark that a scan has read the file. To have a file read
again, Coral sets it to `DateTime.MinValue` in three places: `LibraryRefresh` (after a tag change), `AlbumJoins` (a new
album with no cover) and `IndexerService` (a loose file is gone). The date comes back only when a scan reads the file.
For `AlbumJoins` that is the next scan. Until then the track would be last in the new sort.

**Fix:** to have a file read again, take one second off its date. A scan reads every file whose stored date differs from
the one on disk, so this works the same. `UntilSaved` in the indexer already does it this way. The track keeps its place.
There is no new column and no migration.

Rows an older Coral left at `MinValue` stay so until a scan reads them. A user can turn off the scan at startup, so for
these rows both sorts use the date the file was added (`AudioFile.CreatedAt`).

## What changes

**Server**
- One helper, `ReadAgain`, replaces the three resets. It takes one second off, and leaves rows at `MinValue` alone
  (one second before year 1 is a date .NET can't read).
- `TrackSort` gets `Modified`. `TrackListCache` keeps the files' dates (see Speed). The page, the Shift range (`/api/tracks/ids`) and
  Play all use the same sort, so they follow it. Find works as it does now.
- `SimpleAlbumDto` gets `ModifiedAt` (nullable). `GET /api/albums/all` fills it: Web, Desktop and iOS all take their
  album list from there. `GET /api/albums/recently-added` fills it too, because the web adds new albums from it during
  a scan. Other album answers have null, and their description says so.

**Web**
- One more option in `albumSorts` and one in `trackSorts`. `sortAlbums` sorts by `modifiedAt`, then by title.
- `rememberAlbums` keeps a known album's `modifiedAt` when another page's answer has none. A new album without one
  goes by its added date until the full list loads.
- The choice is stored as now (`coral.albums.sort`, `coral.tracks.sort`).

**Copy**
- Albums sort menu, after "Recently added": — → Recently modified
- Tracks sort menu, after "Album": — → Recently modified

## Speed

I grew a copy of the test database to 6,800 albums and 60,000 tracks and timed the SQL alone:

| | Now | With the date |
|---|---|---|
| Tracks: the query for titles and albums (at most once in 30 s) | about 130 ms | about 210 ms |
| Albums: one more query in `/api/albums/all` | — | about 140 ms |

The build step timed whole requests on such a library. With these queries in each request, `/api/albums/all` took about
50% longer and the Tracks page about 20%. So the server keeps the dates in `TrackListCache` until a scan ends or fails,
and loads them again when a track has none. Tracks reads them only for Recently modified. With that, `/api/albums/all`
takes the same time as before (median 305 ms both), and the other Tracks sorts do no extra work. The first album list
after a start or a scan still reads the dates once. The web loads it in the background.

## Files

- `src/lib/Coral.Services/Indexer/` — new `ReadAgain` helper; `AlbumJoins.cs`, `IndexerService.cs`
- `src/lib/Coral.Services/Tagging/LibraryRefresh.cs`
- `src/lib/Coral.Services/TrackListing.cs`, `LibraryService.cs`
- `src/server/Coral.Api/ScanReporter.cs` — a failed scan empties the cache too
- `src/lib/Coral.Dto/Models/TrackListDtos.cs`, `SimpleAlbumDto.cs`, `Mapping/DtoMapper.cs`
- `src/clients/Coral.Web/src/pages/Library.tsx`
- `docs/design/web/README.md` — the two lists under "Sort menus"
- Generated: `openapi.json`, `src/clients/Coral.Web/src/api/schema.d.ts`, `src/clients/Coral.Desktop/Api/Models.g.cs`
  (CI checks it). The iOS client is generated in the iOS task. `VERSION` stays.

## Tests

New, one for each thing a user would notice:
- `TrackListingTests`: Tracks by Modified: newest first, equal dates by title, with Find.
- `LibraryServiceTests`: an album has the date of its newest file.
- `LibraryRefresh`: a track and its album keep their place while they wait for the scan, and the scan still reads the file.
- Coral.Web e2e: pick Recently modified on Albums, see the order, reload, and it is still picked.

Existing tests to run: `TrackListingTests`, `TrackListCacheTests`, `LibraryServiceTests`, `LibraryGroupsTests`,
`IndexerServiceTests` (joins and loose files read files again), `AlbumJoinsTests`, `TagEditServiceTests`, `Coral.Dto.Tests`,
a build of Coral.Desktop, and in Coral.Web `eslint`, `tracks.spec.ts` and `picking.spec.ts`. CI runs the rest.

By hand, on a scratch server with the music copied to a folder that can be written: touch a file and edit a tag, then
look at both pages on a desktop and a phone size and in Firefox, play from Tracks, and reload.

## Open questions

None that stop the work. Assumed:
- A tag change saved only in Coral does not write the file, so its date stays the same.
- Albums has no Find field, so "works with Find" is about Tracks.

## Size

About 75 lines of app code with the date cache, without tests and generated files.

## Next tasks

- The same sort in Coral.Desktop.
- The same sort in Coral.iOS.
