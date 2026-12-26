# 550: Everything in an album's folder goes along when its files move

## In the app now

I ran main's server and web app on a writable copy of "Kodak Dreams" and added `rip.log`, `album.cue`, `Scans/back/01.png`
and `01 - Submorphics - Flash Meters (Intro).flac.asd` to its folder. Then Edit tags › Tag to filename with
`{albumartist}/{year} - {album}/{track} - {title}`.

- The line says "The files move to this folder, with the cover image."
- After "Rename 14 files", the 14 files and `cover.jpg` are in `Submorphics/2020 - Kodak Dreams`.
- The old folder stays, with the log, the `.cue`, `Scans` and the `.asd`. The `.asd` still has the tune's old name, so
  Ableton does not find it. In the code, a rename in the same folder leaves it behind in the same way.
- Undo puts the 14 files and the cover back.

## Goal

When all music of an album's folder goes to one new album folder, the whole folder goes, and the old one is gone. Undo puts
it back. Ableton's file always has its tune's name.

## What changes

### Ableton's file

- `tune.flac.asd` is a step of its own, right after its tune's step. It gets the tune's new folder and name plus `.asd`.
- This is for every tune that is renamed or moved: also in the same folder, in a music folder with loose files, and when
  only a part of the album moves.

### The rest of the folder

`CoverMoves` and `MoveCovers` become `RestMoves` and `MoveRest`. The cover is then one of the files, with no rule about
whether the new folder has room for it.

- **The album's own folder** is `AlbumIdentity.AlbumDirectory` of the file, so CD1 and CD2 count as their parent.
  - The folder above counts only when all of this is true: the album's music is split over two or more folders directly in it,
    its name has the album's name in it and is not the artist's name, and the names of those folders do not have the album's
    name. "All Eyez On Me" needs this: its music is in `Part 01` and `Part 02`, and `cover.jpg` is above them.
  - So an artist's picture stays. "Korn - Discography" with the one folder "Korn" has no split album. With "Korn (CD 1)" and
    "Korn (CD 2)", those folders have the album's name, so each is an album folder and the one above is not.
  - When in doubt, the files above stay. An album with only `Part 01` leaves a cover above it behind, which #539 moved.
  - A music folder itself never counts.
- **All or nothing.** The rest goes when every music file in the own folder and below it goes to one album folder. Music that
  Coral does not know, or a file that is not on the disk, keeps the rest where it is. It is checked again after the music
  moved, as for the cover today.
- **Where a file goes.** It keeps its place: `Scans/back/01.png` goes to `<new>/Scans/back/01.png`.
  - The files of a disc folder follow its music when all of it goes to a disc folder with no other music (`CD1` → `Disc 1`). Otherwise the
    subfolder keeps its name (`<new>/CD1/rip.log`), so two logs with one name never meet.
  - **The cover**, as #539 does: when the new album folder has no cover of its own after the move, the first one found in the
    folders with music goes there. Also when CD1 and CD2 have one each, and from folders like `Part 01`. A disc folder that
    keeps some of its music keeps its cover.
- **Steps.** One `TagStep.Renames` without a track per file, as the cover has now. Recovery and Undo need no new kind of step.
- **Nothing is overwritten.** A name that is taken in the new folder stays. The user sees it in the "1 file not renamed"
  dialog that is there today, with "Another file is named rip.log."
  - Files the system makes (`.DS_Store`, `Thumbs.db`, `desktop.ini`) stay without a word when their name is taken or they are
    gone, also in Undo. They do not count for the line above the list.
- **Links are not followed or moved.** A link in the folder stays, and the old folder with it. The target is checked with its
  links followed (`LibraryPaths.IsInside`), as for the music.
- **Empty subfolders** of the old folder go, through `RemoveEmptied`.
- The tune, its `.asd` and the rest all go through `RenameOne` (inside the music folder, name free, then the step).

### Undo

Undo asks today that a cover is unchanged since the move. Ableton writes its `.asd` again when it opens the tune, so that check
would leave the file behind. For steps without a track it goes: a file that is still at the new path goes back, with the
bytes it has now.

### The API

`NamesCheckDto.coverImages` becomes `oldFolders`: how many album folders go whole and have other files in them. It is 0 when a
file moves out of a folder that keeps something. `coverImages` is in no release yet, not even a beta, and only Coral.Web and
Coral.Desktop read it. `VERSION` stays.

### Copy (web and desktop)

| Before | After |
|---|---|
| The files move to this folder, with the cover image. | The files move to this folder, with everything else in the old one. |
| The file moves to this folder, with the cover image. | The file moves to this folder, with everything else in the old one. |
| The files move to these folders, with the cover image. | The files move to these folders, with everything else in the old one. |
| The files move to these folders, with the cover images. | The files move to these folders, with everything else in the old ones. |
| The files move to this folder, with the cover images. | The files move to this folder, with everything else in the old ones. |

Without other files, or when some stay, the line ends after "folder" or "folders", as today. No other text changes.

## Files

- `src/lib/Coral.Services/Tagging`: `TagEditService.Folders.cs` (the rest), `TagEditService.Names.cs` (`.asd`, `RenameOne`, the
  check, Undo), comments in `TagEditService.Steps.cs` and `TagUndoStore.cs`
- `src/lib/Coral.Dto/Models/TagEditorDtos.cs`
- Generated: `openapi.json`, `schema.d.ts`, `Models.g.cs`
- `src/clients/Coral.Web/src/ui/NameFolders.tsx`, `TagEditor.tsx`
- `src/clients/Coral.Desktop/ViewModels/TagEditorNames.cs`
- `docs/design/web/README.md` (Tag editor, Folders), `docs/plans/tag-editor.md`

## Tests

Server (`TagEditServiceTests.Folders.cs` and `.Names.cs`), real files, bytes compared before, after and after Undo:

- `OtherFilesStayInTheOldFolder_WithTheSameBytes` becomes: a log, a `.cue`, a hidden file and `Scans/back/01.png` go along, the
  old folder is gone, the `.cue` has the same bytes, and Undo puts all back.
- `.asd`: renamed in its folder, moved with the album, moved with half an album, in a music folder with loose files. Undo also
  after Ableton wrote it again. Its new name is taken: it stays, and the result says so.
- Half an album moves, or a music file Coral does not know is there: the rest stays.
- A name taken in the new folder: both files keep their bytes, the result names the file, the others go.
- `CD1` and `CD2` into one folder and into `Disc 1` and `Disc 2`, each with a `rip.log`. `Part 01` and `Part 02` with files above them.
- `CD1` and `CD2`, and `Part 01` and `Part 02`, with a `cover.jpg` each: the first is next to the music, the second goes along.
- One track goes from `CD1` to `CD2` of the same album: the files of `CD1` stay.
- A `.DS_Store` that is in the way, in the move and in Undo: both stay, and no result names it.
- An artist's picture and a text file in the folder above stay: "Moon Band" with one album, "Tide - Discography" with the
  self-titled album in one folder, and with it in "Tide (CD 1)" and "Tide (CD 2)". Files next to loose music in a music folder stay.
- A new folder below the old one. A link to a folder outside: nothing behind it moves.
- `TheCoverStays` keeps its "half" case. With an image or other music in the new folder, the cover now goes, and both images are there.
- `AStopInAMove_PutsTheAlbumBack` gets stops at an `.asd` and in the middle of the rest, for the move and for its Undo.
- `ACueFileNextToTheTracks_KeepsItsNameAndBytes` stays as it is: a rename in the same folder.

Web: the folder tests in `e2e/tag-editor.spec.ts`, phone and desktop size. Desktop: `TagEditorViewTests`. Both check the new line
for one and for several folders, and the short line.

I run the Tagging tests of Coral.Services.Tests, `ScanQueueTests`, `TagEditorViewTests` and `tag-editor.spec.ts`. The pull request's
checks run the rest. Then I repeat "In the app now" by hand, also with "All Eyez On Me", in Chromium and Firefox.

## Open questions

None. The user agreed to these:

- The cover goes also when the new folder has another image or other music. #539 left it behind then. Now "everything else"
  counts, and only a taken name stays.
- The "not renamed" dialog names a `.cue` file when its name is taken, because the user must be told. No text Coral writes
  has `.cue` in it.
- Hidden files such as `.DS_Store` are part of the rest.

Known limits:

- Undo does not make empty subfolders again.
- Files above a split album stay when its folders have the album's name too ("Tide/Tide CD1", "Tide/Tide CD2").

## Size

About 135 lines of app code: 120 on the server, 15 in the two apps. About 60 lines go, most of them the cover's own rules.
Generated files are not counted.

As built: 181 lines of app code came, 93 went. The server has 168 of the new ones.
