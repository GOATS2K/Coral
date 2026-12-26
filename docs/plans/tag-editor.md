# Tag editor

Admins fix the tags of tracks, albums, playlists and picked rows in Coral.Web and Coral.Desktop. How it looks and
behaves is in `docs/design/web/README.md`, "Tag editor". This is how it works and why. Covers are in
`docs/plans/535-covers-can-be-added-replaced-and-removed.md`. Moving files to folders is in
`docs/plans/539-renaming-files-after-their-tags-can-also.md`.

It must never damage a file, lose a tag or another app's data, write outside the music folder, or lose a track's
plays, favourites, playlists and analysis.

## Where a change goes

- **Files** (the first time) or **Only Coral**, remembered per user on the server.
- **Only Coral** is a `TagOverride` row per track and tag, with the file's own value next to it. `AtlOverrides` puts it
  into the file as ATL read it, in memory, before the scan uses it. So it survives rescans, and albums group by what
  Coral shows.
- A file Coral can't write is offered "Save in Coral" after the save, never moved there without asking.

## Formats

`Coral.Services/Tagging` writes FLAC, MP3 (ID3v2.2, 2.3 and 2.4, each kept as found) and Ogg Vorbis and Opus, WAV,
AIFF and M4A. The others can only be saved in Coral.

**WAV and AIFF** (`ChunkFile`) keep an ID3 tag in a chunk of its own, which `Mp3File` reads and writes. The older text tags
get the same values: INFO in a WAV (added when it is missing, because Rekordbox reads only that), NAME, AUTH and ANNO in an
AIFF. With two ID3 chunks the last one counts, as for ATL, and both are written. Every other chunk stays byte for byte. A
file with bytes that belong to no chunk is refused: a tag can hide behind them.

**M4A** (`Mp4File`) keeps its tags in `moov`. A save uses the free space there first. Without enough, the audio behind `moov`
moves, and so do the chunk offsets (`stco`, `co64`) that point to it. The check compares each offset by the byte it points to.
Track, disc, BPM and compilation are whole numbers there, so "01" becomes 1, and a value that doesn't fit is refused with
its own line. Fragmented and protected files, and tags where the scan doesn't read them, are refused.

**Why Coral writes these itself and not with ATL:** changing only the title through ATL 7.22 turned ID3v2.2 and 2.3 into
2.4, dropped Serato's GEOB frames from a 2.2 file and cut binary PRIV frames at their first zero byte. Coral's writers
copy every frame, block or comment line nobody changed byte for byte, and write only the changed ones new. ATL still
reads every file for the scan.

- **Track and disc totals:** ID3 keeps them in the number's tag ("1/12"), Vorbis comments in a tag of their own. The
  editor shows two numbers. A file that has the total in both places gets the new one in both: the scan reads the
  first, and the total is part of how it tells albums apart.
- **A tag stored several times** or under two names shows all its values and stays as stored unless it is edited.
- **Year** keeps the whole date ("2021-05-14").

## A safe save

For each file, alone (`TagWriter`, `TagEditService.Steps`):

1. Check: read-only, drive gone, a type left out, changed since the editor read it.
2. Keep the old tag in the undo store, and write down the step.
3. Make a copy in the same folder with the changed tags.
4. Check the copy: the new values are there, every other tag, picture and app's data is as before, the audio is the same
   byte for byte, and ATL reads the same audio.
5. Swap the copy in, in one rename. Until then the file is never opened for writing.

**Write down first, then do.** Each step is in the user's journal (`TagUndoStore`, in the data folder) before it is
made. A start, and each save after a failed one, first takes an unfinished save back, or finishes an unfinished Undo,
by what is on the disk. While a file's drive is away the operation waits.

**Undo** is for the last save, for 7 days. It puts the old tag's bytes back, and only while the file is exactly what the
save left.

## Tag to filename

Both apps make the names from the saved tags while the user types (`TagTemplate.Write`, `formatName` in `tagPattern.ts`),
tested on `tests/Content/tagging/templates.json`, and send the names
they show (`TagEditService.Names.cs`). A name with `/`, or with another file type, is refused. A folder is sent on its own.

- **No file is overwritten.** The folder is listed, and names are compared without case and in one Unicode form, on
  every system. `File.Move` without overwrite is the last check. A name another file of the request leaves is free
  after that one. Files that would swap names in a circle keep them.
- **A rename is a step like a save** (`TagStep.Renames`), without a copy: written down, renamed, then the path in the
  database. A file that is an album of its own (`LooseFiles`) is found by its path, so that key changes with it.
- **After a crash** the file is under its old or its new name. The folder's list says which, since both "exist" on
  Windows and macOS when only the case changed. Then the rename goes back.
- **The library keeps the spelling the folder lists.** A Mac's HFS+ drive splits "é" into "e" and an accent, and the scan
  deletes the track of a path it doesn't find.
- **Undo** gives the old name back, also when the tags changed since. When another file has the old name, it says so.
- **Folders** (`TagEditService.Folders.cs`). A file moves inside its innermost music folder, links followed.
  - A folder that exists is used as the disk spells it, since the scan compares paths letter by letter.
  - `Directory.Move` moves the file: it only ever renames. `File.Move` copies to another drive, and a stop leaves half a file.
  - A folder is away, never gone, when its music folder is missing, when a link in it leads nowhere, or when it is empty while
    Coral has tracks in it. Coral makes no folder there. After a crash the file is looked for first, and the folder after.
  - Everything else in an album's folder goes along, each file as a step without a track, when all music of the folder goes to
    one album folder. Else it stays. Folders left empty go. A link stays. The files of a music folder itself stay.
  - The folder above two folders of an album ("Part 01", "Part 02") counts only when it alone is named after the album.
  - When the new album folder gets no cover of its own, the first one from the folders with music goes there.
  - Ableton's file (`tune.flac.asd`) is a step right after its tune's, and always has the tune's name.
  - An album without an album artist has its folder in its key, so the key changes with the last of its tracks.
  - What Coral remembers of a file (`TrackMemory`) changes with the file. A change that waits for its drive gets a record of
    its own when the music folder is removed (`TagUndoStore.SetAside`), and goes back when the folder is added again.
- **Sound analysis** reads the path when it starts a track, so a track that waits is found under its new name.

On Linux and macOS, .NET looks for the new name and then renames. A file another program makes between the two is lost.

## Files in use

A file that a device has open, or another program holds, counts as saved. Coral shows the change at once, keeps it as a
row marked `WritePending`, and writes it when the file is free: `PlayingTracks` says when no device has it open, and a
check every 5 minutes covers other programs. If another app changed the same tag meanwhile, the file's value stays.

## Who does what

- Everything that changes a file runs in the scan worker's queue (`ScanType.Tagging`), so no scan runs beside a save and
  there are no locks.
- After a save the changed files are scanned at once, and the save waits up to 20 seconds for that. Tracks keep their
  ids. When an album got a new id, the answer says which (`AlbumMoves`) and the app goes there.
- The file watcher ignores files Coral just changed (`OwnChanges`).
- Everything is for admins, except `GET /api/tracks/ids`: the ids of a Shift range over rows not loaded, which everyone
  can pick.

## "feat." is always a guest

"(feat. X)", "[feat. X]" and "feat. X" in a title, and "A feat. B" in the artist tag, make a guest. Before, B in the
artist tag was a main artist. `ReadFeaturedArtists` credits the tracks already in a library again, once, from the stored
tags. It changes only the database. Albums don't split or join by it, and a favourite artist is never removed.

## Fill from filename

Both apps read the names themselves (`TagTemplate.cs`, `tagPattern.ts`), so the fields fill while the user types. Both
are tested on `tests/Content/tagging/templates.json`.
