# 544: adding a folder that contains one of your music folders can combine the two

This builds on #505 (PR #409), which is merged. The plan is checked against main. The approved design is in #505's
history as code (`05983396`, the last commit before the task was split). I could not open the pictures on its task page.

The user approved two choices:

- The smaller folder stays in the list until the first scan of the larger one starts.
- The larger folder's choice for albums without a name applies to the smaller folder's files when they are read again.

## In the app now

I ran #505's branch on a copy of the test library, with `Music/House` (29 tracks) and `Music/Techno` (11 tracks).

| I did | I saw |
|---|---|
| Added `Music/House` in the wizard's API call, then `Music` | 400, `ContainsMusicFolder`: "Coral already has /tmp/lib/Music/House, which is inside this folder." |
| The same in the web app, one folder higher: Settings › Music folders, Add a music folder, Done | The same line in red under the path. The only button on the row is ✕ |
| Sent `combineWith` with the call | The same 400. The server does not know the field |

**A trial of the plan.** In that copy's database I gave House's files to a new row for `Music`, deleted House's row and
scanned. All 29 tracks, their 2 albums, 5 plays, 1 favourite and 2 playlist places were the same, row by row. Coral read
the 11 new files only.

## Goal

- The wizard offers to combine the folders. The tracks of the smaller folder keep their ids, dates, plays, favourites and
  playlists. The larger folder is scanned as usual.
- Combining changes only the database. No file on disk is changed, .cue files included.
- No folder is ever hidden, so each one can be removed at any time.
- As little code as possible: no new column, no migration, no new endpoint.

## How it works

1. Done answers `ContainsMusicFolder` as today, now with the paths of the folders inside. The row offers "Combine".
2. The next Done sends those paths back as `combineWith`. The server refuses again when a folder inside is not among
   them, so a folder that somebody added meanwhile is never combined without asking.
3. The server adds "Music" and queues its first scan, as for any folder. House stays an ordinary folder until then.
4. When ScanWorker starts that first scan, one transaction moves House into "Music":
   - Skipped files: double rows for one path are deleted first, as folder and path are unique. The rest go to "Music".
   - Audio files go to "Music". Two rows for one path both go (see "Two rows for one path").
   - House's unfinished work marks (`AlbumJoinsPending`, `LooseFilesPending`, `AlbumNamesPending`) are added to Music's.
     They are set on the object that `ProcessIndexScan` has loaded and saved with it, so this same scan sees them.
   - House's row is deleted.

   ScanWorker runs one job at a time, so no scan runs beside it. No locks.
5. The scan goes on. House's files are known, so only new files are read.

**Which folders move.** Every folder whose path is inside the one that is scanned. The larger folder must be new: it has
never finished a scan (`LastScan` is empty) and has no audio files and no skipped files in Coral. `AddMusicFolders` lets a
new folder contain another one only after Combine, so nothing else needs to be stored.

**Old folders inside each other.** Older versions of Coral allowed them. An outer one that has finished a scan or saved a
file takes nothing in. One that never saved a file looks the same as a new one. Telling them apart needs a new column, so
it is not built. There the smaller folder leaves the list without a question, and its tracks show under the outer folder.
Nothing is lost.

**Two rows for one path.** Two old folders inside each other can both have a row for one file, and "Music" can take in
both. The newest row stays, as today. `DeleteMissingTracks` first gives its track what belongs to the second one: plays,
the marks for plays recommended from it, playlist rows, favourites, hidden marks, tags saved only in Coral and links from
mixes. Then it deletes the second track. If both tracks were a favourite, or both have the same tag, the kept track's own
stays. This replaces today's step, which deletes the second track's playlist rows, and also helps folders that were never
combined.

The two tracks can be on different albums, for example when the old folders had different choices for albums without a
name. The second track then counts as moved to the kept track's album, with the scan's existing `CountMove` and an
`AlbumMoves` row in the same transaction. When that leaves its album empty, `FollowEmptiedAlbums` gives each user's
favourite to the album most of its tracks went to, and the old album id opens that one. This runs before missing tracks are
remembered and before `DeleteEmptyArtistsAndAlbums`, so it also holds when the file itself is gone. An album that still has
tracks keeps its favourite. A stop in between loses nothing: the next scan finds the `AlbumMoves` rows.

**House's drive is unplugged.** Its folder is missing, or has no audio file while Coral has tracks of it. The first scan of
"Music" then ends before it moves, reads or deletes anything. Both folders stay in the list and `LastScan` stays empty.

- The next scan after the drive is back combines them.
- Until then no music of "Music" is added.
- Removing House ends the wait: the next scan of "Music" goes on, and House's tracks are remembered (#505).

**A folder spelled in another case.** On Windows and macOS, Music's listing can spell House's folder in another case. The
scan corrects the stored paths before it loads the tags saved only in Coral, so the tracks and these tags stay. This is
the existing step for files renamed only in case.

**Albums without a name.** House's files keep the old choice until they are read again. Then Music's choice applies. When
House had an unfinished regroup, the first scan ends it with Music's choice.

- Picking the same choice again in "Music folder" does nothing: Save is off, and the server ignores it.
- Picking the other choice, and then the first one again, regroups them all.

**What changes from #505's first plan.** It hid House at once with a new column, `CombinesInto`. It then had to count
its tracks for "Music", stop its scan, and make it visible again when "Music" was removed. House now stays in the list
until the move, usually about a second. All of that code goes.

| When | What happens |
|---|---|
| "Music" is removed before its first scan | Its scan is skipped (#505) and its row goes. House was never touched |
| "Music" is removed after the move | House's tracks go with it and are remembered (#505). The dialog's numbers include them |
| Coral stops before, during or after the move | It is one transaction. The scan at the next start does it, or finds it done |
| `ScanOnStartup` is off and Coral stops before the first scan | Both folders stay in the list. The move happens at the next scan of "Music": the timer, "Scan all folders now" or a changed file in it |
| House is being scanned | That scan ends first |
| House is removed before the move | Removal first: `Music`'s scan brings everything back (#505). Move first: House's row is gone and the removal has nothing to do. The tracks stay, as "Music" has them |
| Coral asks about the GPU first | Both folders are in the list, and House plays, until the answer |
| House's drive is unplugged before the move | The first scan of "Music" waits for it (see above) |
| It is unplugged after the move | Its tracks are remembered and greyed in playlists until it is back (#505) |
| A folder above "Music" is added too, before the scan | It names both, and takes both in |
| A job for House is still in the queue | It finds no folder and ends, as for a removed one (#505) |

## API

Additions only, so `VERSION` (2.1.0, not released) stays.

- `AddMusicFolderRequest.combineWith`: paths, may be left out. Both add calls take it.
- `FolderProblem.folders`: the paths of the folders inside, only with `ContainsMusicFolder`.

A client that sends no `combineWith` gets the same refusal as today.

**iPhone app:** it has Settings › Music folders with Add folder, which shows the server's line in its sheet. It sends no
`combineWith` and gets no Combine button here. "Coral already has 3 folders inside this folder." reads well there. No iOS
code changes.

## The apps

The approved design, in the web wizard (dialog and setup page) and Desktop's:

- A small "Combine" pill under the server's line.
- After the click the line says what happens, in the secondary colour, and the count is back. The focus goes to Done.
- ✕ takes the folder off the list. Nothing is combined before Done.
- Refused again (another folder came meanwhile): the server's new line and the button "Combine" show again.

### Copy

| Where | Before | After |
|---|---|---|
| "Your folders", one folder inside | Coral already has /music/House, which is inside this folder. | The same line, and the button "Combine" |
| The same, several inside | Coral already has /music/House, which is inside this folder. | Coral already has 3 folders inside this folder. |
| After "Combine" | — | Coral combines it with House. Plays, favourites and playlists stay. |
| After "Combine", several | — | Coral combines it with 3 folders. Plays, favourites and playlists stay. |

## Files

From #505, on main and used as it is: `Removing`, `RunningScan`, `RemoveLibrary`, `TrackMemory`, `DELETE /api/music-folders/{id}`.

- `src/lib/Coral.Services/MusicFolderChecks.cs`: `NewMusicFolder.CombineWith`, `FolderProblem.Folders`, the check and the
  line for several folders.
- `src/lib/Coral.Services/Indexer/IndexerService.cs`: `TakeInFoldersInside(library)`, the move and its check for an
  unplugged drive. `DeleteMissingTracks` gives the second track's things to the kept one and
  counts its album as moved.
- `src/server/Coral.Api/Workers/ScanWorker.cs`: calls it in `ProcessIndexScan`, after the checks for a removed and a held
  folder and before the files are listed. The scan ends there when the drive of a folder inside is away.
- `src/server/Coral.Api/Controllers/MusicFoldersController.cs`: the request's field. `openapi.json` from the build.
- Web: `lib/addMusic.ts`, `ui/AddFolder.tsx`, `index.css`, `schema.d.ts` (generated).
- Desktop: `ViewModels/AddMusic.cs`, `Views/AddMusicView.axaml`, `Models.g.cs` (generated).
- `docs/design/web/README.md`: Combine, under "Adding music".

## Tests

- **`MusicFoldersTests`:** refused without `combineWith` and with one of two folders named, with all paths in the answer.
  Added with all of them. Several folders inside, and the line for them. The existing refusals.
- **`IndexerServiceTests`, the move:**
  - Ids, dates, plays, playlist places, favourites, tags saved only in Coral and skipped files are equal before and after,
    with two users and with two folders inside. Every file's bytes and write time too, with a .cue file among them.
  - A failure inside the transaction leaves both folders as they were.
  - Skipped files: two old folders inside each other that skipped the same file, both combined. Two scans of the larger
    folder work.
  - Two rows for one path, with two users: every play, playlist place, favourite, hidden mark, tag and mix link is on the
    kept track. The same with a favourite and a tag on both.
  - The two rows on different albums (`FolderName` and `UnknownAlbum`), with the second one's album a favourite of two users,
    one of whom also has the kept track's album: after the scan both have the kept track's album as a favourite, once.
    The old album id opens it. The same when the file is gone and comes back, and when a stop comes before the favourites
    moved. An album that still has other tracks keeps its favourite.
  - A smaller folder with `LooseFilesPending` gets its correction in that same scan.
  - Stored paths in another case and a tag saved only in Coral, then a scan: the same track id and the same tag. This runs
    on Linux too.
  - Albums without a name: House's files keep the old choice after the first scan, and get Music's when read again. The
    other choice and then the first one again regroups them all.
  - Old folders: an outer one with a finished scan, and one with a stopped first scan and some tracks, take nothing in.
- **Unplugged:** House's drive is away for two scans of "Music", once with a missing and once with an empty folder, then
  back. Ids, plays and places are equal. Removing House while it is away lets the next scan of "Music" go on.
- **`ScanQueueTests`:** "Music" removed before its first scan leaves House with its tracks, and House can then be removed.
  A restart before the scan, also with `ScanOnStartup` off. House removed before the move. A held scan. Jobs of House left
  in the queue show no scan.
- **Web e2e (`add-music.spec.ts`):** Combine, the line, focus on Done, `combineWith` in the call, refused again, ✕, phone and
  desktop. **Desktop (`AddMusicTests`, `AddMusicViewTests`):** the same.
- **Run:** these classes, `IndexerServiceTests.Memory`, `LibraryPathTests` and `RemoveFolderTests`. CI runs the rest.
- **By hand:** on a copy of the test library, in both apps, next to #505's approved pictures.

## Open questions

None. The user approved both choices (see the top).

## Size

About 150 lines of app code: server 80, web 35, desktop 35. Without tests and generated files.
