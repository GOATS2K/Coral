# 539: Tag to filename can sort files into folders

## In the app now

I ran #537's server and web app on a copy of the test library, signed in as an admin, and opened Edit tags › Tag to
filename.

- "Kodak Dreams" is in `2020 - Kodak Dreams`. With `{albumartist}/{year} - {album}/{track} - {title}` the app says "A file
  name cannot contain / or \." and "Rename" is off. The server also answers 400 to a name with `/`.
- 30 of the 31 albums have every tag this template needs. "Gang Signs & Prayer" has no album artist in any file.
- "All Eyez On Me" has its files in `Part 01` and `Part 02`, and `cover.jpg` in the folder above them.

## Goal

An admin types a template with `/`, sees every file under its new folder, and presses "Rename 14 files". The files move
inside their music folder, the cover image too when the whole album moves, and empty folders go. Undo moves everything back.

## What comes from other tasks

I read all of these branches. No part was missing. All four are on main now, and main is merged into this branch.

- **#537 (PR #408):** `RenamePane`, `newNames`, `formatName`, `POST /api/tracks/names/check`, `PATCH /api/tracks/names`, the
  rename step (`TagStep.Renames`), its recovery and its Undo, `EmbeddingWorker` reading the path when a job starts.
- **#505 (PR #409):** removing a music folder (`MusicLibrary.Removing`, `ScanType.Remove`), and `TrackMemory`, which gives a
  track back when its file is found again at the same path.
- **#538 (PR #411):** the desktop app's Tag to filename: `TagTemplate.Write`, `TagEditorNames.cs`, its list and its notes.
- **#544 (PR #410):** a larger music folder takes in a smaller one, and the smaller one's row goes.

## The design

Real albums on #537's screen. This branch has the new parts only: `NameFolders.tsx` (the folder heading and the line about
moving) and its style. Wiring them into #537's pane is part of the build. The answer about the cover image, and "Coral
cannot reach the new folder", were put in by hand for the pictures.

- Each folder is a heading over the names that go there. A file that stays is under the folder it is in now, with its reason.
- Without `/` in the template the list looks as before: no headings.
- "Templates" gets "Album folder". It shows in Tag to filename only.
- The desktop app draws the same heading and lines.

### Copy

| Before | After |
|---|---|
| A file name cannot contain / or \. | — (`/` and `\` both start a folder) |
| Other apps, such as Rekordbox, lose renamed files. | — |
| — | The files move to this folder, with the cover image. |
| — | The files move to this folder. · The file moves to this folder. |
| — | The files move to these folders, with the cover image. (disc folders of one album) |
| — | The files move to these folders, with the cover images. (two images or more) |
| — | The files move to these folders. |
| — | The file moves to this folder, with the cover image. (a folder with one track) |
| — | The template gives no folder name. |
| — | Coral cannot reach the new folder (under a file's name) |
| — | Coral cannot reach the new folder. · This folder is on another drive. (reasons in "1 file not renamed") |
| — | Album folder (in Templates) |
| — | Music folder (heading of files that are in no folder) |

The cover image is in the line only when every album folder in the list gets one. Disc folders (`CD1`, `CD2`) count as their
album folder. The button, the toast and all other lines stay as in #537 and #538.

The line about other apps goes in the web app and in the desktop app. It came with #537 and #538, so the build removes it
there, with its checks in both apps' tests and its words in `docs/design/web/README.md`. No text in the UI mentions `.cue` files.

## What changes

### The names

- The app splits the template at `/` or `\`. Each part follows #537's rules for a name. A `/` inside a tag stays "-": "AC/DC"
  gives the folder `AC-DC`.
- "The template gives no folder name." is only for an empty part in the template itself ("//").
- A tag that is only dots can leave a folder or file name empty. Then only that file keeps its name, with the same line as
  for an empty tag ("Album is empty").
- A template with `/` always starts at the music folder. One without leaves files in their folder.

### The API

Additions only, so `VERSION` stays.

- `TrackNameDto.folder` (optional): the folder inside the music folder, with `/`. Without it the file stays in its folder.
- `NamesCheckDto.coverImages`: how many images move. It is 0 unless every album folder in the list gets one.
- `NamesCheckDto.folders` (an asked folder → how the disk already spells it), and `NameProblem.Unreachable`.
- 400 for a folder with an empty part, `.`, `..`, or a character a name can't hold.

### Where a file goes

- **Inside its music folder.** The target is checked with its links followed (`LibraryPaths.IsInside`), for the check and
  again just before the move. When one music folder is inside another, the inner one counts, so the file stays in both.
- **An existing folder is used as the disk spells it.** `moon band` and `Moon Band` are one folder on every system. The list
  shows the disk's spelling. This matters: a path spelled otherwise in the database looks like a lost file to the next scan.
- **Nothing is overwritten.** #537's comparison of names now covers the new folders too.
- **A move is one rename, never a copy.** I tested this: `File.Move` copies and deletes when the target is on another drive,
  and a stop would leave two files or half of one. `Directory.Move` with a file only renames and also refuses an existing
  target. So a mounted drive inside the music folder gives "This folder is on another drive."

### A drive that is away

One rule, for making a folder, Undo and recovery. Walk up from the wanted folder to the first one that exists:

- The music folder itself is missing: away.
- The name is listed there but does not open (a link to a drive that is away): away.
- That folder is empty, and Coral has tracks in it: away. An unplugged drive leaves such a folder.
- Otherwise the missing folder may be made.

For the forward move "away" gives `Unreachable`, and the file keeps its name.

Recovery asks about the file first and about the folder last:

1. The file is at one of the step's two ends, with the size and time written down: that end is where it is. Nothing is away.
   An old folder that is empty because its last file just left is therefore normal, also while the database still has the
   track there.
2. The file is at neither end, and the folder of one of them is away: the operation waits.
3. The file is at neither end, and no folder is away: the file is gone. The operation ends without it and blocks nobody.

### The move

For each file, as #537 does it: write the step down, make the folder, rename, change the path in the database, write "done".
Track ids stay, so plays, favourites, playlists and analysis stay.

- **Albums without an album artist** are found by their folder (`dir:…` in `AlbumIdentity`). A move would give them a new id.
  So the key changes with the path, in the same transaction. Undo does the same the other way.
  - Each track's own key changes with its file. The album's key changes when its last track leaves the old album folder: from
    `dir:<old>` to `dir:<new>`, or from `join:dir:<old>` to `join:dir:<new>`.
  - `join:itunes:` and `join:ipod:` keys stay as they are. The scan plans those joins again, and `AlbumRedirects` takes the
    old id and the favourites along.
  - Redirects that lead to this album and have the key `dir:<old>` get `dir:<new>` (`AlbumRedirect.GroupKey`). So a joined
    album that splits later still gives its old ids back.
  - **The target folder has the same album already** (same name, year, totals and key): the moved album keeps its key. The
    scan puts its tracks on the album that is there, and `AlbumRedirects` leads the old id and the favourites to it, as today.
    After Undo the scan gives the old id back by the old key.
- **The cover image** moves after the music files, as a step of its own without a track. It is the image Coral uses
  (`AlbumArtworkSource.FolderImage`).
  - It moves when every music file in its folder and in the folders below it goes to one new album folder. That is
    `AlbumIdentity.AlbumDirectory` of the new path, so `CD1` and `CD2` count as their parent.
  - It goes to that album folder, when that folder and its disc folders have no other music and no image.
  - This covers a move into disc folders, out of them, and "All Eyez On Me".
- **`.cue` files** are never changed, moved or renamed. They stay in the old folder, and so does the folder.
- **Empty folders** go last: the old folder, then the ones above it while they are empty. Never the music folder.
  `Directory.Delete` without its recursive option refuses a folder with anything in it, also when a file came in at that moment.
- `OwnChanges` gets the folders too, so the file watcher starts no scan for them.
- The count in the toast is the music files. The cover image is named only when it could not move.

### Undo and recovery

- Undo runs the steps in reverse: the image, then the files. It makes the old folder again when the rule above allows it, and
  the folders it empties go.
- After a crash each step is matched with the disk in the order above, and the paths in the database follow. Then the
  operation goes back, as in #537. The empty-folder rule is asked only after that, so the old folder that the stop left empty
  counts as reachable and the file goes back into it.

### Moving and removing a music folder

- Both run in ScanWorker's one queue, so they never overlap. No lock.
- `DELETE` marks the folder before its job runs. A move that starts in between is refused with the existing line "Coral
  doesn’t have this music folder."
- **A stop in the middle of a move, then the drive goes away, then the folder is removed.** Without a change, the open
  operation would block every later tag save of that user. So it is put aside in the journal under an id of its own. When the
  folder is added again, ScanWorker recovers it before the scan reads the folder.
- **A set-aside move finds its music folder by path**, never by the folder's id: the innermost music folder that contains the
  path. After #544 that can be a larger folder than the one it started in.
- **What #505 remembers moves with the file.** In that case the tracks are remembered at mixed paths: files that moved before
  the stop at the new one, the file of the stop at the old one. So a step changes the path everywhere in one transaction:
  in `AudioFiles`, and in `RememberedTracks` for the same track id, or for the same path and size. The album key follows in
  both places too (`Album.GroupKey` and `RememberedAlbum.GroupKey`). Another file's memory at that path stays as it is.
  - The recovery then moves each file back and its memory with it. The scan finds every file where its memory says.
  - An Undo that was cut off goes on in the same way.
  - A step may run when the track is in the library or in the memory at the file's path. When it is in neither, the file stays.
  - The same holds without a removal, when a scan remembers the tracks of an unplugged drive inside a music folder.

## Files

- `src/lib/Coral.Services/Tagging`: `TagEditService.Names.cs` (folders, order, cover image, album key), new
  `TagEditService.Folders.cs` (spelling, away, make and remove), `TagEditService.Steps.cs` (undo, recovery), `TagSteps.cs`
  (move, make a folder, remove a folder), `TagUndoStore.cs` (put aside)
- `src/lib/Coral.Dto/Models/TagEditorDtos.cs`, `TrackTagsController.cs` (its summary)
- Generated: `openapi.json`, `schema.d.ts`, `Models.g.cs`
- `src/clients/Coral.Web/src`: `ui/NameFolders.tsx` and `index.css` (written), `ui/TagEditor.tsx`, `ui/tagPattern.ts`
- `src/server/Coral.Api/Workers/ScanWorker.cs`: before a folder's removal it puts the unfinished operations of that folder aside
- `src/lib/Coral.Services/Tagging/TagTemplate.cs`, and in `src/clients/Coral.Desktop`: `ViewModels/TagEditorNames.cs`,
  `Views/TagEditorView.axaml`
- `docs/design/web/README.md` (Tag editor), `docs/plans/tag-editor.md`

## Tests

Server, real files in a temporary music folder:

- An album moves with its cover, and Undo brings it back: same bytes, track and album ids, plays, favourites, playlists and
  analysis, also after a full rescan. The old folder and its empty parent go, and come back. The same without an album artist.
- `CD1` and `CD2` into one folder. A cover above two folders. A folder that has a cover already: both images stay.
- An album moves with `{albumartist}/{album}/CD{disc}/{track} - {title}`: the cover is in the album folder, the disc numbers are
  the same after a full rescan, and Undo brings all back.
- Half an album moves: the cover stays. A `.log` stays, and so does the folder.
- A `.cue` file stays where it is with the same name and bytes, after the move and after Undo.
- A joined album without an album artist keeps its id after a move and a rescan.
- A move into a folder that has the same album: no track, play or favourite is lost, and Undo gives the old album id back.
- A name taken in the new folder, also in other case: both files stay, byte for byte. A new folder that is a file's name.
- An existing folder in other case: used as spelled, and a scan loses no track.
- `..`, an absolute path, an empty part, a link that leads out: refused, and nothing changes.
- Away: the music folder missing, an empty folder that has tracks, a dead link. No folder is made and no track is lost. The
  same for Undo.
- Another drive (`/dev/shm` on Linux, skipped elsewhere): the file stays, and there is no copy.
- A stop after the rename and before the database, once for a move and once for its Undo: the next start puts it right.
- The same stop on the only file of a folder: the old folder is empty and the database has the track there. The next start
  puts the file back, a tag save works after it, and a scan loses no track. A file deleted meanwhile from
  a folder with other files blocks nobody.
- `DELETE` before a waiting move: refused. A move that waits before `DELETE`: it ends first, then the folder leaves.
  Added again: everything is back at the new paths.
- Three files, a stop at the second, drive away, folder removed: a tag save works meanwhile. Added again and scanned: all
  three have their ids, plays, favourites and playlist places, and the album its id. Once for a move, once for its Undo, and
  once with an unplugged drive and no removal. Another file's memory at one of the paths is unchanged.
- A move in `Music/House` is set aside, House is removed, `Music` is added: everything comes back.

Web: unit cases in `templates.json` (folders, `\`, "AC/DC", empty parts, a tag that is only dots), which the desktop app's
`TagTemplateTests` run too. Playwright, phone and desktop: move and Undo with
the folder sent, several folders, a file that stays, "Album folder", the error, no headings without `/`.

Desktop, in `TagEditorViewTests`: the headings, the lines about moving, and the folder sent.

I run the Tagging, Indexer and ScanQueue tests, the web unit tests and `tag-editor` in Playwright. The pull request's checks
run the rest. Then by hand on a writable copy of a few albums, in Chromium and Firefox.

## Open questions

None that stop the work. I assumed:

- A hidden file such as `.DS_Store` is another file: it stays, and the folder with it.
- The button and the toast say "Rename" and "Renamed" for a move too.

Known limits:

- A template that changes only the case of a folder's name changes nothing.
- A file without a disc number that leaves `CD2` has no disc number any more. Coral read it from the folder.
- After a stop, somebody deletes the moved file and its folder is empty then: this looks like a drive that is away, so the
  operation waits. It ends when the file is back or the music folder is removed.
- An empty drive folder that Coral has no tracks in looks like any empty folder.

## Size

About 360 lines of app code: 240 on the server, 75 in the web app (25 written, on this branch), 45 in the desktop app.
Generated files are not counted.

As built: about 670 lines with their comments, 526 of them on the server. 132 lines went. The server grew most in finding a
folder (a drive that is away, the disk's spelling) and in the album keys.
