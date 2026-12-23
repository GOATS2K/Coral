# 463: Tag editor in Coral

## Goal

Admins fix tags, file names and covers in Coral.Web and Coral.Desktop, without Mp3tag or foobar2000. The design
starts from the user's three most common jobs:

1. **Custom tags**: add, change and remove any tag, also ones Coral has no field for (LABEL, CATALOGNUMBER, EDITION).
2. **File names from tags**: rename (and move) the selected files after a pattern.
3. **Tags from file names**: read tags out of the names with a pattern.

Plus the album **cover** (add, replace, remove) and **Undo** for the last change. Every change goes either **into the
files** or **only into Coral** (the database). The user picks; Coral remembers the pick.

Never: damage a file, lose a tag Coral doesn't know, overwrite another file, leave the music folder, or lose a track's
plays, favourites, playlists and analysis.

## The design: one dialog with four tabs (approved: A)

**Status: the design is being finished elsewhere.** The user is finishing the editor's design with the coordinating
agent, live in a local copy of this branch. This branch's design code and screenshots stay as they are: no design
changes and no new pictures here. The build waits for a message with the finished code (a branch to take over). Then
the plan is brought in line with that code (copy table, panes, states), and the build starts from it. Where the
finished code and this plan differ on the UI, the finished code wins.

Screenshots are on the task (real files and tags of the test library: Travel Light, Pivot / Sinkhole, Sublimation,
Untrue, Drum & Bass Sessions 2). The user picked A; option B (an Edit tags page) is dropped and its design code is gone.

- One dialog with four tabs: Tags · Rename · From names · Cover. "Edit tags" in the track menu edits that track, in
  the album menu (card and page ···) the album's tracks, in the playlist header's ··· the playlist's tracks, and in the
  menu of picked rows the picked tracks (see "Picking rows").
- The user approved the "Edit tags" items in the album and track menus as drawn.

## Picking rows

Mouse layouts only (web ≥ 768 and Desktop), as on Finder and Explorer:
- **Ctrl-click** (⌘-click on macOS) adds or removes a row; **Shift-click** picks the range from the last picked row.
  Space on a focused row with Ctrl/⌘ does the same from the keyboard. Esc clears the pick.
- **Ctrl/⌘-click and Shift-click only pick, they never play**, on every list. A plain click does what it does today
  and clears the pick: on lists that play on double-click a plain click only clears it (double-click still plays); on
  `clickToPlay` lists (#466's Tracks page, where one click plays from that row and fills the queue through the whole
  paged list) a plain click clears the pick and plays, as it does now.
- **Shift ranges on paged lists** (#466's Tracks page): the pick keeps the range as positions in the list's current
  sort and filter (from row 12 to row 840), plus the Ctrl/⌘-clicked rows. Rows of the range that haven't loaded yet
  count from the start: the menu header shows the full count ("829 tracks"), and the menu action asks the server for
  the track ids of that range with the same sort and filter: **`GET /api/tracks/ids`** (new, in TracksController),
  which takes #466's `/api/tracks/page` sort and filter parameters plus `offset` and `count` and returns only the
  ids, from the same query code, so the range matches the rows on screen. One call, no paging through whole pages. A change
  of sort or filter clears the pick.
- A picked row has the Pill fill (the menu highlight colour), with `aria-selected`; the list gets
  `aria-multiselectable`.
- On every track list: album, playlist, Tracks, search, favourites, recently played, artist. The pick stays on its
  page; going to another page clears it.
- **Right-click on a picked row** (or Shift+F10 / the Menu key) opens the menu of the pick: a "4 tracks" header, Play
  next, Add to queue, Add to playlist ›, a separator, then Edit tags (admins). Right-click on a row outside the pick
  clears it and opens that row's own menu. The editor's head then shows "4 tracks" and the first track's cover.
- Narrow (< 768) has no multi-select: Ctrl and Shift don't exist on touch. There, a playlist is the way to edit tracks
  from several albums (Edit tags in the playlist's ···).
- The design code adds `selectedTracksAtom`, the `selected` row style and `selectionMenu` (not wired to clicks yet).

## The Tags pane

- **Coral's fields always show, in this order, also when empty**: Title, Artist, Album, Album artist, Year, Track,
  Disc, Genre, Label, Comment. Then every other tag the files have (COMPOSER, CATALOGNUMBER, ISRC, …), by name, and
  "Add tag" for a new one. Artist holds the artist tag as written ("A & B feat. C"): Coral splits it into artists as
  the indexer does today.
- **Fields that differ** between the files show an empty field with the placeholder "Different values". A field that
  is not touched is **kept as it is in every file**: Save writes only the fields the user changed (typed in, cleared,
  removed with −, or added). Clearing a "Different values" field on purpose needs a value or the − button; an
  untouched empty field is never written.
- **Every text tag is listed and can be changed or removed**, long ones too. A value over 80 characters or with line
  breaks (lyrics, a long comment) gets a field of several lines: up to 5 lines, then it scrolls (Travel Light's
  Comment in the screenshots).
- Only **app data** is kept as it is and not listed: tags other apps keep for themselves (names starting with
  SERATO_, TRAKTOR, REKORDBOX or ENGINE_: DJ software's markers and analysis) and values that aren't text (binary,
  control characters). The server sends a count of them so tests can check none is lost.
- Track and Disc show the number as stored ("1/13"); a plain number keeps the total that was there.
- **Dense, as asked**: rows are 40 tall, the tag name is 13 secondary in a 120 column, and the value reads as text.
  The field only shows on hover (a hairline) and focus (the 2 px accent ring); the − button shows on row hover and
  keyboard focus (always on touch). The dialog's 44 px text field rule doesn't apply to this list. The pattern field
  is 36 tall with 13 px text.
- **How Coral reads the names**: under Title and under Artist, 6 below the field (so the 2 px focus ring never touches
  it), one 13/16 secondary line with the credits Coral will
  store, updated while typing: "Main: Blackstar · Guest: Top Cat" under Artist, "Guest: Top Cat · Remixer: Shy FX"
  under Title. It comes from the server (`POST /api/tags/preview/credits`, debounced), which runs the indexer's own
  `ArtistCredits.Parse` with the admin's never-split names and merges, so it shows what Save gives. With several files
  it shows only when it is the same for all of them; a title with no credits shows no line. The field's
  `aria-describedby` points at it.

## "feat." always means a guest

Today only `(feat. X)`, `(ft. X)` and `(featuring X)` in the title make a guest, and `A feat. B` in the artist tag
makes both main. After this task (`ArtistCredits` and `RegexPatterns.FeaturingArtistParsing`):
- Title: `(feat. X)`, `[feat. X]`, and `feat. X` without brackets (also `ft.` and `featuring`). A remix part after it
  isn't part of the name: `Song feat. X (Y Remix)` gives guest X and remixer Y. Brackets inside a guest's name stay
  (`(feat. DRS & [ K S R ])` gives DRS and "[ K S R ]", as today).
- Artist tag: `A feat. B` makes A main and B a guest. `A & B feat. C` makes A and B main, C a guest.
- Never-split names stay whole, also when they hold "feat" or "ft". Words that only contain "feat" or "ft" are left
  alone ("Defeated", "Left", "Swift", "Soft"): a bare form needs a space before it and the dot ("feat.", "ft.") or the
  whole word "featuring". Bare "ft" without a dot stays text outside brackets ("Ft Lauderdale").
- Tests (ArtistCreditsTests), one each: `[feat. X]`; bare `feat. X`; `Song feat. X (Y Remix)`; `A feat. B` in the
  artist tag; `A & B feat. C`; a never-split name with "feat" in it; "Defeated", "Left Right", "Swift" untouched;
  "(feat. DRS & [ K S R ])" unchanged; "featuring" and "ft." in both places.

**Tracks already in a library.** The indexer only reads a file again when it changed, so existing tracks would keep
the old credits. A data migration (`DataMigrations/ReadFeaturedArtists`, run once by the DataMigrationWorker at the
first start after the update, before any scan, as the existing migrations do) parses every track again from its stored
`ArtistTag` and `Title` with the new rules (no file is read), updates its artist links, then refreshes album credits
(`AlbumCredits.Refresh`) and removes artists left with nothing. It is idempotent: a run that is cut short starts again.
**Albums don't split or join**: grouping uses the album name, the album artist tag or the folder (AlbumIdentity),
never the track credits. What can change is an album's credited artists when it has no album artist tag, and which
artist page a track counts as a main release on.

**On the test library** (596 tracks, 31 albums; counted with the old and new rules on every file's tags):
- **3 tracks change**, all on Drum & Bass Sessions 2 (CD 2): "Roni Size feat. Beverly Knight & MC Dynamite",
  "Blackstar feat. Top Cat" (on "Champion DJ (Shy FX Remix)") and "DJ Marky & XRS feat. MC Stamina". Their artists
  after feat. go from main to guest.
- **1 album** has changed tracks. Its album artist tag is Various Artists, so its credit line doesn't change. **0
  albums** split, join or change their artists.
- 4 artists lose their only main credits and stay as guests: Beverly Knight, MC Dynamite, MC Stamina, Top Cat.
- No title in the library has a bare or square-bracket "feat."; all of them already use "(feat. …)".

## Where a change goes: files or only Coral

- "Save to: Files | Only Coral" sits left of the buttons (Tags and From names), and in the cover's choices.
- **First time: Files.** The point of the task is to stop using Mp3tag: a fixed tag must reach every app that reads
  the files (Rekordbox, phones, other players), and the write is made safe below. The pick is kept per user on the
  server, so Web and Desktop share it.
- A file Coral can't write (read-only, a format left out below, a drive that is gone) is **offered** "only in Coral",
  never moved there without asking. Before saving, the Tags pane only warns: "2 files are read-only. Coral cannot save
  them." After Save, those files open the "not saved" dialog, where "Save in Coral" puts their changes in Coral. With
  "Save to: Only Coral" picked, they are saved in Coral like every other file and nothing asks.
- **Only in Coral** survives every rescan, also when the file's other tags change later. Coral keeps the file's own
  value next to it, so the row shows "Only in Coral. The file has “…”." Editing that row and saving with "Files"
  writes it into the file and drops the Coral-only value; "Use file value" (on that line) drops it without
  writing. Coral-only rows the user didn't touch stay as they are.
- **Albums are grouped by the values Coral shows**, wherever they are stored: the indexer applies Coral-only values to
  what it read from the file before it groups (AlbumIdentity), so an album name fixed only in Coral regroups the same
  as one fixed in the file.
- **Built on #455.** #455 adds a join step after each scan (`AlbumJoins.Apply`) that groups from each track's own
  release columns (the `Own…` fields), and changes IndexerService's grouping. This task lands after #455 and builds on
  it: Coral-only Album, Album artist and Year values are written into the track's `Own…` fields (the file's values
  stay in TagOverride.FileValue), so the join and any split-back group by what Coral shows. A join or split never
  reads the file's value over a Coral-only one. Tests: a Coral-only album name survives a rescan with the join step,
  and a split-back keeps it. If #455 changes shape before this is built, this section follows its final columns.
- Renaming always changes files. A cover can be "Only Coral" too.

## Files in use: saved when free, without a word

A file that is playing (or that another app holds open, on Windows) isn't written over. **Coral says nothing about
it and keeps trying until it can save it.** The user asked that nothing mention it.
- It counts as saved: the toast reads "Saved 13 files." with Undo, the same as when every file was written.
- The change shows in Coral at once, with no mark on the row. TagWriteWorker writes the file when it is free: when
  PlaybackSessions says no device plays it any more, on a check every 5 minutes, and at startup.
- Waiting writes are kept in the data folder (`tag-pending/`), so they survive a restart of Coral. Once written, the
  waiting value goes. If the file changed meanwhile, the write is skipped and the value stays only in Coral, shown
  like any Coral-only value ("Only in Coral. The file has …"); the log says why.
- **The "not saved" dialog opens only for files that really can't be saved** (read-only, a format left out, a drive
  that is gone). Its title counts those ("1 file not saved"), the body counts the rest as saved ("12 files saved."),
  each row has "Save in Coral", and "Done" closes it. Files in use aren't listed.

## Formats

Coral scans flac, mp3, mp2, wav, m4a, ogg, alac, aif, opus, aiff, wv, ape, wma, dsf, dff (DirectoryScanner). The first
version **writes**:

| Format | Tags | Why it is safe |
|---|---|---|
| FLAC (.flac) | Vorbis comments, PICTURE blocks | ATL rewrites metadata blocks only; STREAMINFO MD5 and the audio packet hash check it |
| MP3 (.mp3) | ID3v2 (version kept as found), ID3v1 left as found | tag at the front, audio frames untouched |
| M4A (.m4a: AAC and ALAC) | iTunes atoms, ----:com.apple.iTunes freeform | ATL moves `moov` and fixes chunk offsets; the packet hash proves the audio still reads the same |
| Ogg Vorbis (.ogg), Opus (.opus) | Vorbis comments, METADATA_BLOCK_PICTURE | ATL rewrites the comment header pages and renumbers pages; checked by the packet hash |

The test library holds 536 m4a, 33 flac and 27 mp3 files, so the big three get real-file tests.

**Left out** (they get "Only in Coral"): wav and aif/aiff (tags live in RIFF/AIFF chunks that players read
differently), wma (ASF), ape and wv (APEv2: no test files yet), dsf and dff (DSD; ATL can't write DFF), mp2 and raw
.alac (rare, untested). The safety steps below don't depend on the format, so adding one later is a test matrix entry.

## Safe writing (TagWriter)

For each file, alone, so one failure never stops the others:

1. **Checks** with a clear reason each: "This file is playing." (any device of any user plays it, from
   PlaybackSessions, or the embedded Desktop player has it open), "This file is read-only.", "Coral cannot reach this
   file's drive.", "Coral cannot write this type of file.", "This file changed since you opened it." (size or write
   time differ from what the editor showed). A file that is playing is saved by itself when it is free (see "Files in
   use").
2. **Copy** it to `.<name>.<random>.coral-tmp` in the same folder (same drive, so the swap is one rename). The name is
   hidden and not an audio extension, so the scanner and the file watcher skip it.
   Every ATL read in this task goes through `AtlFile.Read` from #470 (never `new ATL.Track(path)`), so drives that
   return files in portions give whole reads: the first read here, the verify read in step 4, the re-index after the
   swap, and the cover code. This task lands after #470 and builds on it.
3. **Write** the tags to the copy with ATL. Only the changed fields are set; every other field (AdditionalFields,
   pictures, chapters, lyrics, ReplayGain, Serato data) stays as ATL read it.
4. **Verify** the copy: `AtlFile.Read` reads it again (a short read fails the check, never passes it); the changed fields have the new values; every other field and picture is
   byte for byte as before; ffmpeg's hash of the audio packets (`-map 0:a -c copy -f md5`) and the duration equal the
   original's. Any difference: delete the copy, report "The check failed. The file is not changed.", leave the
   original.
5. **Swap**: check the original is still unchanged, then `File.Move(copy, original, overwrite: true)`. Permissions are
   copied from the original first.
6. **Show it at once**: the changed files are indexed again right away (see "Library"), with no rescan.

ATL settings: keep each file's ID3v2 version, never add a tag type the file didn't have (no new ID3v1 or APE tags).

## Patterns (curly braces)

The user found Mp3tag's language hard to use, so patterns use curly braces:
`{albumartist} - {album} ({year}) [{catalognumber}] [{source} {format}]/{track} - {artist} - {title}`.
One engine, `TagPattern` in Coral.Services, serves Web and Desktop through preview endpoints, so both show the same
results.

- `{tag}` for any tag, any case, by name: `{title}`, `{artist}`, `{album}`, `{albumartist}`, `{year}`, `{track}`,
  `{disc}`, `{genre}`, `{label}`, `{comment}`, and any custom tag (`{catalognumber}`, `{source}`, `{edition}`).
- Made by Coral: `{format}` is the file type in capitals (FLAC, MP3, M4A), `{filename}` the current name without its
  type.
- `{track}` has two digits ("01"), `{disc}` one; `{track:3}` gives three. Other modifiers: `{title:upper}`,
  `{title:lower}`, `{title:caps}`. Nothing else in the first version.
- Everything else is plain text, brackets and parentheses too. **`/` starts a folder** (rename only), on every OS.
  `\` in the pattern is read as `/` too, on every OS, so a pattern typed with Windows habits gives the same folders on
  Linux and macOS. Neither can end up inside a name: a `/` or `\` from a tag's value becomes "-". `{{` and `}}` write
  a brace.
- **Empty tags**: a group in `[…]` or `(…)` whose tags are all empty is left out with the space before it:
  "[{catalognumber}]" without a catalogue number leaves nothing, and "[{source} {format}]" without a source gives
  "[FLAC]". An empty tag outside a group is left out and marked ∅ in the preview.
- **Errors** under the field, and nothing changes: "Coral does not know {title:foo}.", "A { has no }.", "A } has no {.",
  "A {} has no tag name."
- **Tags from names**: each `{tag}` takes the text up to the next piece of text: `{artist} - {title} [{edition}]`. A
  name that does not match keeps its tags, its row says "No match", and the note above the table says "Template cannot
  be applied to 5 files, they do not match".
- **A way in**: the Patterns menu lists the user's recent patterns (kept per user on the server, 10 per kind) and
  ready-made ones with a plain name ("Album folder, numbered", "Number, artist, title", "Number and title"). Under
  the field, "Example" shows the first selected file's result, live while typing, **one part per line** so it reads
  easily: for a rename the new folder on one line and the new file name on the next; for tags from names the file
  name, then one line per tag ("Track 03", "Artist Riya & Total Science", "Edition Break Remix").
- **Preview before anything changes**: every file's new folder and name (folders grouped, with the current name under
  it), or every file's values in a table. Characters a name can't have (`\ / : * ? " < > |`) become "-" and are
  marked in the name. Empty tags are listed: "CATALOGNUMBER is empty in 2 files. It is left out." (Pivot / Sinkhole
  has no catalogue number and a "/" in its album name.)

## Renaming and moving

- A pattern with `/` (or `\`, read as `/`) creates folders, so renaming also moves files. The target must stay inside the track's music
  folder (resolved full paths, no `..`, no links out). Name parts are trimmed, trailing dots dropped (Windows) and kept
  under 255 bytes.
- Never overwrite: a name another file already has, or two files getting one name (compared ignoring case on Windows
  and macOS), stops that file with "Another file has this name."
- The track keeps its id: the AudioFile row's path changes in the same step as the move (as HandleRename does), so
  plays, favourites, playlists, embeddings, key, BPM and mood stay.
- A cover image in the folder (cover.jpg and the like) moves along when every audio file of the folder moves to the
  same new folder. A folder Coral emptied is removed; one with anything left stays.
- The dialog says: "Other apps, such as Rekordbox, lose renamed files."
- The file watcher ignores paths Coral itself just changed, so it doesn't queue a rename scan for them (the
  `OwnChanges` set under "State and owners").

## Cover

The cover shows large (224, 160 on a phone) and centred, with Replace and Remove (or Add cover) under it, and "Save
to" under those. Add, replace, remove. "Save to": **Each file** (embedded front cover; other pictures stay), **Album
folder** (an image next to the music), **Only Coral** (Coral's artwork only). Album folder is offered only when it
can't end up on other music: the tracks are one album and their folder (disc folders count as one) holds no other
audio.

**Built on #462 and #470.** This task lands after both and uses their rules for which picture an album shows, never
today's "a folder image always wins":
- #462 makes a loose file with its own picture its own album, even next to a cover.jpg. So **"Each file" writes the
  cover into every file of the album at once, never into some of them**: a part-written album could split. When the
  album's files sit in a folder with other music, the cover goes into the album's files only, and the preview of the
  save says which album the picture lands on. The message about an existing folder image follows #462's pick: it
  shows only when #462's rules would still show the folder image after the save ("This folder has a cover image.
  Coral shows that one."), and never otherwise.
- The cover code uses #470's `PickArtwork` and `ArtworkImage` checks: a new image is checked with them before it is
  written into files or the folder, and the album's artwork is then picked again by that same code (the `Files` job
  after the save), so the dialog, the album page and later scans agree.
- **A cover saved Only in Coral is kept when a later scan picks covers again.** Its Artwork row carries the
  Coral-only flag, and #462's/#470's `PickArtwork` skips an album whose artwork has that flag: it neither replaces
  nor deletes it (the same check as for a Coral-only tag value). If #462 later splits or joins that album, the
  Coral-only cover follows the album that keeps most of its tracks, as favourites do (`MoveFavorites`). "Remove" with
  Only Coral drops the flag, and the next pick runs as usual.
- Tests: embedding into an album that shares its folder with a loose file doesn't split or join albums; a Coral-only
  cover survives a rescan and a re-pick after a file's picture changes; the folder-image message shows only when
  #462's pick keeps the folder image.

Remove with "Album folder" moves the image to the undo store, never deletes it outright.

## Undo

The last change per user (tags, renames, cover) can be undone from its toast ("Saved 13 files." / "Renamed 13 files."
with Undo, the existing toast) and from the editor, **as the finished design branch draws it**: its place, look and
label come from that code, never designed here. If the finished branch has no undo control in the editor, the build
asks the user before adding one, and until then Undo lives in the toast only. Coral stores the old values, Coral-only rows, paths and the old
cover image under the data folder, and undoes through the same safe write and rename steps. A file changed since is
skipped with "This file changed since." Undo of a rename brings the old names and folders back.

## Library at once

`ScanJob` gets a new type, `Files`: a list of audio file paths and a completion the API awaits. ScanWorker stays the
one owner of indexing (no locks): it reads the files again, applies Coral-only values and saves, through the existing
`IndexDirectoryGroups` path, which updates rows in place (UpdateTrackBulk keeps track ids) and regroups albums,
credits and covers. Clients get the existing library hub refresh. Analysis isn't queued again for tag changes.

**During a long full scan** (default, open question 3): a save writes the files at once, and its `Files` job runs
between the scan's folders. ScanWorker reads `Files` jobs from their own channel and checks it after each folder
(IndexDirectoryGroups yields per folder), so an edit waits seconds, never the whole scan. The scan's own later read of
those files sees nothing new: their stored write time already matches.

## State and owners (no locks)

The user's rule: no `lock`, Monitor or mutex SemaphoreSlim in async code. Each piece of shared state has one owner:
- **File writes, renames and cover changes**: one `TagWriteWorker` (a BackgroundService) reads a
  `Channel<TagWriteJob>`. Requests put a job in and await its `TaskCompletionSource` result. So two admins never write
  one file at once, and the "file changed since" check and the swap happen in one place.
- **Indexing**: ScanWorker stays the only indexer. It reads the scan channel and the new `Files` channel.
- **OwnChanges** (paths Coral just wrote, moved or renamed): a singleton `ConcurrentDictionary<string, DateTime>`
  (path → until when to ignore, 30 s). TagWriteWorker adds; the watcher reads and removes expired entries. No other
  state.
- **Waiting writes** (files in use): TagWriteWorker owns them, in `tag-pending/` in the data folder. Playback stop
  events and the 5-minute check are jobs on its channel, so nothing else touches the list.
- **Undo**: TagWriteWorker owns it too: it writes the last change's undo record per user (an immutable record) to
  `tag-undo/<userId>.json` in the data folder, written to a temp file and moved in one step. An Undo request is just
  another job on the same channel, so it can't race a new save.
- **Settings** (Save to, recent patterns): rows in SQLite per user, written through EF in the request. Two writes to
  the same row: the last one wins, which is fine for a preference.

## Copy (before → after)

Every new line a user reads. All are new ("— →"). The user's copy rules, as they apply here: no contractions
("cannot", "does not", for readers whose first language is not English), and the user's name for it: **template**
in the UI for what this plan calls a pattern.

| Where | Line |
|---|---|
| Track, album and playlist menus | — → "Edit tags" |
| Menu of picked rows | — → header "4 tracks", then "Play next", "Add to queue", "Add to playlist", "Edit tags" |
| Editor head for picked rows | — → "4 tracks" |
| Dialog title | — → "Edit tags" |
| Head | — → "13 files" |
| Tabs | — → "Tags", "Rename", "From names", "Cover" |
| Tags pane field names | — → "Title", "Artist", "Album", "Album artist", "Year", "Track", "Disc", "Genre", "Label", "Comment" |
| Field that differs | — → placeholder "Different values" |
| Add a tag | — → "Add tag"; placeholders "Name", "Value" |
| Remove button (screen readers) | — → "Remove Label" |
| How Coral reads names | — → "Main: Blackstar · Guest: Top Cat", "Guest: Top Cat · Remixer: Shy FX" |
| Value only in Coral | — → "Only in Coral. The file has “Dancehall; Disco”." / "Only in Coral. The file has none." |
| Its action | — → "Use file value" |
| Read-only files | — → "1 file is read-only. Coral cannot save it." / "2 files are read-only. Coral cannot save them." |
| Save to | — → "Save to", "Files", "Only Coral" |
| Buttons | — → "Save", "Cancel", "Rename 13 files", "Save cover" |
| Template field | — → "Templates" (button and menu), field name "Template", menu headers "Recent", "Ready-made" |
| Ready-made names | — → "Album folder, numbered", "Number, artist, title", "Number and title", "Artist and title" |
| Example | — → "Example", then lines: "Children of Zeus - Travel Light (2018) [FW176] [M4A]", "01 - Children of Zeus - The Story So Far....m4a" |
| Example, from names | — → "Example", the file name, then "Track 03", "Artist Riya & Total Science", … / "It does not match." |
| Template errors | — → "Coral does not know {title:foo}.", "A { has no }.", "A } has no {.", "A {} has no tag name." |
| Rename notes | — → "All files move to a new folder. The cover image moves too." / "3 files move to a new folder." |
| Empty tag | — → "CATALOGNUMBER is empty in 2 files. It is left out." |
| Bad characters | — → "Some tags have characters a file name cannot have. They become “-”." |
| Rename warning | — → "Other apps, such as Rekordbox, lose renamed files." |
| Preview | — → "Now: 01 - Children of Zeus - The Story So Far....m4a", folder row "Music folder" |
| From names | — → row "No match"; note "Template cannot be applied to 1 file, it does not match" / "Template cannot be applied to 5 files, they do not match" (the user's wording) |
| Cover | — → "Replace", "Remove", "Add cover", choices "Each file", "Album folder", "Only Coral" |
| Cover, folder image | — → "This folder has a cover image. Coral shows that one." |
| Not saved dialog | — → title "1 file not saved", body "12 files saved.", row button "Save in Coral", button "Done" |
| Reasons | — → "This file is playing.", "This file is read-only.", "Coral cannot reach this file's drive.", "Coral cannot write this type of file.", "This file changed since you opened it.", "Another file has this name.", "The check failed. The file is not changed.", "This file changed since." (Undo) |
| Toasts | — → "Saved 13 files." / "Renamed 13 files." / "Saved the cover." with "Undo" |
| Editor undo | — → "Undo last change" |
| Menu of a Shift range on a paged list | — → header "829 tracks" |

## What changes (files)

Server and libraries:
- `src/lib/Coral.Database.Models/TagOverride.cs` (new): AudioFileId, Key, Value (null = removed), FileValue.
  `UserTagSettings` (new, or columns on User): SaveTo, recent patterns. Cover override: a flag on `Artwork`.
- `src/lib/Coral.Database/CoralDbContext.cs`, a migration.
- `src/lib/Coral.Services/Tagging/` (new): `TagPattern.cs` (engine), `TagKeys.cs` (names per format to one name),
  `TagWriter.cs` (copy, write, verify, swap), `AudioHash.cs` (ffmpeg packet hash), `FileRenamer.cs`, `CoverWriter.cs`,
  `TagEditService.cs` (load, preview, save, undo), `TagUndoStore.cs`, `OwnChanges.cs`.
- `src/server/Coral.Api/Workers/TagWriteWorker.cs` (new): the one owner of file writes, renames, covers and undo.
- `src/lib/Coral.Services/Indexer/ArtistCredits.cs`, `src/lib/Coral.Services/RegexPatterns.cs`: "feat." rules.
  `src/lib/Coral.Services/DataMigrations/ReadFeaturedArtists.cs` (new): the existing tracks, once.
  `tests/lib/Coral.Services.Tests/ArtistCreditsTests.cs`: the cases above.
- `src/lib/Coral.Services/Indexer/IndexerService.cs`: apply TagOverrides after ATL reads a folder, before grouping;
  refresh `FileValue`.
- `src/lib/Coral.Services/ChannelWrappers/ScanChannel.cs`, `src/server/Coral.Api/Workers/ScanWorker.cs`: `Files` jobs.
- `src/server/Coral.Api/Workers/FileSystemWatcherWorker.cs`: skip Coral's own changes and `.coral-tmp` files.
- `src/server/Coral.Api/Controllers/TagsController.cs` (new, `[AdminOnly]`): `GET /api/tags?trackIds=`,
  `POST /api/tags/preview/rename`, `POST /api/tags/preview/from-names`, `POST /api/tags/preview/credits`, `POST /api/tags` (tags, saveTo),
  `POST /api/tags/rename`, `POST /api/tags/from-names`, `PUT`/`DELETE /api/tags/cover`, `POST /api/tags/undo`,
  `GET`/`PUT /api/tags/settings` (saveTo, recent patterns). Results list each file's outcome; errors use APIError.
- `src/lib/Coral.Dto`: the DTOs. `openapi.json` as `dotnet build` writes it (never by hand); `VERSION` one minor above
  main's at merge time (main is 2.2.0 today; #466 plans 2.3.0 for its own endpoints). Checked again after every merge
  of main into this branch: if main already moved to 2.3.0, this branch takes 2.4.0, so the two never claim the same
  version.
- `src/server/Coral.Api/Controllers/TracksController.cs`: `GET /api/tracks/ids` (see "Picking rows"), built on #466's
  paged query.
- **Generated client code, never edited by hand**: after the API change, `bun generate-client` in
  src/clients/Coral.Web writes `src/api/schema.d.ts`, and `python3 -I src/clients/Coral.Desktop/Api/generate-models.py`
  writes `Api/Models.g.cs`. Both are committed as the tools write them (CI checks Models.g.cs). No new DTO goes into
  either file by hand.

Clients:
- Coral.Web: `src/ui/TagEditor.tsx`, `src/state/tagEditor.ts`, styles in `src/index.css`, "Edit tags" in the
  track and album menus of `src/lib/menus.tsx` (already in as design), and in the playlist header's ··· (an admin
  item before Delete playlist, the same pencil item; added in the build), `src/api/schema.d.ts` (generated, see
  above). Row picking:
  `src/ui/TrackRow.tsx` (the `selected` style is in as design), the track lists' pages, `selectionMenu` in
  `src/lib/menus.tsx` (in as design). `src/ui/tagPattern.ts` is a
  design stand-in and goes: previews come from the server.
- Coral.Desktop: the same editor in Avalonia (`Views/TagEditorView.axaml`, a view model, `Api/Models.g.cs` generated as above), "Edit
  tags" in `ViewModels/Menus.cs`, and the same row picking on Desktop's track lists. The look comes from the finished
  design branch: no new Desktop design here. The view tests render it to check it matches that code.
- `docs/design/web/README.md`: the editor's rules once approved.

## How it will be tested

- **feat. rules**: the ArtistCreditsTests cases above. The data migration on a database with the 3 Drum & Bass
  Sessions tracks: their guests change, track and album ids stay, no album splits or joins, and a second run changes
  nothing. The credits preview returns the same credits the indexer stores for the same tags and rules.
- **Per format, on real files** (copies of test-library files and small fixtures made with ffmpeg for flac, mp3,
  m4a AAC/ALAC, ogg, opus): write a changed title, a custom tag, a removed tag, a new cover; then the audio packet hash
  and duration are equal, every other tag and picture is equal, and the file still reads in ffprobe and ATL.
- **Never damage**: the verify step fails (a faked ATL write that changes audio) → the original is byte for byte the
  same and no `.coral-tmp` is left. A crash between copy and swap leaves only a temp file, which startup removes.
- **Clear messages**: read-only file, missing drive (folder removed), playing track, unknown format, file changed
  since: each fails alone, the others save.
- **Coral-only**: survives a rescan, also after the file's other tags change; FileValue follows the file; albums
  regroup by the shown name; "Use file value" and writing to the file both clear it.
- **Folder separator**: `/` and `\` in a pattern give the same folders, run on Linux, macOS and Windows in CI's
  matrix where available (the engine is pure C#, so the Linux run checks the logic; path building uses
  `Path.Combine`). A `/` or `\` in a tag value becomes "-" and never makes a folder.
- **Patterns**: a table of results for the user's patterns (`{albumartist} - {album} ({year}) [{catalognumber}]
  [{source} {format}]/{track} - {artist} - {title}` and `{artist} - {title} [{edition}]`), every modifier, `/`,
  `{{ }}`, empty tags inside and outside groups, bad characters, unknown modifiers, unclosed braces. From names:
  matches, misses, custom tags.
- **Saved when free**: a file that is playing is never mentioned (the toast counts it as saved, no dialog, no row mark), is written when playback stops, after
  a restart too, and is skipped when it
  changed meanwhile; Coral shows the change at once.
- **Renaming**: never overwrites, never leaves the music folder (`..`, absolute parts, links), keeps track ids,
  plays, favourites, playlist entries and analysis; the cover image moves with a whole album; undo restores names and
  folders; the watcher queues nothing.
- **Library at once**: after a save the API returns the new title and album without a scan.
- **Row picking** (web e2e and Desktop view tests): Ctrl/⌘-click and Shift-click pick, Esc and a plain click clear,
  the pick's menu opens the editor with those tracks, a phone size has no pick.
- **Web e2e** (mocked API): open from the album menu, change a tag, preview a rename, the not-saved dialog, Undo toast.
  **Desktop view tests** for the editor's states.
- Manual check against `.kiruna/scratch-api.sh` with real files of the test library.

## Open questions

Each has the default the build uses when there is no answer.

1. ~~Option A or B?~~ The user picked **A**.
2. Replacement for characters a name can't have: "-" everywhere (as "Hospital- We Are 21" in the test library), or
   one per character? Default: **"-" everywhere**, no setting.
3. A long full scan is running: tag saves wait for it, or Coral runs `Files` jobs between the scan's folders?
   Default: **between the scan's folders** (see "Library at once").
4. Should "Save to: Files" also write the tags of Coral-only rows the user didn't touch, or only the edited ones?
   Default: **only the edited ones**. Untouched Coral-only rows stay only in Coral; "Use file value" or editing
   the row are the ways to change them.
5. Number tracks (auto-numbering) and case conversion as their own tools? Default: **a later task**; `{track:2}` and
   `{title:caps}` in patterns cover the common cases now.
