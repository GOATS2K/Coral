# Added AIFF and WAV files to the tag editor

## In the app now

I ran the branch's server and web app on a copy of the test library, plus an album of two AIFF and two WAV files made
with ffmpeg (16 and 24 bit). I opened Edit tags, set the genre and saved to Files.

- The dialog says "4 files not saved", with "AIFF files can only be saved in Coral." or "WAV files can only be saved in
  Coral." on each line. No file changed.
- The title of an AIFF with only a name chunk is read with a zero byte at its end.

## Goal

.aif, .aiff and .wav are written like MP3: text tags, other tags, covers and Undo. DJ apps see the change. The audio and
every chunk Coral doesn't know stay byte for byte.

## What other apps read

Tested on made files where each place has its own title. The Rekordbox row is from other projects, not from my own test.

| Reader | WAV with two ID3 chunks | ID3 and older text |
|---|---|---|
| ATL 7.22 (Coral's scan) | the last one, no mixing | ID3 first, INFO or NAME fills what is missing |
| ffprobe | lists both titles, in file order | WAV: lists both. AIFF: NAME alone when it comes after the ID3 chunk |
| mutagen, TagLib (its source) | the first one | mutagen: ID3 only. TagLib: ID3 and INFO |
| Rekordbox | neither | WAV: **INFO only**, as UTF-8. AIFF: ID3 |
| Mp3tag | not known | supports both INFO and ID3 (its author) |

Three projects found the Rekordbox rule on their own, two by importing test files and one by reading Rekordbox 7.2.19:
[CrateEdit](https://github.com/thomaswening/CrateEdit/pull/18), [sc-digger](https://github.com/tripitest-art/sc-digger/issues/27),
[rbxport](https://github.com/chrisle/rbxport/pull/231). So a WAV saved with only an ID3 tag would show nothing new in
Rekordbox. **Every saved WAV gets INFO too.**

## What changes

A new `ChunkFile : ITagFormat` for both types. It reads the list of chunks (big-endian in AIFF, little-endian in WAV) and
gives the bytes of an ID3 chunk to `Mp3File` as a stream: a tag with no audio after it. `Mp3File` reads and writes
the tag, and does not change. There is no second copy of the ID3 code.

**Tag chunks.** Only these may change:

- WAV: `ID3 ` or `id3 ` (any case), and in `LIST` of type `INFO` the entries INAM, IART, IPRD, IGNR, ICMT, ICRD, IPRT and
  ITRK. Other INFO entries (ISFT and so on) and `LIST adtl` (names of cue points) stay as they are.
- AIFF: `ID3 `, `NAME` (title), `AUTH` (artist) and `ANNO` (comment). ATL 7.22 reads ANNO as the comment. Several ANNO
  chunks are one comment, joined by "; ": a new comment goes into the first, and the others go. COMT and `(c) ` stay as they are.

**Reading.** The last ID3 chunk counts, as in the scan. A known tag it lacks comes from the other ID3 chunk, then from
INFO or NAME, AUTH and ANNO. INFO is read as UTF-8, or as Latin-1 when it isn't valid UTF-8.

**Entries of INFO.** An odd entry without its pad byte is read right when all the rest then fits. Otherwise the file is refused.

**Writing.**

- Every chunk keeps its place and order. A file without an ID3 chunk gets one (v2.3) at the end: `id3 ` in WAV, `ID3 ` in AIFF.
- **A new tag starts full.** The new ID3 chunk first gets every known tag Coral shows for the file (from INFO, or NAME and
  AUTH), then the change. So after a save of only the genre, an app that reads only ID3 still finds the title and artist.
  An ID3 chunk that lacks some of these tags gets them in the same way. A new INFO gets every tag of its list from ID3.
- With two ID3 chunks, both stay, each with its own version and frames (one can hold Serato or Traktor data). The change
  goes into both. Known tags the older one holds also get the value Coral shows, so no old title is left. A new or
  removed cover goes into both as well.
- INFO, NAME, AUTH and ANNO get the same values, as UTF-8. A value that is already the same keeps its bytes. A WAV without INFO
  gets one. An AIFF gets no new NAME, AUTH or ANNO.
- A full date in INFO, or in the older ID3 chunk, stays when the tag that counts has only the start of it ("2021-05-14" and
  "2021") and the user didn't change the date.
- ID3 may store a genre as a code ("(17)" or "(17)Rock"). INFO and the older ID3 chunk get its name ("Rock"), as the scan
  shows it. The code in the ID3 chunk that counts stays as it is.
- So a save of only the genre also corrects an old title that INFO still had.
- When `LIST` or an ID3 chunk stands before `data`, the audio moves in the file. Its bytes stay the same. Cue points count
  from the start of the audio, so they stay right.
- AIFF-C has the same chunks and is written the same way.

**Unusual files.** The chunks are walked to the end of the file, whatever the RIFF or FORM size says.

| Form | What happens |
|---|---|
| Wrong RIFF or FORM size, every chunk whole | Written, with the right size |
| Only zeros after the last chunk | Written. They stay at the end, byte for byte |
| Pad byte counted in the ID3 chunk's size (the tester's AIFF), or zeros after the tag in its chunk | Written. The chunk then ends with the tag |
| Other bytes after the tag in its chunk | Written. They stay there |
| The tag says it is longer than its chunk, every frame fits | Written, with the right size |
| No pad byte after an odd last chunk | Written. The pad byte is added when a chunk follows |
| A frame that goes past the chunk; a chunk that goes past the file | Refused |
| Any other bytes that belong to no chunk: a chunk's size is 4 bytes off, or padding stands between chunks | Refused: a whole `id3 ` chunk can stand behind them |
| A file of 0 bytes, or too short for its header | Refused |
| A stated size that ends before the audio | Refused: ATL finds no audio there, so nothing can check the copy |
| Entries of INFO that don't fit, two ID3 tags in one chunk | Refused |
| No `fmt ` or `data` (`COMM` or `SSND`), or two of one | Refused |
| RF64, BW64, RIFX, an ID3 tag before `RIFF`, a result over 4 GB | Refused |

The user's 3 WAVs with junk are of that kind: ffprobe, ATL and Coral don't see the tag behind it. Coral never looks for the
tag and never adds a second one.

A refused file is not changed, and its changes can be saved in Coral. `ChunkFile` refuses with
`UnsupportedTagFormatException`, so the editor and the save both show the line Coral has for this: "Coral cannot write
the tags of this file.", with "Save in Coral". The exact cause goes into the exception, as for the other formats.

**Checks before the swap**, as for the other formats, in `TagWriter`:

- `SameAudio` and `AudioDigest` cover every chunk that isn't a tag chunk: name, size, bytes and order, and the bytes after
  the last chunk. Kept INFO entries, the frames of the older ID3 chunk and its other pictures are compared as other apps' data.
- ATL works out a WAV's length from the RIFF size, so a corrected size changes the length it reads (6 ms in my test). The
  length check allows exactly that difference, for these files only.

**Undo.** The kept tag holds the RIFF or FORM size, each tag chunk as stored and its place. So Undo gives back the same
file, byte for byte, also a broken one. One exception: a missing last pad byte stays added.

## Copy

| Before | After |
|---|---|
| WAV files can only be saved in Coral. | — |
| AIFF files can only be saved in Coral. | — |

These lines come from the server. No app has a line of its own about these types. The M4A line stays.

## Files

- `src/lib/Coral.Services/Tagging/ChunkFile.cs`: new
- `src/lib/Coral.Services/Tagging/ITagFormat.cs`: the three file types
- `src/lib/Coral.Services/Tagging/Mp3File.cs`: three helpers become internal, for `ChunkFile`
- `src/lib/Coral.Services/Tagging/TagWriter.cs`: the length check
- `src/lib/Coral.Services/Tagging/TagEditService.cs`: the two lines go
- `docs/plans/tag-editor.md`: its "Formats" part
- `tests/lib/Coral.Services.Tests/Tagging`: `ChunkFileTests` (new), `TagFixtures`, `TagWriterTests`,
  `TagEditServiceTests`

No API, database or app code changes.

## Tests

Tests run on files built in the test, with ffmpeg audio in 16 and 24 bit:

- AIFF and WAV join the existing `Formats` and `CoverFormats` theories: change, remove, other apps' data, cover, a bad copy.
- One theory over chunk layouts, with title, artist and cover changed, then Undo. After the save every other chunk is the
  same, in order. After Undo the file is the same byte for byte. The layouts:
  - every chunk the user listed (smpl, cue, acid, bext, iXML, LGWV, ResU, JUNK, "pad ", minf, elm1, regn, umid, DGDA, sav1,
    sav2), odd sizes too, with INFO and adtl, and `LIST` before `data`
  - `ID3 ` (v2.3 and v2.4) and a later `id3 `, each with its own title, Serato data and cover
  - the tester's AIFF: COMM, SSND, `ID3 ` v2.3, no padding, a 300 kB cover, the pad byte counted
  - INFO only, NAME and AUTH only, no tag, a title in UTF-8, AIFF-C (`sowt`)
- A save of only the genre on a file with INFO only, and on one with NAME and AUTH only. The bytes of the new ID3 chunk
  alone, read with `Mp3File`, hold the genre and every tag the file had. The same for an ID3 chunk without a title next to
  an INFO with one, and for a new INFO in a WAV with only ID3.
- ANNO: read, changed and removed with the comment. A full date in INFO next to a year in ID3. An odd INFO entry without
  its pad byte, and INFO entries that don't fit.
- One test for each row of "Unusual files". A refused file stays as it was. For hidden tags there are three files with a
  whole `id3 ` chunk (v2.3): behind a chunk whose size is 4 too small, behind one 4 too large, and behind padding.
- A WAV with a hidden tag and an .aiff of 0 bytes in the editor (`TagEditServiceTests`): the line shows, and "Save in Coral"
  works for the WAV. For the empty file the test also checks that the editor opens without an error.
- The two tests that use a WAV as the type Coral can't write use an M4A.
- The scan reads the new values after a save (`TagEditServiceTests`), and Undo there.

Only the `Tagging`, `AtlFile` and `ReleaseTags` tests run in the box. The pull request's checks run the whole suite.

By hand, on copies, each saved and undone, and read with **ffprobe and mutagen**. ffmpeg also decodes the audio before
and after, and the two must match:

- the two real WAVs in the test library, which Serato has saved
- files from ffmpeg and mutagen, and the WAV and AIFF samples of the mutagen, TagLib and ATL projects, also their broken ones
- in the web app: tags, a cover and Undo on an AIFF and a WAV album

**Not available here:** files bought from Beatport or Bandcamp, and files saved by Rekordbox, Mp3tag or Ableton. These
apps don't run in this Linux box. The pull request will say so. The user's test on copies of the 391 real files covers
them. Please also open one saved WAV and one saved AIFF in Rekordbox and Mp3tag.

## Known limits

- Rekordbox has no place for label, key and BPM in a WAV's INFO. It shows those only from an AIFF.
- A title inside bext, iXML or XMP stays, because these chunks must not change. So does a comment in an AIFF's COMT.

## Open questions

None that block the work. I assumed:

- Both ID3 chunks stay in a WAV that has two. Removing one could lose another app's data.
- Where ID3 and INFO differ, ID3 is right, because Coral's scan shows it.

## Size

Planned: about 290 lines of app code. Built: about 500, of which 480 are in `ChunkFile.cs`. The parts that took more than
planned are INFO's entries, the two ID3 chunks and Undo. About 600 lines of tests.
