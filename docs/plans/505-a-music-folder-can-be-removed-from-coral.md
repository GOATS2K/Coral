# 505: a music folder can be removed from Coral

This plan covers removing a music folder in the web and desktop apps. Everything comes back when the same files return,
also after an unplugged drive. The designs are approved. Combining a folder with its parent is a task of its own (see
"Next tasks").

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
- As little code as possible. Never saved on: no file is touched, and no play or playlist place is lost.
- Coral remembers what belonged to the tracks. It returns when the same files are in Coral again.
- Adding a parent of a folder in Coral keeps today's answer, that Coral already has a folder inside it. Removing the
  smaller folder and adding the parent brings everything back.

## What happens to what

"Back" means: the same folder is added again, or a parent of it, and the files are the same ones at the same paths (see
"The same file").

| | When the folder is removed | Back? |
|---|---|---|
| Plays | Leave history, statistics and recommendations | Yes, with date, device, seconds heard, and the playlist they came from. The track a play was recommended from comes back with it only if Coral has that track then |
| Favourite tracks | Leave Favourites | Yes, at their old place |
| Favourite albums and artists | Leave when no track of theirs is left in Coral | Yes, for each user |
| Playlists | The tracks leave and the rest close up. An empty playlist stays | Yes, at their old place (see below) |
| Hidden tracks | Leave the list | Yes |
| Tracklists of mixes | Kept in the database, as today when a file is gone. Lines that name a track of the folder keep their text | Yes, and the lines find their track |
| Tags saved only in Coral | Leave with the track | Yes, before the file is read, so the scan uses them |
| Tag changes waiting to go into a file | Stop. Coral writes nothing to a removed folder | They wait again if the file did not change at all. Else they stay as tags saved only in Coral, and nothing is written |
| A cover saved only in Coral (#535) | The picture stays in Covers | Yes |
| Track ids | | The same, so downloads and links work |
| Album and artist ids, added dates | | The same. An album that Coral joined from several gets its favourites and date, and may get a new id |
| Sound analysis (embedding, key, BPM, mood) | Leaves recommendations | Yes. The tracks are not analysed again |
| Artist merges and names never split | Stay | |
| The choice for albums without a name | Goes with the folder | No. The wizard asks for it |

**Playlists.** A playlist shows only tracks Coral has, so it has no gaps. Coral remembers each track's place in the full
list: the tracks shown and the ones remembered. One function makes that list. It takes the tracks shown and puts the
remembered ones in, from the lowest place to the highest, each at its number, or at the end when the list is shorter now.

- **Leaving:** the tracks that leave get their number in the full list, and so do the ones already remembered.
- **Coming back:** the new order is the full list without the tracks that are still away. Those get their number in it.

An unchanged playlist is exactly as before, also when several folders or drives leave and come back at different times
and in any order. In a changed one the places are close. Example: H1, T1, H2, T2. House leaves with places 0 and 2, then
Techno with 1 and 3. A playlist deleted meanwhile stays deleted. The same goes for a user. Liked Songs works the same way,
and a track liked again meanwhile is there once.

**A file that was moved** meanwhile is a new track, as today.

## How it works

**Remembering.** One new class, `TrackMemory`, with two operations:

- `Remember(trackIds)` copies the table's items above to new tables, before the tracks are deleted, in the same
  transaction. `RememberedTracks`: the track's id, path, size, length, write time and dates, its artist tag and title,
  and one JSON column for plays, playlist places and the rest. `RememberedTagOverrides`: the tags saved only in Coral,
  in the same columns as `TagOverrides`. They have their own table, so others can ask which are remembered.
  `RememberedAlbums` and `RememberedArtists`: id, key or name, added date and the users whose favourite it was.
  When a track is remembered already, because it was removed again before its places were back, its remembered places
  and plays stay and only what is new is added.
- `Recall` gives things back during a scan:
  - `CreateTrackBulk`, `GetAlbumBulk` and `GetArtistBulk` ask it for the old id and date.
  - After each batch save it runs for every memory whose track id is in `Tracks`, whoever made the track. So a stop
    between the two transactions loses nothing: the next scan does it. It brings back plays and the rest, and keeps the
    playlist places in the memory.
  - Playlist places and Liked Songs go back once, when the scan of the folder is over: in one transaction, from the
    lowest remembered place to the highest (see "Playlists"). So it does not matter which batch a track comes in.
  - What is back leaves the memory in the same transaction, so nothing comes back twice. A track's memory is deleted only
    when its places are back too. A scan that stops early keeps them, and the next finished scan puts them back.

The tracks are found by full path, so a parent folder brings everything back too.

**The same file.** A path alone is not enough: another "01 - Track 1.mp3" can be there later. A memory is used only when
the path and the length are equal, and also one of these:

- the size is equal, or
- the artist tag and the title are equal and neither is empty (another app changed other tags meanwhile).

These are the file's own tags, never a value saved only in Coral. Where a tag was changed in Coral, the memory keeps
`TagOverride.FileValue`. When that value is unknown, only an equal size counts.

Any other file is a new track and gets nothing: no plays, places, analysis or tags. The memory stays for its own file.
Two files can have a memory at one path, as with two drives used at one mount point.

A waiting tag change is written later only if size and write time are also equal. `WriteOneWaiting` can't check this: it
writes when the file's old value is unknown, or when both values are empty. In all other cases `Recall` turns the
waiting mark off, and the change stays in Coral.

**No time limit.** The question says that plays come back, and a drive can be away for years. The check above is what
keeps an old memory from a wrong file, and a time limit would not. An entry is about 1 KB plus its plays.

**Covers saved only in Coral.** #535 keeps one as a `_cover` tag row, and at start deletes every picture in Covers that no
row or undo record names. A remembered row must count too. #535 is not on main yet:

- `TagOverrideStore` gets one method that lists the `_cover` values of both tables, `TagOverrides` and
  `RememberedTagOverrides`. The cleanup uses it.
- The task that merges second connects the two. If that is this one, it changes the cleanup. If it is #535, its cleanup
  must call this method.
- Removing a folder deletes the albums' generated covers. It leaves a picture that a remembered row names.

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

Two calls and one field are missing today. All are additions, so `VERSION` (2.1.0, not released) stays.

- `GET /api/music-folders/{id}/removal` → `FolderRemoval { tracks, albums }`. `album-counts` does not fit: it includes
  albums that have tracks in another folder, and answers 404 before the first scan.
- `DELETE /api/music-folders/{id}` → 202, or 404 with "Coral doesn’t have this music folder." (existing line). Admins
  only, as the rest of the controller. A second call answers 202 again.
- `MusicFolderDto.removing`.

`PATCH` answers 404 for a folder that is being removed. Adding it at that moment answers `AlreadyAdded`, as today.

## The apps

The design is approved, with its pictures and words. It is in code on this branch and not wired: nothing opens it yet.

- **"Music folder"** gets "Remove folder" at the left of the buttons, in the error colour. On a phone it is above them.
- **"Remove this folder?"** is a 420 dialog with the path, the numbers and the files line, then Cancel and Remove
  (destructive). Focus starts on Cancel. Cancel and Esc go back to "Music folder". Remove is off until the numbers are
  there. A folder with no tracks shows only the files line. An error shows above the buttons.
- **The row** reads "Removing" and can't be opened until the folder is gone. The page asks every 2 seconds, as for scans.
- The library pages load again when the removal ends, through the same hub event as a scan's end.
- The build takes the unwired Combine state off this branch: in `AddFolder.tsx`, `addMusic.ts`, `index.css`, `AddMusic.cs`
  and `AddMusicView.axaml`. The wizard is then as it is on main.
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

- `src/lib/Coral.Database.Models`: `RememberedTrack.cs`, `RememberedTagOverride.cs`, `RememberedAlbum.cs`,
  `RememberedArtist.cs` (new), `MusicLibrary.cs`. `src/lib/Coral.Database`: the context and one migration.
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
- **Playlist order:** a folder with more than 50 directories, removed and added again, with a playlist and Liked Songs in
  another order than the folder's. Both have the same order as before. The same with a scan stopped after the first batch.
- **Removed again early:** add the folder again, remove it after the first batch, add it again. The playlist and Liked Songs
  have the same order, and every play is there once.
- **Several folders:** a playlist and Liked Songs with H1, T1, H2, T2. Remove House, then Techno, and add the parent: the
  same order. Also with three folders that come back one by one in every order, and with two drives inside one folder that
  are unplugged and come back at different times.
- **Files:** every file's bytes and write time are the same after removing and adding again.
- **Another file at the same path:** other length, other size with other or empty tags: a new track with nothing of the old
  one. The first file put back gets its own memory. Changed tags of the same file: everything returns, also when
  its title was changed only in Coral.
- **Waiting tag changes:** with an unknown old value and with empty values, a different file and a changed file keep their
  bytes.
- **Covers (#535):** remove, restart, add again: the picture is there. The same with an unplugged drive.
- **Unplugged:** the case from "In the app now", which fails on main. Removing while the folder is missing.
- **Stops:** cancelled between batches while coming back, and restarted while removing. A stop between
  the save of the tracks and `Recall`: the next scan gives everything back. No doubles, nothing missing.
- **API:** the calls, 404, not an admin, a removal while this folder scans, and while another does.
- **Web e2e:** numbers, Cancel, Remove, error, "Removing", phone and desktop. **Desktop:** the same as view tests.
- **Speed:** 50,000 tracks with 200,000 plays, removed and back. I will report the times.
- **By hand:** on a copy of the test library, in both apps.

## Open questions

None that block the build. I assumed:

- iOS has no Music folders page, so it does not change.

## Next tasks

- **Combine a folder with its parent.** Adding "Music" with "Music/House" in Coral offers to combine them, with ids, dates,
  plays and playlists as they are. It has a task of its own, with the approved pictures and the plan text.
- **A folder that moved** to another path or drive letter gets its memory back by file name, size and length.

## Size

About 820 lines of app code: server 620, web 80, desktop 120. Without tests, the migration and generated files. About 100
of them are on this branch. Moving the sound analysis to a second table (about 60 lines) could come later. Without it,
Coral analyses the tracks again.
