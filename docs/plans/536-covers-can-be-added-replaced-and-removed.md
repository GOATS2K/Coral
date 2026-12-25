# Covers can be added, replaced and removed in the desktop app

## In the app now

I ran main's desktop app headless (1440×900, dark and light) on the `coral` server's real music, signed in as an admin.

- A click on the cover of "Somewhere Between The Light" does nothing on the album page. The cover in Edit tags is a picture only.
- No menu has a way to change a cover.
- I ran #535's web app on its own server next to it, with the same album and the same new picture, to copy its screen.

## Goal

The same as on the web: a click on the cover, on the album page or in the tag editor, shows it large. Admins replace or
remove it, choose where it goes, and can undo. Everyone else can look.

## What comes from #535

Merged into main as `e3c6bbcc` (PR #405). The build uses:

- `GET /api/albums/{id}/cover` (whether Folder is offered) and `PUT /api/albums/{id}/cover` (a form: `SaveTo`, `Picture`,
  `TrackIds`, `SaveId`). Undo is the tag editor's `POST /api/tracks/tags/undo`.
- `AlbumCoverDto`, `CoverTarget` and `TagsSaveResultDto.SaveId`, already in its `Models.g.cs`.
- Its words, sizes and rules. No server change here.

## The design

`CoverView`, `CoverDialog`, and the covers of the album page and the tag editor as buttons. The sizes are the web's: the
picture up to 712 square, the dialog in the middle of the window.

Different from the web:

1. **From the tag editor, the cover takes the editor's place.** Close, Cancel and Save bring the editor back with what was
   typed. The desktop app shows one dialog at a time, and "Discard your changes?" works the same way.
2. **In a low window** (640 tall) the picture gets smaller and the dialog stays 600 wide, so Save to and the buttons fit.
3. **While a save runs** the dialog stays open. Everything in it is greyed, "Save cover" shows the spinner of Coral's other
   dialogs, and Esc and Cancel do nothing until the answer. So it always ends in one of two states: saved with its toast,
   or open with the reason.
4. On Windows, Save cover comes before Cancel, as in every Coral dialog there.

### Copy

All lines are #535's. "This picture is too large." and "This file is not a picture." are checked in the app too.

| Before | After |
|---|---|
| — | Replace |
| — | Add cover |
| — | Remove |
| — | Undo |
| — | Drop it here |
| — | Save cover |
| — | Save to: Files · Folder · Only Coral |
| — | 1000 × 1000 · 276 KB |
| — | The cover will be removed. |
| — | This cover is for all 13 tracks. |
| — | This file is not a picture. |
| — | This picture is too large. |
| — | Saved the cover. |
| — | Coral could not save the cover. |
| — | Coral could not open the cover. |
| — | Cover, New cover, Replace the cover, Add a cover, Cover of … (screen readers) |
| — | Choose a picture (the title of the system's file picker) |
| — | Pictures (the file type in that window) |

## What changes

**Opening.**

- The album page opens the dialog from the album it has. The tag editor reads the album first. It gets the album's id only
  when all its tracks are from one album. With several albums its cover stays a plain picture, with no button.
- An album that can't be read opens the dialog with the editor's cover, "Coral could not open the cover." and no Replace or
  Remove.
- An admin gets the buttons only while online, as with Edit tags. The dialog opens at once and asks for Folder meanwhile.
  When that fails, Folder is not offered and the failure is logged.

**A new picture.**

- **Picker:** the system's window for one file (`OpenFilePickerAsync`, image files). Cancel changes nothing. When the
  window itself fails, the dialog says "Something went wrong."
- **Drop:** on the album page's cover, or anywhere in the window while the dialog is open. The first picture among the files
  is taken, else the first file. Only admins see the ring.
- **Paste:** Ctrl+V (⌘V) in the dialog, as on the web: a copied file, or a copied picture, which is sent as PNG. On macOS the
  menu bar takes ⌘V first, so its Edit › Paste does it.
- The file is read and decoded off the window's thread. Over 15 MB: "This picture is too large." Not decodable: "This file is
  not a picture." A cut-off JPEG in the test library shows in a browser, and Skia refuses it, so the desktop app says so at
  once. What Skia lets through, the server still checks at Save.
- The file's own bytes are sent. The decoded picture is for the screen.

**Saving.**

- `CoralApi` gets `AlbumCover` and `SaveAlbumCover`. The form is made anew for each try, because a 401 sends it again.
  A cover save, "Save in Coral" and Undo may take 10 minutes, other calls 15 seconds: the server finishes a save the app
  stopped waiting for. A server that can't be reached still fails after 15 seconds.
- An error shows in the dialog, which stays open with the picked picture.
- With a change the focus is on Save cover, also after a click under Save to, so Enter saves.
- Then: the toast "Saved the cover." with Undo, the open page again, and "1 file not saved" for files that failed. Its
  "Save in Coral" sends those track ids and the save's id. An error shows on the file's line, as today. An image in a
  read-only folder comes with its reason and the empty track id, which is sent back as it is.
- From the tag editor, "1 file not saved" also goes back to the editor.
- A tag save that ends while a cover is open leaves the cover and a picked picture as they are. Its "1 file not saved" waits
  behind the cover and shows when that closes. The editor is done, so closing the cover does not go back to it.

**The new cover shows everywhere.** The desktop app loads most covers by album id
(`api/Artwork?albumId=…`) and keeps them in memory by that address, also "no cover". So a new cover would show only after a
restart.

- `ShellViewModel.AlbumArt` adds a version to the address of an album whose cover changed. The server ignores it.
- The version goes up after a save, a "Save in Coral" and an Undo. It also goes up when an album page loads and finds
  another artwork address than before, so a cover changed in the web app shows there too.
- The open page, the player bar, Now playing, the queue, the colours, the system's media controls and the tag editor's
  small cover read the address again. Other pages do when they show again.

**Tags typed under the cover.** A cover save, or its Undo, writes the files the editor has read. A tag save to Files reads
them again first. A file whose tags are the same as the editor's gets the fresh stamp. A file another app changed keeps the
old one, and the server refuses it. Same rule as the web's `withFreshStamps`.

**No click without a message.** Clicks go through `Shell.Guarded`. What fails in the dialog is logged with the whole exception
and shown in the dialog. No locks: all state is on the window's thread.

## Files

- New: `ViewModels/CoverDialog.cs`, `Views/CoverView.axaml(.cs)`, `Views/PictureInput.cs` (picker, drop, paste)
- `Api/CoralApi.cs`: the two calls
- `ViewModels/TagEditor.cs` (the album's id, fresh stamps, the toast's words), `Menus.cs` and `Dialogs.cs` (closing goes back
  to the dialog under it), `Pages.cs` and `ShellViewModel.cs` (the cover's version), `Playback/MediaSession.cs` and
  `App.axaml.cs` (the media controls), `Views/MacMenu.cs` (Paste)
- `Views/AlbumView.axaml(.cs)`, `TagEditorView.axaml(.cs)`, `ModalLayer.axaml(.cs)` (Enter saves, focus), `Styles.axaml` (the drop
  ring), `Controls/Cover.cs` (`Whole`: a cover that is not square shows whole)
- `docs/design/web/README.md`: "The cover (web)" becomes both apps, with the differences above as "Desktop:" lines

## Tests

`tests/clients/Coral.Desktop.Tests`, new `CoverViewTests` on the real views and the fake API:

- A click on the album page's cover opens it. Pick, save: the call's target and bytes, the toast, Undo.
- Drop on the album page's cover, drop in the dialog and paste, with the headless window's own drop. Cancel in the picker keeps the picture picked before.
- Remove sends no picture. Folder shows only when offered. The next time it starts at Files.
- A text file, a cut-off JPEG, a file over 15 MB, a file that can't be read, and a picker that throws: each says why.
- A save that fails says so in the dialog. While it runs, Esc, Cancel and another picture change nothing.
- A tag save that ends behind the cover, with a file not saved: the picked picture stays, and the file's dialog comes after it.
- One file not saved: "Save in Coral" sends its id and the save's id. Its error is on its line.
- From the tag editor: "all 13 tracks", Esc goes back with what was typed, the small cover is new after a save, an album that
  can't be read. Tracks of several albums: no button.
- A tag save after a cover save uses the fresh stamp, and the old one for a file changed elsewhere.
- Not an admin, and offline: only the picture. A picture dropped there does nothing and shows no ring.
- After a save and after Undo, each place asks for the cover again, also when the album had none.

`CoralApi` tests: the form's fields, and the same form again after a 401.

`tests/clients/Coral.Desktop.EmbeddedTests`: replace, remove and undo a cover on real files with the built-in server.

Existing tests of the changed code: `TagEditorViewTests`, `PickRowsViewTests`, album page, cover, zoom and Now playing tests.
The whole suite runs in the pull request's checks. Then by hand on a writable copy of a few real albums.

## Open questions

None that stop the work. I assumed:

- **Linux has no drop.** Avalonia 11.3.23 takes no files dropped from other apps on X11 (I read its source: `Avalonia.X11` has no
  drop code). Replace and paste work there. macOS and Windows have the drop. I can't try either one in this box, so the
  drop needs a check by hand there.
- Paste is part of "the same", though the task names only the picker and the drop.

## Next tasks

- Drop on Linux, when Avalonia offers it.

## Size

About 540 lines of app code: 240 for the screens and 300 for the picker, drop, paste, save, the
cover's version and the fresh stamps.
