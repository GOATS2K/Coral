# Files can be renamed after their tags in the web app

## In the app now

I ran main's web app on a copy of the test library, signed in as an admin, and opened Edit tags for "Kodak Dreams".

- "Fill from filename" reads tags out of the names. Nothing goes the other way: no button, menu or field changes a name.
- The library's names are mostly tidy already. With `{track} - {artist} - {title}` this album would get 4 new names of 14:
  its files have "&" where the title has "/".
- With values typed in the fields, nothing says which tags another tool of the editor would use.

## Goal

An admin opens "Tag to filename", sees every new name, and presses "Rename 13 files". The files get those names. Plays,
favourites, playlists and analysis stay. Undo in the toast gives the old names back.

## What comes from #535 (covers, PR #405)

I read its branch and its plan completely. Nothing was missing. This plan is written as if it is merged:

- `RunSwap`, `RunUndo`, `Reverse` and `RecoverOne` in `TagEditService.Steps.cs` already take a second kind of step (a cover
  image). A rename is the third kind, in the same places.
- `savedToast(result, kind)` gets the kind `'names'`, and `errors` in the "not saved" dialog stays.
- After a rename with typed values left, the editor reads its files again, as `withFreshStamps` does.
- The editor's cover is a button there. This branch touches the lines next to it, so the build starts with main merged in.

## The design

Written on this branch in `TagEditor.tsx`, with the texts approved for `RenamePane` and `PatternField`.

- "Tag to filename" is a small button beside "Fill from filename". The open one of the two has an edge in the accent colour.
- Its list takes the place of the fields, since the names come from saved tags. Typed values stay in the fields.
- The dialog's own buttons become "Back" and "Rename 13 files". "Save to" is hidden. Back goes to the fields.
- **Typed values that aren't saved:** a line says "Your changes are not saved. New names use the saved tags." The list and
  the button work on the saved tags. After the rename the editor stays open with the typed values, ready for Save. With
  nothing typed it closes.

Changed from what was approved before:

1. The line about Rekordbox is above the list. Under 14 files nobody saw it before pressing the button.
2. There are no folder rows, and no ready-made template with a folder.

### Copy

| Before | After |
|---|---|
| — | Tag to filename |
| — | Back |
| — | Rename · Rename 1 file · Rename 13 files |
| — | Now 01_old_name.flac |
| — | Same name |
| — | Keeps its name |
| — | Title is empty · Artist & title are empty |
| — | Artist & title are empty. Fill in the tag first, or change the template. |
| — | Another file is named 05 - Title.flac |
| — | Windows cannot use the name CON.flac |
| — | The new name is too long |
| — | Some files would get the same name. |
| — | The template gives no file name. |
| — | A file name cannot contain / or \. |
| — | A { has no }. · A } has no {. · A {} has no tag name. |
| — | Your changes are not saved. New names use the saved tags. |
| — | Other apps, such as Rekordbox, lose renamed files. |
| — | Renamed 13 files. (toast, with Undo) |
| — | 1 file not renamed · 12 files renamed. |
| — | Coral could not rename the files. |
| — | New names (screen readers) |

The reasons in "1 file not renamed" are the ones a tag save has ("This file is in use."), without "Save in Coral".

## What changes

### The names (web)

The editor has each file's saved tags, so the app makes the names itself while the user types, as Fill from filename does
(`formatName` in `tagPattern.ts`). It sends the names it shows, so a file never gets a name nobody saw.

- A WAV, M4A or AIFF without a title has an empty Title in the editor. Before, the editor showed its file name there.
- Saved tags are what Coral shows: the file's, with the values that are only in Coral in their place.
- A track number has two digits, `{year}` has four. Characters a name can't hold (`/ \ : * ? " < > |`) become "-", also
  when they come from a tag ("AC/DC"). Spaces and dots at the end go. The file type stays as it is.
- A file with an empty tag that the template needs keeps its name.
- The recent templates are the ones Fill from filename has. They are the same kind of template, and this needs no
  database change.

### The API (admins)

- `POST /api/tracks/names/check`: track ids with their new names. It answers which names can't be used and why (`Taken`,
  `Reserved`, `TooLong`). The app asks 250 ms after the last key. The button is off
  until the answer is there.
- `PATCH /api/tracks/names`: the same request, and it renames. It answers with the tag editor's `TagsSaveResultDto`.
- Undo is the existing `POST /api/tracks/tags/undo`. A rename is the user's last save, like a tag save.
- A name with `/` or `\`, or with another file type, is refused with 400. So a file never leaves its folder or its type.

### Checks before a file is renamed

They run on the server, for the check and again for the rename:

- The folder is listed, and names are compared without case and in one Unicode form. So `Tide.flac` and `tide.flac` count as
  the same name on Linux too.
- Two files of the request with one name: the whole request is refused.
- A name that another file of the request leaves is free. Files are renamed in that order. When files would swap names in a
  circle, they keep their names, with "Another file is named …".
- The file and its folder are inside the music folder (`LibraryPaths.IsInside`).
- `File.Move` without overwrite makes the rename. It is the last check: it refuses a name that exists.

### A safe rename

A rename is a `TagStep` with `Renames`: `Path` is the old name, `Target` the new one. No copy is made, so it also works for
M4A, WAV and AIFF. For each file:

1. The step is in the journal before the file is touched, with the file's size and time.
2. The file is renamed. `OwnChanges` gets both names, so the file watcher ignores it.
3. The path in the database changes in one transaction: every `AudioFile` row with the old path (two music folders can hold
   one file), and for a file that is an album of its own also the key made from its path (`LooseFiles.GroupKey`, on the
   album and on the track). Without that, the album would get a new id.
   The path is the one the folder lists: a Mac's HFS+ drive spells "é" as "e" and an accent, and the scan compares with it.
4. The step is written down as done.

Track ids never change, so plays, favourites, playlists and analysis stay. After it the normal refresh reads the files again.

**After a crash**, at the next start and before any scan, Coral looks where the file is. It is under the old name, or under
the new one with the size and time written down. The path in the database is set to that name. Then the rename goes back like
every cut-off save, and the files have their old names. While the drive is away it waits, as now.

**Undo** goes through the steps in reverse. It renames a file back only while the database still has it under the new name and
no other file has the old one. A file whose tags changed since still gets its old name back.

### Files in use

Linux and macOS rename an open file, and the music plays on. Windows can refuse it. Then the file keeps its name and is in
"1 file not renamed" with "This file is in use." It does not wait, since the user can press the button again.

A sound analysis that waits in the queue holds the old path. Today it would fail, and Coral would never analyse that track
again. `EmbeddingWorker` reads the path from the database when a job starts, and a failure is not stored when the path has
changed since.

## Files

- `src/lib/Coral.Services/Tagging`: `TagSteps` (rename step), `TagUndoStore` (`TagStep.Renames`), `TagEditService.Steps`
  (undo and recovery); new `TagEditService.Names.cs` (checks, order, rename)
- `src/lib/Coral.Dto/Models/TagEditorDtos.cs`, `src/server/Coral.Api/Controllers/TrackTagsController.cs`,
  `src/server/Coral.Api/Workers/EmbeddingWorker.cs`
- Generated: `openapi.json`, `schema.d.ts`, Desktop's `Models.g.cs`
- `src/clients/Coral.Web`: `ui/TagEditor.tsx`, `ui/tagPattern.ts`, `lib/tagEditing.ts`, `state/tagEditor.ts` (`nameCheck`, there
  for the design only, goes), `index.css`
- `docs/design/web/README.md` (Tag editor) and `docs/plans/tag-editor.md`

## Tests

Server, with real files in a temporary music folder (`TagEditServiceTests.Names.cs`):

- An album is renamed: the audio and tags are the same bytes, track and album ids stay, and so do a play, a favourite, a
  playlist and an embedding, also after a full rescan. Undo gives every old name back.
- A name another file has, also in other case: that file stays, byte for byte, and both keep their names.
- Two new names that differ only in case: refused, and nothing changes.
- A changed case only (`tide.flac` to `Tide.flac`), a chain (1 takes the name of 2, 2 gets a new one), and a circle.
- A file without tags that is an album of its own: the album keeps its id and its favourite, also after a scan. Its name is
  the file's name, so it follows. With a title the name stays.
- A file in two music folders: both tracks stay.
- A file made between the check and the rename is not overwritten.
- `/`, `\`, `..` and another file type are refused. An M4A is renamed.
- Undo when the old name is taken: the file keeps its new name, and the reason is there.
- A stop between the rename and the database, once for a rename and once for its Undo: the next start puts the old names back,
  and a scan loses no track.
- A track that waits for analysis is renamed: it is analysed. A user who is not an admin gets 403.

Web:

- Unit (`tagPattern.test.ts`, cases in `templates.json`): names from tags, two digits, year, "AC/DC", empty tags, errors.
- Playwright (`tag-editor.spec.ts`, phone and desktop): open, change the template, rename and Undo; a file with an empty tag;
  a taken name; `/`; typed values stay after a rename; the "not renamed" dialog.

I run the tests of the changed code: `Coral.Services.Tests` (Tagging, Indexer), `Coral.Api.Tests`, the web unit tests and
`tag-editor` in Playwright. The pull request's checks run the rest. Then by hand on a writable copy of a few real albums with
`.kiruna/scratch-api.sh`, in Chromium and Firefox.

## Open questions

None that stop the work. I assumed:

- Renaming with typed values is allowed, with the line above. The other way would be to turn the button off until Save.
- A file next to a track with the same name (.lrc) keeps its name.
- Coral never changes a .cue file, and the app does not mention .cue files (decided by the user). A test checks that one next
  to the tracks has the same name and bytes after a rename and after its Undo.
- A rename replaces the last tag save as the one Undo takes back, as each new save does.

Known limits:

- On Linux and macOS, .NET looks for the new name and then renames. Another program that makes a file with that name
  between the two, within microseconds, loses it. Coral itself never does this, as one queue changes the files.
- A tag save by another admin can't be undone after its files were renamed. It says "This file changed since."

## Next tasks

- Folders in the template: files move to `{album}/…` with their cover.
- The same in Coral.Desktop.

## Size

About 480 lines of app code: 140 for the web screens (written, on this branch), 60 more in the web app, and 280 on the server.
Generated files are not counted.
