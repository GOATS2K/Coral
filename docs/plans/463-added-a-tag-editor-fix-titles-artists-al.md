# 463: Tag editor in Coral

## Goal

Admins fix tags, file names and covers in Coral.Web and Coral.Desktop, without Mp3tag or foobar2000. The editor is
built around the user's three most common jobs:

1. **Tags**: add, change and remove any tag, also ones Coral has no field for.
2. **Tag to filename**: rename the selected files after a template (and move them, when the template has a folder).
3. **Filename to tag**: read tags out of the file names with a template.

Plus the album **cover** (add, replace, remove) and **Undo** for the last save. Every change goes either **into the
files** or **only into Coral** (the database). The user picks; Coral remembers the pick.

Never: damage a file, lose a tag (also other apps' data), overwrite another file, leave the music folder, or lose a
track's plays, favourites, playlists and analysis. No tune titles, paths or templates of a real library go into the
repo, the pull request or screenshots: examples in code, tests and docs are made up.

## The design is the code

The user approved the finished design: branch `design/tag-editor` (b65231e7), merged into this branch. Its code is the
design. The build keeps its look and behaviour and replaces only what is fake:
- `editTagsItem` in `src/lib/menus.tsx` reads `/api/design/tags`, a server that only existed for the design. It is
  replaced by the real API below (the one lint error, in that function, goes with it).
- `src/ui/tagPattern.ts` and `src/ui/tagCleanup.ts` show the rules. The server engine does the real work, and the web
  asks it (previews are server calls), so Web and Desktop get the same results.
- Coral.Desktop gets the same dialog with native Avalonia controls: same tabs, names and rules. No new design. As
  built: the cover comes from the system file picker (dropping or pasting a picture onto the dialog is web only for
  now), and an error of a save shows inside the dialog, as Desktop's other dialogs do.

Two answers the coordinating agent gave first, now settled by the user (the pull request says so):
- **Undo is in the notice after a save**, for the last save, kept for 7 days or 2 GB. The editor has no undo control.
- **Values kept only in Coral have no mark yet.** The user wants one later (a task of its own).

### The dialog

- Opened by "Edit tags" (admins) in the track menu, the album menu (card and page ···), the playlist header's ···, and
  the menu of picked rows. A click on the album page's cover opens the cover alone (see "Cover").
- Head: "Edit tags" over the title (album name, track title or "4 tracks"), then the artist and the file count
  ("Artist · 13 files"), and the cover at the right. A click on the cover opens the Cover tab. A picture dropped or
  pasted anywhere on the dialog becomes the new cover.
- Tabs: **Tags · Tag to filename · Filename to tag · Cover**. The dialog keeps the size the Tags tab needs, so the
  buttons never move between tabs.
- Buttons: "Save to" (Files · Only Coral; on Cover also Folder) at the left, then Cancel and the tab's button: "Save",
  "Rename 13 files" ("Rename" when nothing would change) or "Save cover". **The button is on only when something would
  change.**
- **Typed values are never lost without a question.** They stay when the tab changes. Esc closes an open menu (the
  templates) first. Esc, Cancel or a click outside with changes asks "Discard your changes?" with "Keep editing" and
  "Discard", in the app's own question dialog; Keep editing goes back to the editor as it was. A save on one tab
  keeps what another tab holds (typed tags, a picked cover): the editor stays open with the files read again, on the
  tab that still has changes.
- **A save that takes a moment says how far it is**: "Saving · 38 of 200" (renames: "Renaming · 3 of 13") with a bar,
  in place of Save to. Closing the editor doesn't stop it: the progress moves to a notice, until the saved notice.
- **After a changed album, artist or year the app goes to the new album**: the save answers with the albums it
  emptied and where their tracks went (`albumMoves`); an old album id leads there (AlbumRedirects).

### Tags

- **Every tag a scan stores has its place, also when empty**: album, album artist, year, genre, label, catalogue
  number, track number, total tracks, disc number, total discs, UPC, compilation (a check box, half ticked when the
  files differ) and comment. Per track: title, artist, key, BPM and ISRC. One file: these are fields too. Several
  files: a table of tracks (#, Title, Artist, Key, BPM, ISRC) under the shared fields.
- Fields that differ between the files read "Different values". A field the user didn't change is kept as it is in
  every file: Save sends only the changed tags.
- **A field stored several times or under two names** (two ARTIST lines, TPUB and TXXX:LABEL) shows all its values
  joined with "; " and says how many ("2 values" after its name). It is kept as stored unless the user edits it.
- A changed field gets a light edge, never red.
- **Year shows and saves the whole tag** (the user's rule). "2021-05-14" stays that, is never cut to 2021, and can be
  typed that way; the field takes any text and Save writes it as typed. Several files with "2025" and "2025-12-12" read
  "Different values", and each keeps its own unless the user types one. Coral's album year (`ReleaseYear`) is still
  the four digits, read from the whole tag as the scan does today.
- **Other tags** holds every other tag, each with room for its value (short ones first, then long text such as lyrics
  in a field of several lines), and "Add tag" (Name, Value).
- **Data of other apps** (Serato's cue points, beat grid and the like) is recognised by its content, not its name: one
  line each, at the bottom, read-only ("Data of another app, for example Serato"). A save keeps it byte for byte.
- Next to the artist, small pills show the guests and remixers Coral finds in the artist and the title ("Guest …",
  "Remixer …"), live while typing. The server makes them with the indexer's own `ArtistCredits.Parse` and the admin's
  never-split names, so they show what Save gives.

### Tag to filename

- A template with `{tags}`. A tag **outside brackets** that is empty in a file means **that file keeps its name**; its
  row says which tags are empty ("Album artist, album & track are empty"). When no file has them, one line under the
  template says so: "… are empty. Fill in the tag first, or change the template."
- **Brackets with only empty tags go**, with the space before them; a tag in brackets may be missing.
- **No "/" in the template: no file moves.** With a "/", the files move to that folder, inside the music folder,
  with the cover image when the whole album moves ("The files move to this folder, with the cover image.").
- **A blank name, or the same name twice in a folder, is refused** ("The template gives no file name.", "Some files
  would get the same name."). The server checks this too, also against files already in the folder.
- Every file's new name before anything changes, folders grouped: the new name, then "Now …", "Same name" or "Keeps
  its name". **No list of warnings.** Characters a file name cannot have become "-" (also tabs and other control characters).
- "Other apps, such as Rekordbox, lose renamed files." when something would be renamed.

### Filename to tag

- A template reads the tags out of each name. Before it reads, **find and replace** runs (plain text, any casing, in
  order, as many rows as needed), then the **casing** of the values: As is, Title Case, Sentence case, lower, UPPER.
  Title Case and Sentence case keep VIP, DJ, dBridge, x, feat. and v1. Codes (catalogue number, ISRC, UPC, key) keep
  their casing.
- A table shows each file's values. A name the template doesn't read says "No match", and the note says "Template
  cannot be applied to 5 files, they do not match".
- **A year read from a name never cuts a full date**: when `{year}` reads 2021 and the file's tag is "2021-05-14", the
  tag stays as it is (no change for that file). A name with a whole date gives the whole date. The table's Year column
  is wide enough for "2021-05-14".

### Templates

- Curly braces: `{title}`, `{artist}`, `{album}`, `{albumartist}`, `{year}`, `{track}`, `{disc}`, any other tag by
  name, `{format}` (the file type in capitals). **`{year}` gives the four digits, also from a full date**
  ("2021-05-14" gives 2021); `{date}` gives the whole tag. `{track}` has two digits; `{track:3}`, `{title:upper}`, `{title:lower}`
  and `{title:caps}` change that. `/` starts a folder (`\` is read as `/` on every OS). `{{` and `}}` write a brace.
  Errors under the template: "Coral does not know {title:foo}.", "A { has no }.", "A } has no {.", "A {} has no tag
  name."
- **Only the plain ones in the design code come with Coral**: "Number, artist, title", "Artist and title", "Number and
  title", "Album folder, numbered". **"Recent" is the user's own and starts empty**; the server keeps the last 10 per
  user and per kind. The editor opens with the first template every file has the tags for (Tag to filename), or the
  one that reads the most names (Filename to tag).

### Cover

- Drop, paste or pick a picture, in the editor's Cover tab or by a click on the album page's cover (the cover opens
  large; admins can replace it there, others only see it). Replace and Remove under the picture; once picked, its size
  and an Undo for the pick. Anything that isn't a picture: "This file is not a picture."
- **Save to: Files, Folder or Only Coral.** **Folder shows when the folder holds one album**, also when it has no
  picture yet, and is left out for loose files in a mixed folder. (The design code always shows it: the build adds the
  rule.)

### Not saved

- **A file in use counts as saved and is written later, without a message** (see "Files in use").
- The dialog "1 file not saved" opens only for files that can't be saved (read-only, a format left out, a drive that
  is gone): each with its reason and "Save in Coral", then "Done".

## Picking rows

Mouse layouts only (web ≥ 768 and Desktop), as on Finder and Explorer. The design code has the picked-row style and
the pick's menu (`selectedTracksAtom`, `selectionMenu`); the build wires the clicks.
- **Ctrl-click** (⌘-click on macOS) adds or removes a row; **Shift-click** picks the range from the last picked row.
  Ctrl/⌘+Space on a focused row does the same. Esc clears the pick.
- **Ctrl/⌘-click and Shift-click only pick, they never play.** A plain click does what it does today and clears the
  pick (on `clickToPlay` lists such as #466's Tracks page it also plays, as now).
- **Shift ranges on paged lists** (#466's Tracks page) keep the range as positions in the current sort and filter.
  Rows not loaded yet count: the menu header shows the full count, and the action asks `GET /api/tracks/ids` (same
  sort and filter parameters as #466's `/api/tracks/page`, plus `offset` and `count`) for the ids. A change of sort
  or filter clears the pick.
- **Play next and Add to queue take at most 500 tracks**, the first 500 of the pick in the list's order, so the queue
  stays at #466's 501 tracks or fewer and the Play on hub never gets a huge queue. The ids call asks for `count` 500
  for these two, never more. A bigger pick says so in the toast: "Added the first 500 tracks." in place of "Playing
  next" or "Added to queue", with Undo as today. Add to playlist and Edit tags take the whole pick (the server adds
  them in one call; Edit tags saves per file).
- Right-click on a picked row opens the pick's menu: a "4 tracks" header, Play next, Add to queue, Add to playlist ›,
  then Edit tags (admins). Right-click outside the pick clears it and opens that row's menu.
- Narrow (< 768) has no multi-select; a playlist is the way to edit tracks from several albums there.

## "feat." always means a guest

Today only `(feat. X)`, `(ft. X)` and `(featuring X)` in the title make a guest, and `A feat. B` in the artist tag
makes both main. After this task (`ArtistCredits`, `RegexPatterns.FeaturingArtistParsing`):
- Title: `(feat. X)`, `[feat. X]`, and `feat. X` without brackets (also `ft.` and `featuring`). `Song feat. X (Y Remix)`
  gives guest X and remixer Y. Brackets inside a guest's name stay.
- Artist tag: `A feat. B` makes A main and B a guest; `A & B feat. C` makes A and B main, C a guest.
- Never-split names stay whole. Words that only contain "feat" or "ft" ("Defeated", "Left", "Swift") are left alone:
  a bare form needs a space before it and the dot, or the whole word "featuring".
- Tests in ArtistCreditsTests for each case, with made-up names.

**Tracks already in a library**: a data migration (`DataMigrations/ReadFeaturedArtists`, once, at the first start
after the update, before any scan) parses every track again from its stored `ArtistTag` and `Title` (no file is read),
updates its artist links, refreshes album credits and removes artists left with nothing. It is idempotent. **Albums
don't split or join**: grouping never uses track credits. Counted on the test library with the built migration: **1 track changes, on 1 album; 34 albums before and
after**, so none split or join; no artist is removed. Artists that only guest credits are left with stay, and **an
artist that is someone's favourite is never removed**, also when no credit is left.

## Where a change goes: files or only Coral

- **First time: Files**, so a fixed tag reaches every app that reads the files. The pick is kept per user on the
  server, so Web and Desktop share it. Tag to filename always changes files.
- **Only in Coral** survives every rescan, also when the file's other tags change later. Coral keeps the file's own
  value next to it (TagOverride.FileValue), so it can be taken back or written later. The editor shows no mark on it
  yet; the user wants one later.
- **Albums are grouped by the values Coral shows**: the indexer applies Coral-only values before it groups. Built on
  #455: Coral-only album, album artist and year go into the track's `Own…` fields, so the join step and any split-back
  group by what Coral shows. A Coral-only year keeps the whole text the user typed in TagOverride; the album groups by
  its four digits, as for a file's date.
- A file Coral can't write is offered "Save in Coral" in the not-saved dialog, never moved there without asking.

## Files in use

A file that is playing (or held open by another app, on Windows) counts as saved and is **written later without a
message**: the toast reads "Saved 13 files." The change shows in Coral at once. **The write starts as soon as the
file is free**: PlaybackSessions raises an event when a device's track stops or changes, and that event puts a job on
TagWriteWorker's channel at once for the waiting files of the track that was playing (the write still checks that no
other device plays it). A timed check every 5 minutes, and one at startup, are only a fallback, for a file another
app holds open on Windows, which Coral can't be told about. **Waiting writes are kept in the database** as Coral-only
rows marked "write pending" (`TagOverride.WritePending`, with the file's value when the user saved), and waiting
renames in `PendingRenames`: they survive a restart, and the scan shows them at once as it shows any Coral-only value.
"Playing" is the current track (or interlude) of any device in a Play on session, playing or paused: PlaybackCoordinator,
the one owner of those sessions, swaps in the set of open tracks after each change (`PlayingTracks`) and raises
`Freed` for the ones that left it. **Two saves for one file while its write waits** merge per tag, the last value
wins, and each save keeps its own undo step. A cover for a file that waits goes into the undo folder and is written
the same way. **A rename of a file that is playing** waits on Windows and counts as renamed; on Linux and macOS it
is renamed at once, as playback goes on there (the stream reads the track by id, so from the new path).

**A file that changed while its write waits is still written, never skipped.** A waiting write keeps only the tags the
user changed, each with the value the file had when the user saved (its old value) and the new value. When the write
runs, Coral reads the file again (`AtlFile.Read`) and writes only those tags; every other tag keeps the file's new
values. For each of the user's tags: if the file still has the old value, the user's value is written; **if another
app changed that very tag in the meantime, the file's value wins** for that tag, it is not written, and Coral shows
the file's value from then on (the Coral-side waiting value is dropped). No message to the user; one log line per file
names the tags where the file's value won. The safe write (copy, write, verify, swap) is the same.

## Formats

The first version **writes** FLAC, MP3 (ID3v2.2, 2.3 and 2.4, each kept as found, and an ID3v1 tag at the end) and
Ogg Vorbis and Opus. **Left out** (they get "Save in Coral"): **M4A (AAC and ALAC)**, wav, aif/aiff, wma, ape, wv,
dsf, dff, mp2 and raw .alac. Also left out: an ID3 tag that is unsynchronised, has an extended header or a footer, a
frame Coral would change that is compressed or encrypted, a FLAC file with two comment blocks, and an Ogg file with
more than one stream.

**Why Coral writes these itself and not with ATL** (found in the build): a title-only save through ATL 7.22 turned
an ID3v2.2 or 2.3 tag into 2.4, dropped Serato's GEOB frames from a 2.2 file, cut binary PRIV frames at their first
zero byte, split the composer, doubled the comment, turned RVAD into RVA2, wrote "2021-05" back as "2021-05-01",
and moved M4A's Serato atoms to another name space. Tried again with the user's settings (`DefaultTagsWhenNoMetadata =
[RECOMMENDED]`, `FileBufferSize = 8192`) and `ID3v2_tagSubVersion` set to the file's version: Serato's GEOB frames
then stay, but a 2.2 file still becomes 2.4 and loses iTunNORM and iTunSMPB (gapless playback), a 2.3 file's PRIV
frames are still cut and its comment doubled, and M4A's Serato atoms still move. So `Tagging/` has its own small writers that work on the file's
own blocks and frames: a frame, block or comment line nobody changed is copied byte for byte, and only the changed
ones are written new. ATL still reads every file for the scan, and the check below reads the copy with ATL too.
M4A needs a writer of its own for atoms and their offsets: a later task. Until then the reason for an M4A, WAV or AIFF file is "M4A files
can only be saved in Coral." (WAV, AIFF), with "Save in Coral"; other types left out say "Coral cannot write this type
of file."

## Safe writing (TagWriter)

Unchanged from the approved plan. For each file, alone, so one failure never stops the others:

1. **Checks**: playing (written later, see above), read-only, drive gone, a format left out, changed since the editor
   read it.
2. **Copy** it to `.coral-<random>.coral-tmp` in the same folder (a short name, so a file with the longest name a name may have still gets its copy) (one rename to swap; the scanner and watcher skip
   it). The copy's name goes into a journal in the data folder (`tag-journal/`) first, so a copy a power cut left is
   removed at the next start. Every ATL read goes through #470's `AtlFile.Read`, never `new ATL.Track(path)`.
3. **Write** only the changed tags to the copy, with Coral's own writer for the format (see "Formats"). Every other
   tag, picture and other apps' data stays as read; the audio is copied byte for byte.
4. **Verify**: the format's reader reads the copy again; the changed tags have their new values; every other tag,
   picture and app-data value is byte for byte as before; the audio bytes are equal; `AtlFile.Read` reads the copy as
   the same audio with the same duration and the new title. Nothing is decoded: the byte compare of the audio region
   is the audio check (an ffmpeg hash of both files was 55% of a save's time and is left out; the tests still use it
   to check the writers). Any difference: delete the copy, leave the original, report "The check failed. The
   file is not changed."
5. **Swap**: check the original is still unchanged, copy its permissions (the Unix mode; on Windows its attributes and
   access rules) and the date it was made (Windows and macOS; Linux can't set it), `File.Move(copy, original, overwrite: true)`. On Windows and macOS the copy starts as
   the system's own copy of the file (alternate data streams, extended attributes), and the new bytes then replace
   its data.
   Until this rename the original is never opened for writing.
6. **Show it at once**: a `Files` job re-indexes the changed files (see "Library at once").

Each file keeps its ID3v2 version and its tag types. One exception: an MP3 with only an ID3v1 tag gets an ID3v2.3
tag holding its values and the change (ID3v1 can't hold most of them), and the ID3v1 tag is updated too. New text in
2.2 and 2.3 is Latin-1 when it fits, else UTF-16; in 2.4 UTF-8. A full date in 2.2 and 2.3 is the year and TDAT;
any other date is written into TYER as typed.

## Renaming and moving

- The target stays inside the track's music folder (resolved full paths, no `..`, no links out). Name parts are
  trimmed, trailing dots dropped, under 255 bytes.
- Never overwrite: the server refuses a blank name, two files with one name, and a name a file already in the folder
  has (ignoring case on Windows and macOS).
- Names Windows keeps for devices (CON, PRN, AUX, NUL, COM1 to COM9, LPT1 to LPT9, with any extension) are refused
  on every system: "Windows cannot use CON as a name."
- The track keeps its id: the AudioFile path changes in the same step as the move, so plays, favourites, playlists and
  analysis stay. A folder Coral emptied is removed. The cover image moves when every audio file of the folder moves.
- The file watcher ignores paths Coral itself just changed (`OwnChanges`, for 2 minutes). Found in the build: without
  it, the watcher replayed a rename late (after its undo), pointed the tracks at files that were gone, and the next
  scan deleted them.
- **An album that moves takes its cover image along**; other files (cue, log, nfo) stay, and the old folder stays when
  anything is left in it. When a folder of a renamed file holds a .cue file, the dialog says "Coral does not change .cue
  files."

## Cover rules

- A picture over 50 megapixels is refused from its head, before it is decoded: "This picture is too large."
- Removing a big cover gives its space back when the room left would be over 1 MB (FLAC padding, the ID3 tag's room):
  the padding stays as it was found.
- **Built on #462 and #470**: "Files" writes the cover into every file of the album at once. When one file can't be
  written, the others are written only when the album can't split by it (every file has an album tag, so #462's
  loose-file rules don't apply); else nothing is written, and the not-saved dialog offers the whole cover as Only Coral. New pictures pass #470's `ArtworkImage` checks; the album's cover is
  then picked again by #470's `PickArtwork`.
- "Folder" writes `cover.jpg` (or replaces the folder's image) only when the folder holds one album.
- A cover saved **Only in Coral** carries a flag on its Artwork row; later scans' `PickArtwork` keeps it. If the album
  later splits or joins, it follows the album that keeps most of its tracks. Remove drops the flag.
- Remove with "Folder" moves the image to the undo store, never deletes it outright.

## One journal for every change (after QA of 04299b3)

The user's rule after three rounds of kills: **write down first, then do.** Every hole had one cause: some steps were
done first and written down after, and Undo was not a save of its own.

**How it works today.** A save writes an undo record (`TagUndoStore`) of loose lists: kept tags (`UndoFile`), moves
(`UndoMove`), folder images (`UndoImage`), each written down at its own moment, some before and some after the step.
`TagWriter` keeps a second journal of its own for its copy. Undo is three other code paths (`RestoreFile`,
`UndoMoves`, `UndoCover`) that change files without a journal and save the new paths at the end. `Recover` at start
knows only renames. A kill in an Undo, between moving an image and writing it down, or between a swap and its proof,
loses ids, an image or the file's Undo.

**What changes.**
1. **One operation record per save, Undo and Remove** (`TagOperation`, in `tag-undo/`, one per user). It holds an
   ordered list of steps of two kinds only:
   - **Swap**: a file gets new bytes. Its copy's name, the file's old size and time, the kept old tag and the audio's
     digest are written down before the copy is made; the copy's size, time and tag hash before the swap.
   - **Move**: a file goes to another name (a rename, an old cover into the store, a new cover from its copy into
     place). Written down before the move, with the file's size and time. A track's path in the database changes in
     the same step, right after its file, before the next file.
2. **One small interface does all disk and journal work** (`TagSteps`): write the journal, make a copy, swap, move,
   delete a copy, save the database. Nothing in the tag editor touches a file any other way.
3. **Undo is an operation like any other**: the done steps of the last save, reversed (a swap back to the kept tag, a
   move back), in the same folder, run by the same code. A step whose file is no longer what the save wrote is not
   run ("This file changed since."); it stays, so Undo can be tried again. When every step is back, the store folder
   goes. Remove (cover) is a save with Move steps.
4. **One recovery at start** for every unfinished operation, also an Undo. First each step is matched with the
   disk: a swap whose file has the copy's proof is done, else its copy is deleted (Coral's own, named in the journal
   before it was made); a move points the track at the end that holds the moved file (size and time), and with no
   proof, or both ends taken, leaves the track and both files; a new cover's copy that never moved is deleted. Then
   **a save that was cut off goes back, through its Undo, and an Undo that was cut off goes on**, so after every start
   each file is the old or the new version. Recovery only uses the same steps, so a kill during it is recovered the
   next time. A waiting write or rename runs as an operation of Coral's own (its cut-off goes back without touching
   the user's save) and joins the user's save once done, so the save's Undo takes it back.
5. **Nothing old is deleted** while the operation or its Undo may need it: old covers wait in the store folder until
   Undo is done, or the save is pruned (7 days, 2 GB).

**After QA of d3ad3e2: four causes, four rules.**
1. **One owner.** Two things changed the library at once: a scan listed the disk while a rename moved files, so moved
   files looked deleted. All of the tag editor's work (saves, renames, covers, Undo, waiting writes and the recovery)
   now runs as jobs in the scan worker's queue (`ScanType.Tagging`, `TagWriteQueue.Owner`), like #489's regroup. No
   scan and no file event ever runs beside it, and no lock is needed. Saves go there too, so the operation records have
   one owner; a save can wait behind a scan that is running. The start's recovery runs there before the first scan,
   and again before any scan while an operation is unfinished.
2. **Recovery while Coral runs.** Every operation runs in a guard. First the user's unfinished operation goes on or
   back, so nothing new starts on its files. A step that fails while Coral runs (the journal can't be written, a
   cover can't be saved, a file is locked) gets the same recovery at once: the operation goes back completely, or
   stays unfinished and is tried again before the next scan and every 5 minutes. The user sees which: "The change
   could not be saved." or "The last change is not done yet. Coral tries again." An unfinished operation is never
   overwritten or cleared, and nothing of it is deleted.
3. **"Not there" is not "finished".** A folder that is away (a drive, a NAS) stops the operation, and the recovery
   leaves it unfinished until the folder is back; a move never makes an away folder anew (a folder the operation
   removed itself is written down first). The journal is flushed to disk before the step it describes. A record that
   can't be read is kept, logged, and stops that user's saves and Undo ("Coral cannot read its record of the last
   change."); it never counts as empty.
4. **A cover only in Coral** goes through the same journal and steps: the old cover is written down before the database
   changes, and its Undo saves through the same step.

The step test makes every step of every operation (tag save, file cover, folder cover Save and Remove, cover only in
Coral, rename) and of its Undo stop, fail, break the journal, or lose its music folder, before and after the step. A
scan test asks for scans before, during and after a rename of 200 files and its Undo, 20 times.

**Smaller code? Not in lines.** The three Undo paths, `Recover`'s special cases, `TagWriter`'s own journal and the four
record types are gone (the edit service and its rename and cover parts went from 1,540 to 1,219 lines). The runner
and the step interface are 528 new lines, so the tag editor's code grew by about 220 lines (10 %). It is one way to
change a file in place of five, and the start now also takes a cut-off save back, which it did not do before.

**The test that ends this.** `TagSteps` counts the steps of an operation. A test stops it before and after every
single step, then starts again: tag save, file cover, folder cover (Save and Remove), rename, and the Undo of each, and
once more during the recovery. After each: every file is the old or the new version, byte for byte; ids, playlists and
plays are there; Undo works.

## Undo

**Undo puts back the exact old bytes, never values** (the user's decision after QA of cd2b87d). Before a file is
written, Coral keeps its whole old tag region, as stored, in the save's own folder in the data folder (`tag-undo/`),
with a SHA-256 of its audio: FLAC: every metadata block; MP3: the ID3v2 tag in front and the ID3v1 tag at the end
(Coral never changes what lies between, such as Lyrics3 or APE); Ogg/Opus: the comment header. Undo puts that region
back through the same safe write, and only while the file is still exactly what the save wrote (size, time, tag hash
and audio digest, see the rule below) and still the track's file; the check is that the copy's region is exactly the
kept one. Repeated fields, a second picture and frames Coral
doesn't know come back without special cases. A kept region that is missing means the file stays as it is ("This file
changed since."), never "remove the cover".

- **A write that waits has its Undo too**: the save notes the file, and just before the waiting write runs, the
  file's old tag and audio digest go into that save's folder. Undo then puts back the exact old bytes.
- **Only the last save per user**; a new save replaces it. Saves older than **7 days** go, and when `tag-undo/` holds
  more than **2 GB** the oldest go first (at each start).
- **Written down before it starts**: the save's record is written before the first change, then after each file, so
  a save or rename a crash cut off has its Undo too. A rename's record lists every move (old path, new path) before
  the first one; at the next start, before any scan, each is finished or taken back by where the file is
  (`TagEditService.Recover`, `TagStartup`), so a killed rename keeps ids, plays and playlists. Tested with 100 kills
  (after a move, and after its path is saved).
- **The rule (the user's, after QA of 2560b85): Coral deletes, hides or replaces a file only when it can prove that
  this file is what Coral itself wrote in a save that isn't finished.** This takes back an earlier "no hashes in the
  journal".
  - A save is marked finished at its end. `Recover` works only on a save that isn't finished, and marks it finished
    when it is done. A finished save leaves nothing for a start to do; only Undo uses it.
  - Each written file records its size, time of last write and the SHA-256 of its tag, next to its audio's digest.
    Each move records the file's size and time, which a move keeps.
  - `Recover` never moves, deletes or hides a file. It points a track at the end that holds its own moved file. A file
    at both ends, or one that isn't the moved file, stays as it is, and so does the track.
  - Undo changes a file only while it is exactly what the save wrote or moved. Anything else belongs to somebody else:
    it stays, and that file says "This file changed since." (or "This file is in use."). "Saved" never shows for it.
  - A failed Undo keeps what it did not put back (the kept tags, the moves, a kept folder image), so it can be tried
    again.
- **Folder images are never overwritten**: the folder's cover, and whatever has the new image's name, are moved into
  the save's folder first; Undo deletes only the image the save wrote, checked by its SHA-256, and moves them back.
- Values only in Coral (rows, Coral-only covers) are undone in the database as before.
- Undo lives in the save toast ("Saved 13 files." / "Renamed 13 files." / "Saved the cover."). There is no undo control
  in the editor (the user's decision).

## Library at once

A save clears the stored write time of the changed files and queues a scan with a completion (`ScanJob.Done`); the
scan reads only files whose write time differs, so it reads just those, and keeps their track ids. The save waits for
it up to 20 seconds; when a long scan is running, the change shows when that is done. ScanWorker stays the one owner of
indexing. Analysis isn't queued again for tag changes. (In the build this replaced a separate `Files` job type: the
scan already reads only changed files, and its listing of the library takes seconds.)

## State and owners (no locks)

- File writes, renames, covers, waiting writes and undo: one `TagWriteWorker` reads a `Channel<TagWriteJob>`; requests
  await its result.
- Indexing: ScanWorker only.
- `OwnChanges`: a singleton `ConcurrentDictionary<string, DateTime>`.
- Settings (Save to, recent templates): rows per user in SQLite; the last write wins.

## No path from a request

- Tag names that start with `_` (Coral's own keys) or aren't printable ASCII without `=` are refused with 400.
- A cover that waits for its file is kept under an id of Coral's own in `tag-pending/`; the row holds the id, never a
  path. A waiting row that fails is logged and left; it never stops the other waiting writes.
- Every stored path is checked before use: a track's file must still be its file, moves and folder images of an undo
  must lie in a music folder, a waiting rename's target too, and names in the undo store are Coral's own ids.
- Links and junctions are resolved: a file or target reached through one that leads out of its music folder is not
  written ("This file is outside the music folder.").

## API (approved by the user)

All admins only (`[AdminOnly]`), except `GET /api/tracks/ids`. Errors as APIError, a result per file.
- `GET /api/tracks/{trackId}/tags`: the track's tags, its file name and folder, other apps' data (read-only), what
  can be written.
- `PATCH /api/tracks/{trackId}/tags`: `{ "tags": { … }, "saveTo": "files" }`. A tag that isn't sent stays; null
  removes it.
- `PATCH /api/tracks/tags`: several tracks, each with its own changes: `{ "tracks": [{ "trackId": …, "tags": { … } }],
  "saveTo": "files" }`. One save, one Undo, a result per file. The single one runs the same code.
- `POST /api/tracks/rename/preview` and `POST /api/tracks/rename`: `{ "trackIds": [ … ], "template": "…" }`.
- `POST /api/tracks/tags/from-names/preview`: `{ "trackIds", "template", "replace": [{ "find", "replace" }], "case" }`
  gives each file's values; the save is a `PATCH /api/tracks/tags` with them.
- `POST /api/tracks/tags/credits/preview`: `{ "artist", "title" }` gives the guests and remixers.
- `PUT /api/tracks/cover` (the picture and `{ "trackIds", "saveTo": "files" | "folder" | "coral" }`) and
  `DELETE /api/tracks/cover`.
- `POST /api/tracks/tags/read` `{ "trackIds" }`: the tags of several tracks, for the editor of an album or a pick.
- `POST /api/tracks/cover/targets` `{ "trackIds" }`: whether Folder can be offered.
- `POST /api/tracks/tags/undo`: undoes the user's last save.
- `GET /api/tracks/tags/progress`: how far the user's save or rename is (`{ kind, done, total }`), 204 when none runs.
- `GET` and `PUT /api/tracks/tags/settings`: Save to and the recent templates.
- `GET /api/tracks/ids`: see "Picking rows". **Every signed-in user**, like `/api/tracks/page`: everyone can pick
  rows, and the pick's Play next, Add to queue and Add to playlist need the ids of a Shift range on a paged list. It
  gives ids only, no tags or paths.

## With other tasks

- **#475** makes the scan read label, catalogue number and UPC from every format and follow changed tags. It was in
  QA when the build started, so the build began with what doesn't need it (the safe write, the templates, the API),
  as the user asked, and merged #475 from main once it had landed. The editor's own reading never needed it: Coral's
  writers name these tags themselves (Vorbis LABEL, CATALOGNUMBER, UPC; ID3 TPUB, TXXX:CATALOGNUMBER, TXXX:UPC). With
  #475 the scan shows them on album pages, and a Coral-only value reaches its readings: `AtlOverrides` sets the ATL
  fields #475 reads, and a Coral-only date is what `AtlFile.DateText` gives, so a full date stays whole.
- **#466** (Tracks page, `/api/tracks/page`) landed in main and is merged. `GET /api/tracks/ids` is built on its sort
  and Find. Desktop's Tracks page has a row for every track: a Shift range takes in rows not loaded (they can't be
  Ctrl/⌘-picked alone), a row keeps its pick when its page loads, and the pick's actions get those tracks by their
  place: the queue's first 500 as whole tracks by page, Add to playlist and Edit tags by id from `/api/tracks/ids`.
  The web's Tracks page shows only loaded rows, so a range there never crosses one. On both, another sort or Find
  clears the pick.
- #455 (Own… fields), #462 (one album per picture), #466 (Tracks page, `/api/tracks/page`), #470 (`AtlFile.Read`,
  `PickArtwork`, `ArtworkImage`): this task builds on each, as above.
- VERSION: main's value at each merge, whatever it is then; this branch never raises it (the user's decision).

## What changes (files)

Server and libraries:
- `src/lib/Coral.Database.Models/TagOverride.cs` (with `WritePending`), `TagEditorSetting.cs`, `PendingRename.cs`, a
  Coral-only flag on `Artwork`; one migration (`TagEditor`).
- `src/lib/Coral.Services/Tagging/` (new): the writers `FlacFile.cs`, `Mp3File.cs`, `OggFile.cs` with
  `VorbisComments.cs`, `NativeTags.cs` (one set of rules for every format), `TagKeys.cs`, `TagWriter.cs` (the safe
  write and its journal), `AudioHash.cs`; `TagTemplate.cs` (templates both ways, find and replace, casing),
  `RenamePlanner.cs`; `AtlOverrides.cs` and `TagOverrideStore.cs` (Coral-only values in the scan); `TagEditService.cs`
  (with `.Rename.cs` and `.Cover.cs`), `TagWriteQueue.cs`, `TagUndoStore.cs`, `LibraryRefresh.cs`, `OwnChanges.cs`.
- `src/lib/Coral.Services/RemoteControl/PlayingTracks.cs` (new), fed by `PlaybackCoordinator`.
- `src/server/Coral.Api/Workers/TagWriteWorker.cs` (new); `ScanChannel.cs` and `ScanWorker.cs` (a scan's completion);
  `FileSystemWatcherWorker.cs` (own changes; `.coral-tmp` is no audio type, so it is skipped already).
- `src/server/Coral.Api/Controllers/TrackTagsController.cs` (new, admins only): the endpoints above.
- `src/lib/Coral.Services/Indexer/ArtistCredits.cs`, `RegexPatterns.cs`, `DataMigrations/ReadFeaturedArtists.cs`.
- `src/lib/Coral.Services/Indexer/IndexerService.cs`: Coral-only values applied where each file is read; a Coral-only
  cover is kept by the pick.
- `src/lib/Coral.Dto/Models/TagEditorDtos.cs`. `openapi.json` as `dotnet build` writes it.
- Generated, never edited by hand: `bun generate-client` writes `src/api/schema.d.ts`;
  `python3 -I src/clients/Coral.Desktop/Api/generate-models.py` writes `Api/Models.g.cs`.

Clients:
- Coral.Web: `src/lib/tagEditing.ts` (the calls), `src/ui/TagEditor.tsx`, `src/ui/CoverEditor.tsx`,
  `src/state/tagEditor.ts`, `src/lib/menus.tsx` (the real API in place of `/api/design/tags`, Edit tags in the
  playlist menu, the 500-track cap), `src/pages/Album.tsx` (the cover), `src/lib/picking.ts` and `src/ui/TrackRow.tsx`
  with the track lists (picking). `tagPattern.ts` and `tagCleanup.ts` stay only where the dialog draws without waiting (the
  live preview of what the user types); every saved result comes from the server.
- Coral.Desktop: the same dialog with native controls (`Views/TagEditorView.axaml`, `ViewModels/TagEditor.cs`), Edit
  tags in `ViewModels/Menus.cs`, picking on the track lists (`ViewModels/Picking.cs`: album, playlist, artist, search,
  favourites and library tracks; a page change clears the pick).
- `docs/design/web/README.md`: the editor's rules, from the design code.

## Copy (before → after)

All new ("— →"), as the finished design code has them. No contractions, and "template" for what code calls a pattern.

| Where | Line |
|---|---|
| Menus | — → "Edit tags"; pick menu header "4 tracks"; toast "Added the first 500 tracks." |
| Dialog | — → "Edit tags", the title, "Artist · 13 files" |
| Tabs | — → "Tags", "Tag to filename", "Filename to tag", "Cover" |
| Tags | — → "Title", "Artist", "Album", "Album artist", "Year", "Genre", "Label", "Catalogue number", "Track number", "Total tracks", "Disc number", "Total discs", "Key", "BPM", "ISRC", "UPC", "Compilation", "Comment" |
| Tags | — → "Different values", "Other tags", "Add tag", "Name", "Value", "Data of another app, for example Serato" |
| Credits | — → pills "Guest …", "Remixer …" |
| Save to | — → "Save to", "Files", "Folder", "Only Coral" |
| Buttons | — → "Save", "Cancel", "Rename", "Rename 13 files", "Save cover", "Done" |
| Templates | — → "Template", "Templates", "Recent", "Ready-made", "Number, artist, title", "Artist and title", "Number and title", "Album folder, numbered" |
| Template errors | — → "Coral does not know {title:foo}.", "A { has no }.", "A } has no {.", "A {} has no tag name." |
| Tag to filename | — → "The template gives no file name.", "Some files would get the same name.", "Album artist, album & track are empty", "… Fill in the tag first, or change the template.", "Now …", "Same name", "Keeps its name" |
| Tag to filename | — → "The file moves to this folder.", "The files move to this folder, with the cover image.", "Other apps, such as Rekordbox, lose renamed files." |
| Filename to tag | — → "Find", "Replace with", "Nothing", "Add another", "Remove", "Case", "As is", "Title Case", "Sentence case", "lower", "UPPER", "No match", "Template cannot be applied to 5 files, they do not match" |
| Cover | — → "Replace", "Remove", "Add cover", "Drop it here", "Drop it to make it the cover", "The cover will be removed.", "Undo", "This file is not a picture." |
| Not saved | — → "1 file not saved", "12 files saved.", "Save in Coral", reasons "This file is read-only.", "Coral cannot reach this file's drive.", "Coral cannot write this type of file.", "This file changed since you opened it.", "Another file has this name.", "The check failed. The file is not changed." |
| Not saved | — → "Coral may not change files in this folder." (a folder where Coral may not make files: an error at once, never a wait) |
| Not saved | — → "Coral may not read this file." (permissions: an error for that file, the others are saved) |
| Not done | — → "The change could not be saved.", "The last change is not done yet. Coral tries again.", "Coral cannot read its record of the last change." |
| E | — → "Windows cannot use CON as a name.", "This picture is too large.", "Coral does not change .cue files.", "M4A files can only be saved in Coral." (WAV, AIFF) |
| Toasts | — → "Saved 13 files.", "Renamed 13 files.", "Saved the cover." with "Undo"; "This file changed since." |
| Closing | — → "Discard your changes?", "Keep editing", "Discard" |
| Saving | — → "Saving · 38 of 200", "Renaming · 3 of 13" |

## How it will be tested

- **Templates** (C#, one engine): made-up tags through every rule: empty tags outside and inside brackets, `/` and
  `\`, `{{ }}`, modifiers, bad characters, errors; filename to tag with find and replace and every casing (VIP, DJ,
  dBridge, x, feat., v1 kept; codes untouched). **Full dates**: `{year}` gives 2021 from "2021", "2021-05-14" and
  "2021-05"; `{date}` gives the whole tag; filename to tag reading 2021 leaves "2021-05-14" as it is. The web's live
  preview and the server agree on the same cases.
- **Per format** (FLAC, MP3 ID3v2.2/2.3/2.4, Ogg Vorbis, Opus fixtures made with ffmpeg, MP3 tags built frame by
  frame with PRIV and GEOB): change, add and remove tags and the cover; audio hash, duration, every other tag and
  other apps' data are byte for byte the same; ffprobe and ATL read the new values.
- **Never damage**: a faked bad write leaves the original byte for byte and no temp file; a power cut at each step
  (copy, write, verify, swap) leaves the original, and the next start removes the copy.
- **Rename**: refuses blank names, duplicates in the batch and names of files already there; never leaves the music
  folder; keeps track ids, plays, favourites, playlists, analysis; no "/" moves nothing; Undo brings names back.
- **Only in Coral**: survives rescans; albums group by it; a Coral-only cover survives a re-pick.
- **Files in use**: no dialog; the write starts within seconds of the playing track stopping or changing (driven by
  PlaybackSessions' event, with no timed check needed); a file still played on another device waits for that one too;
  after a restart the startup check writes it; a file held open by another app is written by the 5-minute fallback.
  A file changed meanwhile: the user's tags are written over the file's new contents; a tag another app also changed
  keeps the file's value, Coral shows that value, and one log line says so; other tags the app changed stay.
- **Year**: a PATCH with "2021-05-14" writes exactly that to every format (FLAC, MP3 TDRC or TYER and TDAT, Ogg, Opus), it
  reads back whole, and the album's year is 2021; a PATCH of another tag leaves a full date untouched; "Only in Coral"
  keeps the whole text. Web e2e: the Year field shows and keeps "2021-05-14".
- **Picking**: a Shift range over 2,000 rows on a paged list gives Play next and Add to queue 500 tracks (the first
  500 in order) and the toast "Added the first 500 tracks."; Add to playlist adds all 2,000.
- **API**: PATCH keeps tags not sent and removes nulls; the batch PATCH gives one Undo; admins only, while `GET
  /api/tracks/ids` answers a signed-in user who is not an admin.
- **feat.** rules and the data migration (ids stay, no album splits or joins, a second run changes nothing).
- **Web e2e** (mocked API, made-up data): open from the album menu, change a tag, Save on only when something
  changes, tag to filename preview, filename to tag, the cover by a click on the album page, the not-saved dialog, the
  Undo toast, picking rows. **Desktop view tests** for the dialog's tabs.

## For the pull request

The pull request says, in these words or close to them:
- Undo is in the notice after a save, for the last save, for 7 days or 2 GB.
- Values kept only in Coral have no mark yet (the user wants one later).

## Open questions

None open. Defaults the build uses: "-" for characters a file name cannot have; saves run between a long scan's
folders; Coral-only rows the user didn't touch stay as they are; numbering and case tools beyond the templates come
later.
