# 489: choose per music folder what albums without a name are called

The server's part of the wizard on `design/add-your-music`. No UI here.

## In the app now

I ran this branch's server on a copy of the test library (`.kiruna/scratch-api.sh`: 34 albums, 300 tracks) and added
a folder of 12 MP3 files I made. I used the API, since the wizard doesn't exist yet.

| I did | I saw |
|---|---|
| Added the folder with loose files | `Downloads` is one album with 4 tracks by 2 artists and "Unknown Artist". Two mixes with a picture are albums of their own. A folder whose files all have one picture is one album with that picture |
| Added a folder that is inside the first one | Accepted. It shows 0 tracks for good, since its files belong to the first folder |
| Added a folder that doesn't exist, and one twice | 400 "That folder doesn't exist on the server.", 409 "That folder has already been added." |
| Listed a missing folder and one Coral may not open (`list-directories`) | 200 with an empty list for both |
| Signed in as a user who is not an admin | `music-folders` says 403. `list-directories`, `root-directories` and `register` work: **any user can browse the server's folders and add a music folder** |

There is no way to choose a name, add several folders in one call, or count a folder before it is added.

## Goal

- Each music folder has `albumsWithoutName`: `FolderName` (default, also for folders that exist) or `UnknownAlbum`.
- It is set when the folder is added and can be changed later. A change regroups only that folder's loose files (files
  without an album name).
- The result of a change is the same as a first scan with that choice.
- Several folders are added in one call, all or none. A folder can be counted before it is added.
- All of it for admins only. No file is ever written. Albums with a name are never touched.

## Unknown Album: the rules

**One for each artist.** The artist is the album artist tag, else the artist tag, without a "feat." part. So "Ana" and
"Ana feat. Bo" are in one album by Ana. "Ana & Bo" is an album by both. Files without any artist share one
Unknown Album by "Unknown Artist", the artist Coral uses today. "Various Artists" names nobody, so it counts as no artist.

- The album's key is `unknown:<artist names>`, with the admin's artist name rules applied. When an admin merges or
  splits artist names, folders set to Unknown Album are regrouped the same way.
- The key has no folder in it. Two music folders set to Unknown Album share one Unknown Album per artist.
- `AlbumArtistTag` holds the artist of the key. The album is never a compilation.
- The album has no year, disc or track totals, label, catalogue number or UPC. Files from different years stay in one
  album. (An album named after its folder keeps its year and totals, as today. It has no label, number or UPC, see #475.)

**With #462's rules for loose files:**

| Rule | Folder's name (as today) | Unknown Album |
|---|---|---|
| An untagged file in a real release's folder joins that release | Same | Same |
| Loose files where the pictures differ: a file with a picture is its own album, named by its title | Same | Same album, same id, same cover |
| The other loose files of that folder | Album named after the folder. The folder's image, or no cover | Unknown Album of each artist, no cover |
| Two or more loose files, and all have the same picture | One album named after the folder, with that picture | Same album, same id, same cover. The same picture says they belong together |
| One loose file alone in its folder, with a picture | Album named after the folder, with that picture | Its own album, named by its title, with that picture |

An Unknown Album **never has a cover**. Its tracks come from many folders, so any picture could be wrong for the rest.

**With #475 (labels and dates):** #475 sets each album's label, catalogue number, UPC and date from its tracks, for albums
with a name only. A folder album and an Unknown Album get none of them, with both choices, after a scan and after a
change. A folder album keeps the year its files share. Each track keeps its own values, and search finds it by them.
#475's data migration reads every file's tags again and moves no track, so both choices stay as they are. It does store an untagged file that its folder's release had adopted as untagged. So a
change leaves a file where it is when a tagged file of its folder has the same album (name and group key). When that album
is named as the folder, it can also be the folder album, and the rule for adopting files decides.

**With album joins (#456):** joins only use tagged files. Nothing changes.

## What a change does

`PATCH /api/music-folders/{id}` saves the choice and queues a job on the scan queue. So it never runs beside a scan.

**No new scan.** The job reads only the loose files again, not the whole folder. They are known from
the database (`OwnAlbumTagged`). The names could come from the database alone. The pictures can't: Coral stores
no picture per track, and the rules above and the covers on the way back need them. Using the scan's own code for
these files also means one set of rules.

Files scanned before Coral stored `OwnAlbumTagged` (291 of 300 tracks in the test library) are read again when their
album is named after their folder. One that turns out to have an album name is left as it is. This is #462's rule.

**Which tracks move:** the loose files that are not an album of their own and not in a folder with one picture. Also a file alone in its folder with a
picture (last row above).

| | Folder's name → Unknown Album | And back |
|---|---|---|
| Track ids, plays, playlists, favourite tracks | Stay | Stay |
| Album ids | Folder albums go. Their old id opens the album most of their tracks went to (`AlbumRedirects`) | Folder albums get their old ids back. An empty Unknown Album's id opens a folder album. An old id always opens an album that holds some of its own tracks, else none |
| Added date | An Unknown Album gets the oldest date of the albums its tracks came from | Folder albums get their old date back. New ones take the date of the album their tracks were in |
| Favourite albums | Follow most of the album's tracks, for every user (today's rule) | Return to the folder album, for users who still have the favourite. An Unknown Album that still has tracks keeps its favourite too |
| Covers | Covers of folder albums go | Picked again from the files, as in a first scan. A folder album of several folders (one name, one album artist) keeps the cover one of them has |
| Artists | Keep their ids and favourites, also one known only as the album artist of loose files | The same |

Nothing jumps to the top of Recently added.

Two of these need something new. `AlbumRedirect` gets the old album's added date (`AlbumAddedAt`) and the users who
had it as a favourite (`FavoritedBy`, JSON). `GetAlbumBulk` uses the date when it gives an old id back, and
`MoveFavorites` the users. Without this, the way back would give wrong dates, and two favourites that met on one
Unknown Album would become one. Older redirects have neither: then the oldest date of the tracks counts, and favourites
follow today's rule.

A redirect also keeps the ids of the tracks that left its album (`TrackIds`). When none of them is on the album the old id
opens, it opens the album most of them are on now. When that album comes back as a new one (stored by an older Coral with
another year, say), the old id, its added date and its favourite go there. They never follow an Unknown Album to the
biggest folder album of that artist. An old id whose tracks are all gone opens nothing once its album goes.

**Stops and missing drives:** `MusicLibrary.AlbumNamesPending` is set with the choice and cleared at the end, only when
the choice is still the one the job used. A stop takes effect between folders or while files are read, never between
two writes. A folder moves whole or not at all. Then the moves so far are saved with their redirects. The next scan, or the job after a restart, does the
rest. When the music folder can't be reached, nothing moves and the next scan does it.
`LastScan` is not touched, so files changed meanwhile are still found.

**Each loose file remembers the choice its folder was grouped by** (`Track.GroupedBy`). A job reads only the folders with
a file that has another one. So a change that ended reads nothing at the next scan or start. A move clears it, and the end
of the job sets it: after a kill the moved files are grouped again, also when the choice is the old one by then.

**A file that can't be opened now** (missing, closed to Coral, in use, its drive is gone) keeps its album, and the choice
stays pending for its folder only. The next scan or start tries that file first and reads its folder only when it opens.
**A file that opens but holds no audio** (0 bytes, broken) is grouped by the tags its track has in the database. It never
keeps a change open. It doesn't count for the pictures of its folder, and an album of its own stays one.

**A kill in the middle:** each move is saved with its track, in the new table `AlbumMoves`. The next job or scan starts with
the moves it finds there. So the emptied albums get their redirects and favourites, and the dates are saved before the
moves. The end of a job is one transaction. A normal scan had the same gap (a file whose tags changed, then a kill). It uses
the same code, so it is fixed too.

**The moves out of an album that still has tracks** stay in `AlbumMoves` while any music folder's choice is pending. When
the last file is grouped or deleted, by a job or at the start of a scan, the old id and the favourites follow most of
the album's tracks. This happens before the empty album is deleted.

**A favourite goes back once,** also while a change waits for a closed file. A favourite the user removes after that stays
removed. The favourite that stays on the Unknown Album is marked (`FavoriteAlbums.WentBack`): it ends with that album and
never moves on to a third one.

**A folder deleted while a scan or a count lists** is skipped, as before this change. Only a folder that is there and can't
be opened stops the scan.

Apps show the job as they show a scan, "Scanning · n of m", with m the number of loose files.

**Speed:** the job reads the stored tracks once, never with a query per folder that reads a whole table. The search
rows of the moved tracks and albums are written once at the end: the search triggers read the whole search table for
each row. On a made-up library of the user's size (28,752 tracks, 5,052 albums, 1,948 loose files in 180 folders, 40,000
labels and genres) a switch takes about 7 s, and a scan's end with nothing new takes as long as before (`AlbumNamesSpeedTests`,
which checks the query plans).
Task 507 made the triggers fast, so the search rows are now written through them.

## API

All under `[AdminOnly]`. `VERSION` 2.3.0 → 2.4.0 (additions only).

- `MusicFolderDto` gets `albumsWithoutName`. `AddMusicFolderRequest` gets it as an optional field, so Desktop and
  the web work as before.
- `PATCH /api/music-folders/{id}` `{ albumsWithoutName }` → the folder. 404 for an unknown id. The same choice again
  does nothing.
- `POST /api/music-folders/batch` `{ folders: [{ path, albumsWithoutName }] }` → 201
  `{ folders: MusicFolderDto[], gpuOffer }`. All are checked and saved in one transaction, then their scans are queued.
  On a problem nothing is added: 400 with `ApiError<FolderProblem[]>`, one `{ path, reason, message }` for each bad
  folder. Reasons: `NotFound`, `CantOpen`, `AlreadyAdded`, `InsideMusicFolder`, `ContainsMusicFolder`, `Repeated`.
  - The folders in the call are checked against each other too.
  - `ContainsMusicFolder` (a parent of a folder in Coral) is my addition: it gives the same mix-up as a folder inside.
  - The GPU question counts the files of all folders together. When Coral asks, all of these scans wait.
- `POST /api/music-folders` (one folder) and `Onboarding/register` get the same checks. So a folder inside another
  one is refused there too.
- `GET /api/music-folders/count?path=` → `{ path, found, done, error }`.
  - The first request starts the count. The apps ask again about once a second.
  - It stops when nobody has asked for 10 seconds. A finished count is kept for a minute after the last request.
  - It uses the scan's listing and `DirectoryScanner.IsAudioPath`, and opens no file. A scan can end a little lower,
    when a file has a music name but holds no audio.
  - When a folder in it can't be opened, it ends with `error` ("Coral can’t open {path}.") and the number so far. A scan
    stops there too, with the same line. A folder that doesn't exist gives `error` as well.
  - A closed system folder of a drive ("System Volume Information", "$Recycle.Bin", "lost+found" and the like) is
    skipped, in the scan as in the count.
  - It goes into a folder before the ones beside it, so the number grows from the start.
  - **Playback first:** one thread per count, and it rests after each short piece of work. I measure this (below).
- `GET /api/music-folders/{id}/album-counts` → `{ albumsWithoutName, albums, albumsWithOtherChoice }`: the albums of
  a folder in Coral now, and with the other choice. Changes nothing. From the database. Only folders of loose files that
  share one cover are read, to know if they share one picture. `albumsWithOtherChoice` is null when such a file can't
  be opened now. 404 for a folder that is not in Coral or was never scanned to the end. For the wizard (#490).
- `albumsWithoutName` with a value that is not a choice (`7`, `"Other"`) answers 400.
- `GET Onboarding/list-directories`: 404 for a missing folder, 400 when Coral can't open it. The list is sorted by
  name. It runs off the request thread, since a network drive can hang.
- `list-directories`, `root-directories`, `music-libraries` and `register` become admin only, in a commit of their own. No app calls them today. The iOS script `ci-server.sh` calls `register` as the first user, who is an admin.
- Windows: `root-directories` gives "C:", and .NET reads "C:" as the current folder of that drive. `LibraryPaths`
  will read a drive alone as its root, for listing, counting and adding.

No locks: counts live in a `ConcurrentDictionary`, each count owns its state, and the batch check runs in one SQLite
write transaction, so a double click can't add a folder twice.

### Copy (before → after)

- — → "This folder is inside {path}. Coral already has that folder."
- — → "Coral already has {path}, which is inside this folder."
- — → "This folder is in the list twice."
- — → "This folder is inside {path}, which is also in the list."
- — → "Coral can’t open this folder."
- — → "Coral can’t open {path}." (the count, and a scan that stops)
- — → "No folder was added." (the batch's own error, above the reasons)
- — → "Choose a folder." (an empty batch)
- — → "Coral doesn’t have this music folder." (unknown id)
- — → "Coral hasn’t scanned this folder yet." (album counts)
- — → "Choose FolderName or UnknownAlbum." (an unknown choice)
- "That folder doesn't exist on the server." and "That folder has already been added." stay, and the batch uses them.
- Album name: — → "Unknown Album"
- Log: — → "Grouping the tracks without an album name in {Folder}: {Choice}", with "the folder's name" or "Unknown Album"
- Log: — → "Grouped {Count} tracks without an album name in {Seconds} s"
- Log: — → "Coral can’t open {File} now. It keeps its album until the next scan."
- Log: — → "Coral can’t open some files in {Folder} now. The next scan groups them."

## Files

- `src/lib/Coral.Database.Models/`: `MusicLibrary.cs` (`AlbumsWithoutName`, `AlbumNamesPending`), the enum,
  `AlbumRedirect.cs`, `AlbumMove.cs` (new). One migration in `src/lib/Coral.Database/Migrations`. It only adds columns and
  the table `AlbumMoves`, and existing folders get `FolderName`.
- `src/lib/Coral.Services/Indexer/`: `IndexerService.Regroup.cs` (new: the job), `FolderFiles.cs` (new: the listing the
  scan and the count share), `UnknownAlbum.cs` (new: name, key, artist), `LooseFiles.cs` (the plan takes the
  choice), `IndexerService.cs` (`GetAlbumBulk`, `IndexDirectory`, `PickArtwork`, `InheritDate`, `MoveFavorites`, new
  `RegroupLooseFiles`), `AlbumRedirects.cs`, `AlbumReleaseInfo.cs`, `DirectoryScanner.cs` (the listing shared with the count),
  `LibraryPaths.cs` (inside, contains, a drive alone)
- `src/lib/Coral.Services/`: `FolderCounter.cs` (new), `MusicFolderChecks.cs` (new), `LibraryService.cs`,
  `FileSystemService.cs`, `ArtistNamesService.cs`, `GpuRuntimeService.cs`, `ChannelWrappers/ScanChannel.cs`
- `src/server/Coral.Api/`: `MusicFoldersController.cs`, `OnboardingController.cs`, `ScanWorker.cs`, `ScanReporter.cs`
- Generated: `openapi.json`, `schema.d.ts`, Desktop's `Models.g.cs`. And `VERSION`.
- `Coral.Cli index` keeps the default for a new folder and follows the stored choice for one that exists.

## How I will test it

`Coral.Services.Tests` and `Coral.Api.Tests`, with files made in a temp folder:

- Every row of the two tables above, for both choices.
- **There and back:** a library with a favourite folder album, plays, a playlist and covers. Switch to Unknown Album and
  back. Album ids, added dates, favourites, covers and track ids equal the start.
- **A change equals a first scan:** the same files scanned fresh with Unknown Album give the same albums as a switch.
- Albums with a name: same ids, dates, covers and `UpdatedAt` after both switches. File hashes and write times too.
- Two folders share an Unknown Album, and one switches back: the other's tracks stay.
- A stop in the middle, then a restart. A kill in the first folder, in a later one and after the last move, there and back,
  followed by the job or by a scan. A kill in a normal scan. A file that is in use. A drive that is gone. A choice changed twice while a scan runs.
- Files stored before `OwnAlbumTagged`, and a tagged album named like its folder.
- Batch: each reason, two bad folders give two reasons, and nothing is added. Two equal calls at once add one set.
- A folder deleted while it lists gives the same files as .NET's own listing, which the scan used before.
- Labels, numbers, UPCs and dates with both choices, after a scan, after a change and after the next scan.
- A file without audio, alone or in a folder with one picture. A file in use is the only one tried again.
- An artist known only from loose files keeps their id and favourite, also after a kill.
- One album in two folders, one with the cover. An album an older Coral stored with another year: its old id, date and
  favourite. An old album whose files are gone opens nothing.
- Random libraries there and back, with the album counts before each switch.
- A library of the user's size: under a minute, no query per folder reads a whole table, a scan's end as fast as before.
- Count: grows, ends, equals the scan's own count, stops 10 s after the last request, a closed subfolder.
- Every endpoint answers 403 to a user who is not an admin.

**Trial for the pull request:** the test library copy plus loose files. Both choices, there and back, with a table of
albums, moved tracks, covers, redirects and favourites at each step, and the time. I also switch 1,000 loose files to
measure the speed, and measure how fast a track starts with and without a count running. The pull request gets counts
only. You get the list of album names here on the task, before it is merged.

## Result of the trial

The test library copy (34 albums) plus 12 loose files. 23 files of the library were read again.

| Step | Albums | Unknown Albums | Covers | Redirects | Favourite albums | Tracks moved | Time |
|---|---|---|---|---|---|---|---|
| The folder's name | 42 | 0 | 29 | 0 | 10 | | |
| Unknown Album | 40 | 3 | 29 | 6 | 7 | 16 | 1.4 s |
| Back | 42 | 0 | 29 | 4 | 10 | 16 | 0.9 s |
| Unknown Album again | 40 | 3 | 29 | 6 | 7 | 16 | 0.9 s |

- Back is the same as the start: album ids, added dates, covers, favourites and track ids. Named albums never changed.
- In the test library alone, 9 tracks in 2 folders move to one Unknown Album by Unknown Artist. No cover goes.
- **One folder stays one album because its 9 files share a picture** (decision 1).
- A real server with 1,000 loose files, killed with `kill -9` after 300 and after 990 moves, there and back. After each
  restart no old album id was lost and no album was empty. Back was the same as the start each time.
- 1,000 loose files: 4 s there, 7 s back.
- A track starts in 143 ms (median of 25) while a count runs, and in 141 ms without one. The disk was an SSD.

## Trial after the QA fixes

The test library copy (34 albums) plus 15 loose files in `/job/work/loose`: Downloads, Mixes (two with their own
pictures), a tape with one picture, a lone file with a picture, one album in two folders where one has the cover, and
`Broken/2.mp3` made 0 bytes after the first scan. Both folders switched, twice there and back.

| Step | Albums | Unknown Albums | Covers | Redirects | Favourite albums | Artists | Tracks moved | Time |
|---|---|---|---|---|---|---|---|---|
| Folder's name | 42 | 0 | 30 | 0 | 8 | 250 | | |
| Unknown Album | 42 | 6 | 29 | 7 | 8 | 250 | 20 | 1.5 s |
| Back | 42 | 0 | 30 | 7 | 8 | 250 | 20 | 1.5 s |
| Unknown Album again | 42 | 6 | 29 | 7 | 8 | 250 | 20 | 1.5 s |
| Back again | 42 | 0 | 30 | 7 | 8 | 250 | 20 | 1.5 s |

- `album-counts` before each switch: test library 34 → 33, loose folder 8 → 10. After it: 33 and 10.
- Back is the start for all 315 tracks: album id, added date and cover. Xio (only an album artist) kept the id and the
  favourite. All 7 old ids open an album with their own tracks.
- The 0-byte file went to Xio's Unknown Album and back. No change stayed pending, and two scans after it regrouped nothing.
- `albumsWithoutName: 7` and `"Other"` answer 400.

## Decisions

1. A folder with two or more loose files that all have the same picture stays one album, with its folder's name and
   picture, also with Unknown Album.
2. One Unknown Album per artist in all of Coral, also when two music folders use it.
