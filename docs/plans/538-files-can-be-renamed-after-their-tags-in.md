# Files can be renamed after their tags in the desktop app

## In the app now

I drew main's desktop app headless (1440×900, dark and light) on a copy of the test library, signed in as an admin.

- Edit tags for "Somewhere Between The Light" has "Fill from filename". Nothing goes the other way.
- I ran #537's web app next to it on the same library and opened "Tag to filename" for the same album. All 13 files get a new
  name there: the files have "Nu&Logic", and the tag is "Nu:Logic".
- "BOOTLEGGERS-DELIGHT-VOL-5" has a track number in one file only. With `{track}` in the template, the web app renames 1 file.

## Goal

The same as on the web: an admin opens "Tag to filename", sees every new name, and presses "Rename 13 files". Undo in the
toast gives the old names back.

## What comes from #537 (PR #408)

I read its whole branch and its plan. No part was missing. The build starts after its merge, with main merged in, and uses:

- `POST /api/tracks/names/check`, `PATCH /api/tracks/names`, and Undo with `POST /api/tracks/tags/undo`.
- `TrackNameDto`, `TrackNamesDto`, `NamesCheckDto` and `NameProblem`, already in its `Models.g.cs`.
- Its `write` cases in `tests/Content/tagging/templates.json`, its words and its rules.

No server change here.

## The design

Written on this branch in `TagEditorView.axaml`: the web screen in the desktop app's own controls. The lines in it are empty
until the build. The screenshots have the test library's real albums, with the lines put in by hand.

- "Tag to filename" is beside "Fill from filename". The open one has an accent edge.
- The template and the list take the place of the fields. "Back" and "Rename 13 files" take the place of the editor's
  buttons, and "Save to" goes.
- On Windows, Rename comes before Back, as in every Coral dialog there.
- An error of the check or the rename shows above the buttons, where a save's error is. The web app shows a toast. With the
  editor closed, the desktop app does too.

### Copy

Every line is #537's. Its line about .cue files is left out: they are not relevant to this change.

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

## What changes

**The names.** The app makes them from the files' saved tags with each key typed, and sends the names it shows.

- `TagTemplate` (shared by the server and the desktop app) gets `Write` and `WriteError`, next to `Read`. They follow the
  web's `formatName` and `templateError`: two digits for the track number, four for the year, "-" for characters a name
  can't hold, no spaces or dots at the end, and the file type as it is. Both apps are tested on the same `write` cases.
- The first template is the first recent or ready-made one that every file has the tags for, else the first ready-made one.
- Names are compared in one Unicode form, and two files' new names also without case, as on the web.

**The check.** It goes out 250 ms after the last key.

- "Rename" is off until the answer for exactly these names is there. An answer for older names is dropped.
- The app ignores `cueFiles` in the answer.
- When it fails, the reason shows above the buttons and the button stays off. The next key or template asks again.

**A name shown is always the server's.** The list says "Now …", so it needs the files as they are.

- Opening "Tag to filename" reads the files again. The list shows at once with what the editor has, and the button waits for
  the read. When the read fails, the reason shows and the button stays off.
- Undo in the toast can be pressed over an open editor. The editor then reads its files again.
- A file whose name changed gets the new name in the editor, also in "Fill from filename". Its tags and stamp in the fields
  stay as they were read, so a save still notices a change by another app.

**The rename.**

- It uses the client with the 10-minute limit, as a cover save does. The server finishes a rename the app stopped waiting for.
- It shows "Saving · 38 of 200", as on the web.
- **Esc, or a click outside, while it runs:** with nothing typed the editor closes, and the toast takes the progress. With
  typed values it asks "Discard your changes?" first, as it does when nothing runs. A rename does not save those values, so
  `CloseModal` skips the question only while a tag save runs. The rename goes on in both cases.
  - "Keep editing" goes back to the editor, also when the rename ended meanwhile. "1 file not renamed" shows over the question,
    and Done goes back to it.
  - "Discard" closes the editor. The end of the rename does not open it again.
- After it: the toast "Renamed 13 files." with Undo, the open page again, the template in the recent ones, and "1 file not
  renamed" with each reason. That dialog has no "Save in Coral".
- With nothing typed the editor closes. With typed values it goes back to the fields, which keep them. "1 file not renamed"
  goes back there too.
- When it fails, the list stays open with the reason above the buttons. When the editor is closed, or the question is over
  it, a toast says the same reason. It takes the place of the progress toast.
- A tag save that fails after its editor closed says nothing today. It ends in the same place, so it gets the same toast.

**Keys.** Enter in "Tag to filename" renames, as in the web app, when the button is on. After "Back" the focus goes to the
"Tag to filename" button: the button pressed is gone, and without a focus Esc would do nothing.

**No click without a message.** What fails is logged with the whole exception and shown in the editor, or in a toast when the editor is not on screen. Undo goes through
`Shell.Guarded`. No locks: all state is on the window's thread, and a new check cancels the one before.

## Files

- `src/lib/Coral.Services/Tagging/TagTemplate.cs`: `Write`, `WriteError`
- `src/clients/Coral.Desktop`:
  - `ViewModels/TagEditorNames.cs` (new, started here): the names, the check, the rename
  - `ViewModels/TagEditor.cs`: the files read again, the toast's words, the toast for a failure with the editor closed, the "not
    renamed" dialog
  - `ViewModels/Menus.cs` (`CloseModal`): the question while a rename runs
  - `Api/CoralApi.cs`: `CheckNames`, `RenameFiles`
  - `Views/TagEditorView.axaml(.cs)`, `Views/Styles.axaml` (the accent edge), `Views/ModalLayer.axaml.cs` (Enter)
- `docs/design/web/README.md`: "(web)" goes from Tag to filename, and "Desktop:" says where an error shows and that there is
  no line about .cue files.
  `docs/plans/tag-editor.md`: the same.

## Tests

`TagTemplateTests` (`Coral.Services.Tests`): the shared `write` cases, and each error of a template.

`TagEditorViewTests`, on the real views and the fake API:

- Open, change the template, rename: the names sent are the names shown. Then the toast, and Undo.
- The button is off before the answer, after a new key, and after a check that fails. A late answer for old names changes
  nothing.
- A file with an empty tag, a taken name, a reserved name, one too long; `/`; two files with one name; every tag empty.
- A recent template and a ready-made one from the menu go in the open pane's template.
- Typed values stay after a rename. Then Save sends them.
- A rename that fails shows why, and the list stays. "1 file not renamed" has its reason and no "Save in Coral".
- Esc while a rename runs, nothing typed, and then it fails: the progress toast goes and a toast has the reason. The same for
  a tag save.
- Esc while a rename runs, with typed values: the question comes. Keep editing has the values, also when the rename ended
  behind the question, with and without a file not renamed. Discard closes the editor, and the toast of the rename still comes.
- A rename that fails behind the question: the toast has the reason, and so has the editor after Keep editing.
- Undo over the open editor: the list shows the old names again.
- Fill from filename and Tag to filename close each other. Enter renames. Esc works after Back.
- The names a file has on disk differ from the ones the editor read: the list shows the ones on disk.

`CoralApi`: the path and the body of both calls.

`Coral.Desktop.EmbeddedTests`: rename an album on real files with the built-in server. The names on disk, in the answer and
in the list are the same. Undo gives the old names back.

I run these and `CoverViewTests` (it uses the same toast and dialog). The pull request's checks run the rest. Then by hand:
the headless app on a writable copy of a few real albums, next to the web app.

On this branch the 10 tests of `TagEditorViewTests` and the 20 of `CoverViewTests` pass. One helper there now looks only at
visible fields, as there are two "Template" fields.

## Open questions

None that stop the work. I assumed:

- An error shows in the editor while it is on screen, where every other error of this dialog is.
- The list has no limit on its files, as the track table has none.

## Size

About 340 lines of app code: 150 for the screen (written, on this branch) and 190 more.
