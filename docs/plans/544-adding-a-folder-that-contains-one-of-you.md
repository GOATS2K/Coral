# 544: adding a folder that contains one of your music folders can combine the two

This builds on #505 (PR #409), which is not on main yet. The build starts after its merge. I read its whole branch,
and the pictures as code: they are in the last commit before the task was split (`05983396`). I could not open the
pictures on its task page.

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
- No file is changed. No folder is ever hidden, so each one can be removed at any time.
- As little code as possible: no new column, no migration, no new endpoint.

## How it works

1. Done answers `ContainsMusicFolder` as today, now with the paths of the folders inside. The row offers "Combine".
2. The next Done sends those paths back as `combineWith`. The server refuses again when a folder inside is not among
   them, so a folder that somebody added meanwhile is never combined without asking.
3. The server adds "Music" and queues its first scan, as for any folder. House stays an ordinary folder until then.
4. When ScanWorker starts that first scan, one transaction moves House into "Music": its audio files and skipped files get
   the new folder, its unfinished work marks (`AlbumJoinsPending`, `LooseFilesPending`, `AlbumNamesPending`) are added
   to Music's, and House's row is deleted. ScanWorker runs one job at a time, so no scan runs beside it. No locks.
5. The scan goes on. House's files are known, so only new files are read.

**Which folders move.** Every folder whose path is inside the one that is scanned, and only in its first scan
(`LastScan` is empty). Nothing needs to be stored: `AddMusicFolders` lets a folder contain another one only after
Combine. Older versions of Coral could have one folder inside another. Both were scanned there, so they stay as they are.

**What changes from #505's first plan.** It hid House at once with a new column, `CombinesInto`. It then had to count
its tracks for "Music", stop its scan, and make it visible again when "Music" was removed. House now stays in the list
until the move, which is usually a second. All of that code goes.

| When | What happens |
|---|---|
| "Music" is removed before its first scan | Its scan is skipped (#505) and its row goes. House was never touched |
| "Music" is removed after the move | House's tracks go with it and are remembered (#505). The dialog's numbers include them |
| Coral stops before, during or after the move | It is one transaction. The scan at the next start does it, or finds it done |
| House is being scanned | That scan ends first |
| House is removed before the move | Removal first: `Music`'s scan brings everything back (#505). Move first: House's row is gone and the removal has nothing to do. The tracks stay, as "Music" has them |
| Coral asks about the GPU first | Both folders are in the list, and House plays, until the answer |
| House's drive is unplugged | Its tracks are remembered and greyed in playlists until it is back (#505) |
| A folder above "Music" is added too, before the scan | It names both, and takes both in |
| A job for House is still in the queue | It finds no folder and ends, as for a removed one (#505) |

House's albums without a name stay as they are. The choice in the wizard is for new files, and for a file of House when
it is read again. When House had an unfinished regroup, it ends with Music's choice.

## API

Additions only, so `VERSION` (2.1.0, not released) stays.

- `AddMusicFolderRequest.combineWith`: paths, may be left out. Both add calls take it.
- `FolderProblem.folders`: the paths of the folders inside, only with `ContainsMusicFolder`.

A client that sends no `combineWith` gets the same refusal as today. iOS has no Music folders page and does not change.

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

From #505, used as it is: `Removing`, `RunningScan`, `RemoveLibrary`, `TrackMemory`, `DELETE /api/music-folders/{id}`.

- `src/lib/Coral.Services/MusicFolderChecks.cs`: `NewMusicFolder.CombineWith`, `FolderProblem.Folders`, the check and the
  line for several folders.
- `src/lib/Coral.Services/Indexer/IndexerService.cs`: `TakeInFoldersInside(library)`, the move.
- `src/server/Coral.Api/Workers/ScanWorker.cs`: calls it in `ProcessIndexScan`, after the checks for a removed and a held
  folder and before the files are listed.
- `src/server/Coral.Api/Controllers/MusicFoldersController.cs`: the request's field. `openapi.json` from the build.
- Web: `lib/addMusic.ts`, `ui/AddFolder.tsx`, `index.css`, `schema.d.ts` (generated).
- Desktop: `ViewModels/AddMusic.cs`, `Views/AddMusicView.axaml`, `Models.g.cs` (generated).
- `docs/design/web/README.md`: Combine, under "Adding music".

## Tests

- **`MusicFoldersTests`:** refused without `combineWith` and with one of two folders named, with all paths in the answer.
  Added with all of them. Several folders inside, and the line for them. The existing refusals.
- **`IndexerServiceTests`:** ids, dates, plays, playlist places, favourites, tags saved only in Coral and skipped files are
  equal before and after, with two users and with two folders inside. Every file's bytes and write time too. The marks go
  along. A failure inside the transaction leaves both folders as they were. Two old folders, one inside the other and
  both scanned, stay two folders.
- **`ScanQueueTests`:** "Music" removed before its first scan leaves House with its tracks, and House can then be removed.
  A restart before the scan. House removed before the move. A held scan. Jobs of House left in the queue show no scan.
- **Unplugged:** combined while House's drive is away, then back: every play and place is there.
- **Web e2e (`add-music.spec.ts`):** Combine, the line, focus on Done, `combineWith` in the call, refused again, ✕, phone and
  desktop. **Desktop (`AddMusicTests`, `AddMusicViewTests`):** the same.
- **Run:** these classes, `IndexerServiceTests.Memory`, `LibraryPathTests` and `RemoveFolderTests`. CI runs the rest.
- **By hand:** on a copy of the test library, in both apps, next to #505's approved pictures.

Windows and macOS ignore case in paths. When `Music`'s listing spells House's folder in another case, the scan's
existing step for files renamed only in case keeps the tracks. CI on Linux can't show this.

## Open questions

None that block the build. I assumed that House may stay in the list until the first scan of "Music" starts.

## Size

About 120 lines of app code: server 50, web 35, desktop 35. Without tests and generated files.
