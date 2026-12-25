# Covers can be added, replaced and removed in the web app

## In the app now

I ran main's web app on a copy of the test library (34 albums, 9 without a cover), signed in as an admin.

- A click on the cover does nothing, on the album page and in Edit tags. No menu has a way to change a cover.
- "The Private Press" shows no cover, and a `cover.jpg` lies in its folder. Coral has no way to pick it.
- Almost every album here has a `cover.jpg` next to its files. The scan prefers that image to the pictures in the
  files, and keeps a cover an album already has. So a picture written only into the files would not show.
- An album without album tags is grouped by the pictures in its files (`LooseFiles`). Changing those can split it.

## Goal

An admin clicks the cover, picks, drops or pastes a picture (or removes the cover), chooses where it goes, and sees it
at once. Undo puts everything back. Everyone else can look at the cover, large.

## The design

Taken over from `design/tag-editor-cover`. I changed four things after using it:

1. **The cover belongs to the album.** From the tag editor the dialog has the album's title. When fewer tracks than the
   whole album are open, it says "This cover is for all 13 tracks."
2. Tracks from several albums (a playlist, picked rows): the small cover in the editor is a picture only, with no click.
   One click could else change the covers of many albums.
3. "This file is not a picture." shows in the dialog. As a toast it was behind the dialog, where nobody could read it.
4. The dialog is 16px narrower, so it fits a window 800px tall without scrolling.

`folderOffered` and `saveCover` in `tagEditing.ts` are still fake, and now take the album's id.

### Copy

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
| — | Saved the cover. |
| — | Coral could not save the cover. |
| — | Coral could not open the cover. |
| — | This picture is too large. (over 15 MB) |
| — | This file has no album name. (a file not saved, with "Save in Coral") |
| — | Cover, New cover, Replace the cover, Add a cover, Cover of … (screen readers) |

Files that can't be written use the "1 file not saved" dialog and its reasons as they are.

## What changes on the server

**API** (admins)

- `GET /api/albums/{id}/cover`: whether Folder is offered.
- `PUT /api/albums/{id}/cover`: the picture and where it goes. `DELETE`: removes it.
- Both answer with the tag editor's `TagsSaveResultDto`, which gets the save's id (its folder name in the undo store).
- "Save in Coral" on files that failed sends their track ids and that save id, and joins the first save (see below).
- Undo is the existing `POST /api/tracks/tags/undo`. A cover save is the user's last save, like a tag save.
- The server always takes every track of the album.

**The picture.** Coral decodes it whole before anything is written. JPEG and PNG are kept byte for byte. Other types
become a JPEG, because many players read only those two. The limit is 15 MB, since a FLAC picture block holds 16 MB.

**Files.** `TagChanges` gets a cover: new, removed or untouched. `FlacFile`, `Mp3File` and `OggFile` write it.

- It takes the place of the front cover (or of a picture of type "other", when there is no front cover). Back covers,
  booklets and every other picture stay byte for byte.
- It goes through `SwapIn`: old tag kept, step written down, copy, check, one rename. The copy's check then also proves
  the new picture is there, every other picture is as before, and all text tags and other apps' data are the same.
- A file that is playing or in use waits, as a tag does.

**Folder.** Offered when the album has album tags, all its tracks are in one album folder (CD1 and CD2 count as one), no
other album has a file there, and it is not the music folder itself.

- The picture becomes `cover.jpg` or `cover.png`. An old `cover.*` leaves its place; every other image stays.
- `TagStep` gets a second kind: an image file that is made, replaced or removed. The old image's bytes go into the undo
  store before anything else, and the step is written down before it is made. Undo and the recovery at start use the
  same proof as for music files: an image changed since is left as it is.

**Only Coral.** A `TagOverride` row per track with the key `_cover` (names with "_" are kept for Coral). Its value is the id
of the album it was chosen for and the picture's hash, with an empty hash for "removed". The picture is in a `Covers`
folder in the data folder. So it survives rescans, and Undo works as it does for tags. The row never shows as a tag in the
editor. No database migration.

**The scan** (`PickArtwork`) asks for `_cover` rows first. It looks at all tracks of the album in the database, also when it
reads one file. After a save to Files or Folder, Coral also keeps rows on the saved tracks when the scan would show
something else: a folder image wins over the files, some files were not saved, or a removed cover would give way to another
picture. This is what keeps a half-saved album at one cover.

**When a row decides for an album:**

1. A row chosen for this album decides, also when a new file without a row joins the album.
2. With no such row, rows decide only when every track of the album has one, all with the same picture (or all
   "removed"). That is an album that got a new id because its tags changed, or a track moved to an album of its own. The
   scan then writes the new album's id into those rows, so rule 1 holds from there.
3. Any other row is ignored, and the album's cover is picked as if the row were not there. So a track moved into another
   album never gives that album its cover and never takes its cover away. The row stays, so the cover is back when the
   move is undone.

A cover save also replaces or removes rows chosen for this album on tracks that have left it, with their old values kept
for Undo. Else such a track could bring an old cover back when it returns.

**"Save in Coral" joins the first save.** `TagUndoStore.Begin` deletes the save before it, with its kept tags and images. So
this follow-up does not call it. When the user's last save has the id sent, is finished and was not undone:

- The rows as they were are added to that save's record, and the old shown cover if the save has not kept it yet. The
  record is written down before the database changes.
- The record stays finished, and the rows and the artwork change in one database transaction. A stop in between leaves the
  12 saved files saved, and Undo still works.
- Each further click in the dialog joins the same save. Undo in the toast then takes back everything: the 12 files, the
  folder image and the Coral rows.
- When the user has made another save or pressed Undo in the meantime, the follow-up is a save of its own.

**The shown cover.** The save makes the album's new artwork itself, with `ArtworkService`, in the scan worker's queue. The
old cover's file goes into the undo store first, since its source may be gone.

**Albums without album tags.** Their pictures decide the grouping, so Files answers "This file has no album name." for
each file, with "Save in Coral". Coral's row never takes part in the grouping. These albums never split by a cover.

## Files

- `src/lib/Coral.Services/Tagging`: `TagModel`, `FlacFile`, `Mp3File`, `OggFile`, `VorbisComments`, `TagWriter`, `TagSteps`,
  `TagUndoStore`, `TagEditService.Steps`, `TagKeys`, `AtlOverrides` (skips the row); new `TagEditService.Cover.cs`, `CoverStore.cs`
- `src/lib/Coral.Services`: `Indexer/IndexerService.cs` (`PickArtwork`), `ArtworkService.cs`
- `src/lib/Coral.Dto/Models/TagEditorDtos.cs`; new `src/server/Coral.Api/Controllers/AlbumCoverController.cs`
- Generated: `openapi.json`, `schema.d.ts`, Desktop's `Models.g.cs`
- `src/clients/Coral.Web`: `CoverEditor.tsx`, `TagEditor.tsx`, `Album.tsx` (only admins get the drop outline), `tagEditing.ts`,
  `menus.tsx`, `state/tagEditor.ts`, `index.css`
- `docs/design/web/README.md` (Tag editor: the cover) and `docs/plans/tag-editor.md`

## Tests

Server, on real files in every written format (FLAC, MP3 with ID3v2.2, 2.3, 2.4 and no tag, Ogg Vorbis, Opus):

- Add, replace and remove: the audio's bytes, all text tags, Serato's data and the back cover are the same after it.
- Undo gives back the same file, byte for byte in its tag.
- Files, with a `cover.jpg` in the folder: the new cover shows, and still shows after a full rescan.
- Folder: replaces `cover.jpg`, Undo brings back the same bytes. An image changed since stays. Folder is refused for a
  shared folder.
- Only Coral: no file changes; the cover survives a rescan, an album rename, and a new file in the album after that.
- One track of an album with a Coral cover moves into another album by its album tag: the other album keeps its cover, also
  when the row says "removed", and also when the first album had only that track. Undo of the move brings the cover back.
- 12 of 13 files saved, then "Save in Coral" for the last: Undo gives back the 12 old tags with their pictures, the old
  `cover.jpg` for a Folder save, the old shown cover, and no Coral row is left. The same with two clicks for two files.
- One read-only file among many: it is listed, the album stays one album with the new cover, also after that file is
  scanned again.
- An album without album tags: Files changes nothing, Only Coral keeps it one album.
- A playing file: the cover shows at once and is written when it is free.
- A save cut off once, after the image step: the next start puts it back. No kill at every step.
- A text file, a cut-off picture and one that is too large change nothing. A user who is not an admin gets 403.

Web (Playwright, phone and desktop): click, pick and save; drop; paste; remove; Undo in the toast; one track open says
"all 13 tracks" and keeps what was typed; a user who is not an admin only sees the cover; the not-saved dialog.

Then by hand on a writable copy of a few real albums, with `.kiruna/scratch-api.sh`, in Chromium and Firefox.

## Open questions

None that stop the work. I assumed:

- Save to starts at Files for a cover and does not change the tag editor's remembered choice.
- A cover save replaces the last tag save as the one Undo takes back, as each new tag save does. Only "Save in Coral" after
  a cover save joins the save before it.
- M4A, WAV and AIFF can't hold the new cover yet, as with tags. They offer "Save in Coral".

## Next tasks

- The same in Coral.Desktop.
- "Save in Coral" after a tag save joins that save too. Today it replaces it, so Undo no longer reaches the saved files.

## Size

About 1,020 lines of app code: 215 for the web screens (written, on this branch), 45 more in the web app, and 760 on the server.
Generated files are not counted.
