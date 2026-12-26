# 505: a music folder can be removed from Coral

This plan covers removing a music folder in the web and desktop apps. In playlists its tracks stay in their place, greyed
out. Everything comes back when the same files return, also after an unplugged drive. Combining a folder with its parent
is a task of its own (see "Next tasks").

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
- Tracks of a removed folder stay in playlists and in Favourites, greyed out, in their place. The same for a drive inside a
  music folder that is unplugged.
- Coral remembers what belonged to the tracks. It returns when the same files are in Coral again.
- Adding a parent of a folder in Coral keeps today's answer, that Coral already has a folder inside it. Removing the
  smaller folder and adding the parent brings everything back.

## What happens to what

"Back" means: the same folder is added again, or a parent of it, and the files are the same ones at the same paths (see
"The same file").

| | When the folder is removed | Back? |
|---|---|---|
| Plays | Leave history, statistics and recommendations | Yes, with date, device, seconds heard, and the playlist they came from. The track a play was recommended from comes back with it only if Coral has that track then |
| Favourite tracks | Stay in Favourites in their place, greyed out | The rows are normal again |
| Favourite albums and artists | Leave when no track of theirs is left in Coral | Yes, for each user |
| Playlists | The tracks stay in their place, greyed out (see below) | The rows are normal again |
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

**Playlists and Favourites.** A row whose track is gone stays where it is.

- It shows the title, the artist and the length. The cover is the empty tile. The row is at .4, as other greyed rows.
- Hovering says "The music folder this track belongs to is gone." On a phone a tap on the row says it in a toast.
- A single file that was deleted or moved, with its folder still there, says "This track’s file is gone."
- It can't be played. Play, Shuffle, Next, Add to queue and downloads take the other tracks only.
- Its menu has one item: "Remove from playlist", in Favourites "Remove from favourites".
- "8 tracks · 31 min" counts every row, so the numbers do not jump when a drive is away.
- With only greyed rows the page shows them, Play and Shuffle are off, and More like this is hidden.
- The user can change the playlist meanwhile. A row moves and goes by its own id, greyed or not.

**A file that was moved** meanwhile is a new track, as today. Its old row stays greyed in playlists.

**Which text.** Decided when the track leaves, and kept with it (`RememberedTrack.FileGone`): removing a folder, or a scan
that finds no music file left in the file's own directory, gives the folder's text. Else it is the file's.

## How it works

**Remembering.** One new class, `TrackMemory`, with two operations:

- `Remember(trackIds)` copies the table's items above to new tables, before the tracks are deleted, in the same
  transaction. `RememberedTracks`: the track's id, path, size, length, write time and dates, its artist tag and title,
  and one JSON column for plays and the rest. `RememberedTagOverrides`: the tags saved only in Coral,
  in the same columns as `TagOverrides`. They have their own table, so others can ask which are remembered.
  `RememberedAlbums` and `RememberedArtists`: id, key or name, added date and the users whose favourite it was.
  When a track is remembered already, because it was removed again before its plays were back, its remembered plays stay
  and only what is new is added.
- `Recall` gives things back during a scan:
  - `CreateTrackBulk`, `GetAlbumBulk` and `GetArtistBulk` ask it for the old id and date.
  - After each batch save it runs for every memory whose track id is in `Tracks`, whoever made the track. So a stop
    between the two transactions loses nothing: the next scan does it. It brings back plays and the rest.
  - The memory of a track is deleted in the same transaction, so nothing comes back twice.

**Playlist rows need no memory.** `PlaylistTracks` keeps its row, with its place and the track's id. The track comes back
with the same id, and then the row is a normal row again. Only the database's rule that deletes the row with its track
goes: `ExcludeForeignKeyFromMigrations`, new in EF Core 11, and a migration in plain SQL (on SQLite, EF's own puts the
rule back; `PlaylistRowsMigrationTests` guards it). EF joins rows to tracks, so every query that
reads through `Track` leaves greyed rows out. I will check each of the 10 places that read `PlaylistTracks`. A track that
is deleted and not remembered (a second copy of a path) takes its rows along.

What goes from the last plan: remembering places, the function that makes the full list, the step that puts places back
at the end of the scan, and the rule that keeps places through a second removal. No code moves a row, so no place can be
lost or changed, whatever leaves and returns first.

The tracks are found by full path, so a parent folder brings everything back too.

**The same file.** A path alone is not enough: another "01 - Track 1.mp3" can be there later. A memory is used only when
the path and the length are equal, and also one of these:

- the size is equal, or
- the artist tag and the title are equal and neither is empty (another app changed other tags meanwhile).

These are the file's own tags, never a value saved only in Coral. Where a tag was changed in Coral, the memory keeps
`TagOverride.FileValue`. When that value is unknown, only an equal size counts.

Any other file is a new track and gets nothing: no plays, analysis or tags. The greyed row stays greyed. The memory stays for its own file.
Two files can have a memory at one path, as with two drives used at one mount point.

A waiting tag change is written later only if size and write time are also equal. `WriteOneWaiting` can't check this: it
writes when the file's old value is unknown, or when both values are empty. In all other cases `Recall` turns the
waiting mark off, and the change stays in Coral.

**No time limit.** The question says that plays come back, and a drive can be away for years. The check above is what
keeps an old memory from a wrong file, and a time limit would not. An entry is about 1 KB plus its plays.

**Covers saved only in Coral.** #535 is on main now. It keeps a cover as a tag row and its cleanup deletes every picture in
Covers that no row or undo record names. The cleanup must also ask `RememberedTagOverrides`. Removing a folder deletes the
albums' generated covers and leaves a picture that a remembered row names.

**Why a copy, and no "hidden" mark on the folder.** With a mark, every query for tracks, albums, search, counts and
history must leave them out, and one that forgets shows music that can't play. With a copy, all reads stay as they are.

**Embeddings.** They move to a second DuckDB table, so a search never sees them, and move back with the track.

**Unplugged drives.** `DeleteMissingTracks` calls `Remember` before it deletes. Its tracks are
greyed in playlists until the drive is back, and then its plays return. This also helps when a file is deleted and restored.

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

Two calls and two fields are missing today. All are additions, so `VERSION` (2.1.0, not released) stays.

- `GET /api/music-folders/{id}/removal` → `FolderRemoval { tracks, albums }`. `album-counts` does not fit: it includes
  albums that have tracks in another folder, and answers 404 before the first scan.
- `DELETE /api/music-folders/{id}` → 202, or 404 with "Coral doesn’t have this music folder." (existing line). Admins
  only, as the rest of the controller. A second call answers 202 again.
- `MusicFolderDto.removing`.
- `PlaylistDto.gone`: the greyed rows, `{ id, position, addedAt, title, artist, durationInSeconds, fileGone }`. Favourites use the
  same `PlaylistDto`. `tracks`, `trackCount` and `durationInSeconds` stay as they are: only what can play. `position` counts
  all rows, so `tracks` can have gaps in it.
- `DELETE /api/favorites/tracks/{id}` and `DELETE /api/playlists/{id}/tracks/{entry}` work for a greyed row too.

**Today's iPhone app** reads `tracks` and ignores fields it does not know. It shows the playlist without the greyed rows, so
it never offers one to play. This is what it shows today when a file is gone. Two limits until its follow-up:

- A playlist with only greyed rows shows its page for an empty playlist.
- Moving a track in a playlist with greyed rows can end some places off, because the app counts only the rows it shows.

**Follow-up for the iPhone (not filed):** make the API client again, show `gone` rows by `position` at .4, say the line on a
tap, leave them out of Play, Shuffle and downloads, offer only Remove, and send places that count all rows. Keep them in
its offline copy of the playlist.

`PATCH` answers 404 for a folder that is being removed. Adding it at that moment answers `AlreadyAdded`, as today.

## The apps

The design is approved, with its pictures and words. 

- **"Music folder"** gets "Remove folder" at the left of the buttons, in the error colour. On a phone it is above them.
- **"Remove this folder?"** is a 420 dialog with the path, the numbers and the files line, then Cancel and Remove
  (destructive). Focus starts on Cancel. Cancel and Esc go back to "Music folder". Remove is off until the numbers are
  there. A folder with no tracks shows only the files line. An error shows above the buttons.
- **The row** reads "Removing" and can't be opened until the folder is gone. The page asks every 2 seconds, as for scans.
- **Playlist and Favourites:** `GoneRow` on the web, `TrackRowViewModel.Gone` in Desktop.
- The library pages load again when the removal ends, through the same hub event as a scan's end.
- The build takes the unwired Combine state off this branch: in `AddFolder.tsx`, `addMusic.ts`, `index.css`, `AddMusic.cs`
  and `AddMusicView.axaml`. The wizard is then as it is on main.
- A track of the folder that is playing stops as it does today when its file is gone. The queue goes on.

### Copy

| Where | Before | After |
|---|---|---|
| "Music folder", button | — | Remove folder |
| Dialog, title | — | Remove this folder? |
| Dialog, text | — | 596 tracks and 31 albums leave Coral. In playlists the tracks stay, greyed out. The files stay on the disk. |
| The same, one track | — | 1 track leaves Coral. In playlists the track stays, greyed out. The files stay on the disk. |
| The same, no tracks | — | The files stay on the disk. |
| Dialog, second text | — | Everything comes back when you add the folder again. |
| Dialog, buttons | — | Cancel / Remove |
| Folder row | 596 tracks | Removing |
| Greyed row, tooltip and toast | — | The music folder this track belongs to is gone. |
| Greyed row of a single file | — | This track’s file is gone. |
| Greyed row, menu | — | Remove from playlist / Remove from favourites (existing words) |

## Files

- `src/lib/Coral.Database.Models`: `RememberedTrack.cs`, `RememberedTagOverride.cs`, `RememberedAlbum.cs`,
  `RememberedArtist.cs` (new), `MusicLibrary.cs`. `src/lib/Coral.Database`: the context and one migration.
- Playlists: `PlaylistDto.cs`, `DtoMapper.cs`, `UserPlaylistService.cs`, `PlaylistService.cs`.
- `src/lib/Coral.Services/Indexer/TrackMemory.cs` (new), `IndexerService.cs`, `EmbeddingService.cs`,
  `TagOverrideStore.cs`, `TagEditService.Steps.cs` (Undo leaves files outside the music folders alone),
  `LibraryService.cs`, `ScanChannel.cs`.
- `src/server/Coral.Api`: `MusicFoldersController.cs`, `ScanWorker.cs`, `openapi.json` (from the build).
- Web: `GoneRow.tsx` (new), `Library.tsx`, `Hero.tsx`, `menus.tsx`, `AddFolder.tsx`, `Settings.tsx`, `folders.ts`, `index.css` (started), `queries.ts`, `schema.d.ts` (generated).
- Desktop: `Rows.cs`, `LibraryPages.cs`, `TrackCoverRow.axaml`, `PlaylistView.axaml`, `AddMusic.cs`, `ModalLayer.axaml`, `MusicFoldersView.axaml`, `Settings.cs`, `Styles.axaml` (started),
  `CoralApi.cs`, `Menus.cs`, `LibraryScans.cs`, `Models.g.cs` (generated).
- `docs/design/web/README.md`: the dialog, the button, the folder's row and the greyed row.

## Tests

- **Services:** remove and add again, one test for each row of the table, with two users. Playlists unchanged, changed
  and deleted meanwhile, and one with the same track twice. Back through a parent folder. An album in two folders.
- **Playlists and Favourites:** H1, T1, H2, T2: remove House, then Techno, and add the parent. Every row has its id and place
  all the time, is greyed while its track is away and normal after. A folder with more than 50 directories in another
  order than the playlist, also with a scan stopped after the first batch. Two drives unplugged at different times. A
  greyed row moved, removed, and one liked again meanwhile. The mosaic, More like this, downloads and counts with greyed
  rows. A second copy of a path leaves no greyed row.
- **Removed again early:** add the folder again, remove it after the first batch, add it again. Every play is there once.
- **Today's iPhone app:** `tracks` has only tracks that can play, and its fields are as before.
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
- **Web e2e:** numbers, Cancel, Remove, error, "Removing", greyed rows with hover and tap, Play and Next past
  them, only greyed rows, phone and desktop. **Desktop:** the same as view tests.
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

About 890 lines of app code: server 560, web 140, desktop 190. Without tests, the migration and generated files. About 180
of them are on this branch.

As built: 1,071 lines (server 715, web 162, desktop 194), and 158 lines went.

- The server gets smaller by about 70 lines: 110 for the places go, and 40 for `gone` come.
- The apps grow by about 130 lines for the greyed rows on two pages each.
- Moving the sound analysis to a second table (about 60 lines) could come later. Without it, Coral analyses the tracks
  again.
