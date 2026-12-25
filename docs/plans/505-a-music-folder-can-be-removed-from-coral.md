# 505: a music folder can be removed from Coral

This plan covers removing a folder, in the web and desktop apps. Taking a smaller folder into its parent is useful on
its own, so it is under "Next tasks".

## In the app now

I ran this branch's server on a copy of the test library (596 tracks, 31 albums) and used its API, the web app
(1280×800 and iPhone 14) and Desktop's views in a headless window.

| I did | I saw |
|---|---|
| Settings › Music folders, clicked a folder | "Music folder" with the choice for albums without a name. No way to remove it |
| `DELETE /api/music-folders/{id}` | 404. The API has no such call |
| Added `Music/House`, then `Music` | "Coral already has …/Music/House, which is inside this folder." There is no way on from here |
| Put an album in a subfolder of a music folder, played a track and added two to a playlist. Emptied the subfolder, as when a drive mounted there is unplugged, and scanned | The play is deleted. The playlist goes from 4 tracks to 2 |
| Put the album back and scanned | The tracks are back with new ids. The play and the two playlist places are gone for good |

The last two rows are a fault in Coral today. A scan skips a music folder that is missing or has no audio files. It does
not notice a drive inside a music folder. The task says never to lose plays to an unplugged drive, so this plan fixes it
with the same code.

`LibraryService.RemoveMusicLibrary` exists and nothing calls it. It deletes the row, and the database deletes the tracks
and plays with it. It is replaced.

## Goal

- An admin can remove a music folder. Coral asks first, with the number of tracks and albums.
- No file on the disk is deleted or changed.
- Coral remembers what belonged to the tracks. It returns when their files are in Coral again.

## What happens to what

"Back" means: the same folder is added again, or a parent of it, and the files have the same paths.

| | When the folder is removed | Back? |
|---|---|---|
| Plays | Leave history, statistics and recommendations | Yes, with date, device, seconds heard, and the playlist or track they came from |
| Favourite tracks | Leave Favourites | Yes, at their old place |
| Favourite albums and artists | Leave when no track of theirs is left in Coral | Yes, for each user |
| Playlists | The tracks leave and the rest close up. An empty playlist stays | Yes, at their old place (see below) |
| Hidden tracks | Leave the list | Yes |
| Tracklists of mixes | Kept in the database, as today when a file is gone. Lines that name a track of the folder keep their text | Yes, and the lines find their track |
| Tags saved only in Coral | Leave with the track | Yes, before the file is read, so the scan uses them |
| Tag changes waiting to go into a file | Stop. Coral writes nothing to a removed folder | They wait again |
| Track ids | | The same, so downloads and links work |
| Album and artist ids, added dates | | The same. An album that Coral joined from several gets its favourites and date, and may get a new id |
| Sound analysis (embedding, key, BPM, mood) | Leaves recommendations | Yes. The tracks are not analysed again |
| Artist merges and names never split | Stay | |
| The choice for albums without a name | Goes with the folder | No. The wizard asks for it |

**Playlists.** A playlist shows only tracks Coral has, so it has no gaps. Coral remembers each track's place. Coming
back, tracks go in from the lowest place to the highest, each at its old number, or at the end when the list is shorter
now. An unchanged playlist is exactly as before. In a changed one the places are close. A playlist deleted meanwhile
stays deleted. The same goes for a user.

**A file that was moved** meanwhile is a new track, as today.

## How it works

**Remembering.** One new class, `TrackMemory`, with two operations:

- `Remember(trackIds)` copies the table's items above to new tables, before the tracks are deleted, in the same
  transaction. `RememberedTracks`: the track's id, path and dates, and one JSON column for the rest.
  `RememberedAlbums` and `RememberedArtists`: id, key or name, added date and the users whose favourite it was.
- `Recall` gives things back during a scan. `CreateTrackBulk`, `GetAlbumBulk` and `GetArtistBulk` ask it for the old id
  and date. Plays, playlist places and the rest go back once the batch is saved. The memory of a track is deleted in
  that transaction, so a stopped scan goes on without doubles.

The tracks are matched by full path, so a parent folder brings everything back too.

**Why a copy, and no "hidden" mark on the folder.** With a mark, every query for tracks, albums, search, counts and
history must leave them out, and one that forgets shows music that can't play. With a copy, all reads stay as they are.

**Embeddings.** They move to a second DuckDB table, so a search never sees them, and move back with the track.

**Unplugged drives.** `DeleteMissingTracks` calls `Remember` before it deletes. A drive that comes back brings its plays
and playlist places. This also helps when a file is deleted and restored.

**Removing.**

1. `DELETE` marks the folder (`MusicLibrary.Removing`), answers 202 and queues a `ScanType.Remove` job. ScanWorker runs
   scans, tag saves and now removals one by one, so they never touch the same tracks at once. No locks.
2. A scan or analysis of this folder that is running stops. Waiting ones are skipped. A scan of another folder ends
   first.
3. The job remembers the tracks, deletes them, their empty albums and artists and Coral's own copies of their covers,
   and then the folder's row. It uses the database alone, so it works with the drive unplugged. The file watcher drops
   the folder on its next round.
4. After a restart, marked folders are queued again, as pending regroups are.
5. If it fails, the transaction leaves everything as it was. The mark goes and the row is normal again.

An album with tracks in another folder stays, and is left out of the number.

## API

Two calls are missing today, and one field. All are additions, so `VERSION` (2.1.0, not released) stays.

- `GET /api/music-folders/{id}/removal` → `FolderRemoval { tracks, albums }`. `album-counts` does not fit: it includes
  albums that have tracks in another folder, and answers 404 before the first scan.
- `DELETE /api/music-folders/{id}` → 202, or 404 with "Coral doesn’t have this music folder." (existing line). Admins
  only, as the rest of the controller. A second call answers 202 again.
- `MusicFolderDto.removing`.

`PATCH` answers 404 for a folder that is being removed. Adding it at that moment answers `AlreadyAdded`, as today.

## The apps

Designed in code on this branch and not wired: nothing opens the new parts yet.

- **"Music folder"** gets "Remove folder" at the left of the buttons, in the error colour. On a phone it is above them.
- **"Remove this folder?"** is a 420 dialog with the path, the numbers and the files line, then Cancel and Remove
  (destructive). Focus starts on Cancel. Cancel and Esc go back to "Music folder". Remove is off until the numbers are
  there. A folder with no tracks shows only the files line. An error shows above the buttons.
- **The row** reads "Removing" and can't be opened until the folder is gone. The page asks every 2 seconds, as for scans.
- The library pages load again when the removal ends, through the same hub event as a scan's end.
- A track of the folder that is playing stops as it does today when its file is gone. The queue goes on.

### Copy

| Where | Before | After |
|---|---|---|
| "Music folder", button | — | Remove folder |
| Dialog, title | — | Remove this folder? |
| Dialog, text | — | 596 tracks and 31 albums leave Coral and its playlists. The files stay on the disk. |
| The same, one track | — | 1 track leaves Coral and its playlists. The files stay on the disk. |
| The same, no tracks | — | The files stay on the disk. |
| Dialog, second text | — | Plays, favourites and playlists come back when you add the folder again. |
| Dialog, buttons | — | Cancel / Remove |
| Folder row | 596 tracks | Removing |

## Files

- `src/lib/Coral.Database.Models`: `RememberedTrack.cs`, `RememberedAlbum.cs`, `RememberedArtist.cs` (new),
  `MusicLibrary.cs`. `src/lib/Coral.Database`: the context and one migration.
- `src/lib/Coral.Services/Indexer/TrackMemory.cs` (new), `IndexerService.cs`, `EmbeddingService.cs`,
  `TagOverrideStore.cs`, `TagEditService.Steps.cs` (Undo leaves files outside the music folders alone),
  `LibraryService.cs`, `ScanChannel.cs`.
- `src/server/Coral.Api`: `MusicFoldersController.cs`, `ScanWorker.cs`, `openapi.json` (from the build).
- Web: `AddFolder.tsx`, `Settings.tsx`, `folders.ts`, `index.css` (started), `queries.ts`, `schema.d.ts` (generated).
- Desktop: `AddMusic.cs`, `ModalLayer.axaml`, `MusicFoldersView.axaml`, `Settings.cs`, `Styles.axaml` (started),
  `CoralApi.cs`, `Menus.cs`, `LibraryScans.cs`, `Models.g.cs` (generated).
- `docs/design/web/README.md`: the dialog, the button and the row.

## Tests

- **Services:** remove and add again, one test for each row of the table, with two users. Playlists unchanged, changed
  and deleted meanwhile, and one with the same track twice. Back through a parent folder. An album in two folders.
- **Files:** every file's bytes and write time are the same after removing and adding again.
- **Unplugged:** the case from "In the app now", which fails on main. Removing while the folder is missing.
- **Stops:** cancelled between batches while coming back, and restarted while removing. No doubles, nothing missing.
- **API:** the calls, 404, not an admin, a removal while this folder scans, and while another does.
- **Web e2e:** numbers, Cancel, Remove, error, "Removing", phone and desktop. **Desktop:** the same as view tests.
- **Speed:** 50,000 tracks with 200,000 plays, removed and back. I will report the times.
- **By hand:** on a copy of the test library, in both apps.

## Open questions

None that block the build. I assumed:

- Memories stay in the database with no time limit. They are small.
- iOS has no Music folders page, so it does not change.

## Next tasks

1. **Take a smaller folder into its parent.** Adding "Music" with "Music/House" in Coral offers to take House in. The
   files move to the new folder's row in the database, with ids, dates, plays and playlists untouched. The wizard needs a
   new state for this, designed first. It should come after this task: an unplugged drive inside the parent is only safe
   with the memory. Until then, removing "Music/House" and adding "Music" brings everything back.
2. **A folder that moved** to another path or drive letter gets its memory back by file name, size and length.

## Size

About 800 lines of app code: server 600, web 80, desktop 120. Without tests, the migration and generated files. About 100
of them are on this branch.
