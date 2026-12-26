# Added M4A files to the tag editor

Don't merge before v2.1.0-beta.3 is out. Built on #552 (PR #423), which is merged.

## In the app now

I ran this branch's server and web app on an album of copies: the qaac file of the test library (AAC, cover, Serato data),
and ffmpeg files (AAC and ALAC as `.m4a`, one `.alac`, one `.mp4`, one raw `.aac`).

- I set the genre and saved to Files. The dialog says "4 files not saved", with "M4A files can only be saved in Coral."
  on each `.m4a`, and "Coral cannot write this type of file." on the `.alac`. No file changed.
- The `.mp4` and the `.aac` are not in the library. The scan takes only `.m4a` and `.alac` of these types
  (`DirectoryScanner.AudioFileFormats`), so the editor never sees the other two.
- "Other tags" shows ITUNSMPB, the gapless data of iTunes, as a text field that can be edited.

## Goal

M4A files (AAC and ALAC) are written like the other formats: text tags, other tags, covers and Undo. The audio, the
chapters and every atom that was not edited stay byte for byte.

## What comes from #552

I read its plan, its code and its tests on `origin/kiruna/552-added-aiff-and-wav-files-to-the-tag-edit`. It changes
nothing in `.github/`, and I found no missing part. From there I use:

- `ITagFormat` with `Snapshot`, `Restore`, `AudioDigest` and `SameAudio`, the list in `TagFormats.For`, and the `Formats`
  tests that each format joins. `CoverFormats` needs a back cover, which an M4A can't have, so covers get their own tests
- its way to refuse a file: `UnsupportedTagFormatException` gives "Coral cannot write the tags of this file.", with "Save
  in Coral"
- its two tests that use an M4A as the type Coral can't write. They get another type (WMA)

## What changes

A new `Mp4File : ITagFormat` for `.m4a`, `.mp4` and `.alac`. The endpoints stay the same.

- **`.alac`** is the same container under another name, and the scan already takes it. It needs one word in the list.
- **`.mp4`** can be written, but the scan still skips it: a music folder can hold music videos.
- **Raw `.aac`** has no container and so no place for these tags. Coral does not write it and the scan skips it, as now.

### Which atom holds which tag

| Tag | Atoms (a new tag gets the first) |
|---|---|
| Title, artist, album, album artist | `©nam`, `©ART`, `©alb`, `aART` |
| Year, comment | `©day`, `©cmt` |
| Genre | `©gen`. An edit replaces the code in `gnre` with `©gen` |
| Track and disc, each with its total | `trkn`, `disk`: one value for both numbers |
| BPM | `tmpo`, and a freeform `BPM` when the file has one |
| Compilation | `cpil` |
| Label | freeform `LABEL`, `©pub` |
| Catalogue number, key | freeform `CATALOGNUMBER`, `initialkey` |
| UPC | freeform `UPC`, `BARCODE` |
| ISRC | freeform `ISRC`, `©isr`, `ISRC` |
| Composer, grouping, lyrics, copyright, encoder | `©wrt`, `©grp`, `©lyr`, `cprt`, `©too`, under Other tags |

- "Freeform" is a `----` atom of `com.apple.iTunes`. Its key is its name in lower case. One of another app keeps the key
  `----:com.example:mood`. ATL gives the same keys now, so changes already saved in Coral still fit.
- An atom with several values shows them joined, and stays as stored unless it is edited.
- **Read-only, as other apps' data:** Serato (`com.serato.*`), `iTunSMPB`, `iTunNORM`, `Encoding Params`, and every atom
  that isn't UTF-8 text or in the table (`pgap`, `stik`, `cnID`). So ITUNSMPB is no longer a field.
- **Numbers.** `trkn`, `disk`, `tmpo` and `cpil` hold whole numbers.
  - "01" is written as 1, "0174" and "174.0" as 174. A track or disc number of 0 means none in these atoms, so "0" removes it.
  - `ITagFormat` gets `StoredAs(key, value)`: the form in which the file gives a value back. By default it is the value
    itself, so the other formats keep "01". `TagWriter` applies it once, before the write, and the check compares with the
    same value.
  - For a value they can't hold ("A1", BPM 174.5), the file is not changed. The file is fine, so the line names the tag
    ("Copy"), with "Save in Coral". `StoredAs` throws `TagValueException`, and `TagWriteOutcome.ValueLeftOut` carries the
    line.
  - "/12", a total without a number, shows no empty number (`NativeTags.View`). Removing only the track number then passes the
    check, also in an MP3, where it failed.
- **Cover.** `covr` can hold several pictures without types. All count as the cover, so a new cover replaces them all.
- **ISRC in the scan.** ATL reads ISRC only from `©isr`. Most taggers write the freeform one, so the scan reads that too
  when `©isr` is empty. `AtlOverrides` then has to clear the freeform field as well: now it only sets `track.ISRC`, so an ISRC
  removed with "Save in Coral" would come back from the file, and search would find the track by it.

### Writing

`moov` is read into memory. The rest of the file is copied. Only `ilst` is made new, and in it only the edited atoms.

1. The change in size goes into the `free` atom behind `ilst`, else into the one right behind `moov`. The audio stays in
   place.
2. Without enough free space, `moov` grows. When audio stands behind it, every offset in `stco` and `co64` that points
   there moves by the same amount, in every track (chapters are a track too).
3. A tag that shrinks makes `free` larger, by 1 MB at most (`TagSpace`). Without a `free` atom, step 2 applies.
4. A file without tags gets `udta`, `meta` and `ilst` as iTunes makes them.

**Undo** keeps `moov` and the `free` right behind it, as stored. Putting them back gives the same file, byte for byte,
with its old offsets.

**Checks before the swap** are those of `TagWriter`. `AudioDigest` covers everything except `ilst`, `free` and the sizes of
the atoms around them. The containers that Coral adds to a file without tags (`udta`, `meta` and its `hdlr`) count as part
of the tag, so such a file has the same digest before and after a save. An `hdlr` with other bytes than Coral's is still
compared. A chunk offset to audio before `moov` counts from the start of the file, because that audio never moves. An
offset to audio behind `moov` counts from the end of the part that Undo keeps (`moov` and its `free`). So a right save
gives the same digest in both layouts, also when a file has audio on both sides. A wrong offset gives another digest, and
the copy is thrown away. Other apps' atoms and pictures are compared as for the other formats.

### Unusual files

| Form | What happens |
|---|---|
| `moov` before or after the audio, several `mdat`, 64-bit sizes | Written |
| Chapters (Nero `chpl` and QuickTime tracks), `uuid`, `Xtra` | Written, these parts stay |
| `udta` that ends in four zero bytes, `ilst` before `hdlr` | Written |
| AC-3, FLAC or Opus in the file | Written: the codec doesn't matter |
| `mdat` with size 0 ("to the end of the file") | Refused: ATL 7.22 never comes back from reading it |
| `meta` without its version field | Refused: ATL reads no tags there |
| Fragmented (`moof`, `mvex`) | Refused |
| No `moov` or several, more than one `ilst` | Refused |
| `ilst` anywhere but in the first `udta` of `moov`, or of the type `mdta` (`keys`) | Refused: the scan reads it wrong or not at all |
| An atom that goes past its parent or the file; loose bytes between atoms | Refused |
| A chunk offset that points into no `mdat`; a table whose size doesn't fit its count | Refused |
| Audio in another file (`dref`); `saio` or `iloc` (more offsets) | Refused |
| DRM (`drms`, `drmi`, `enca`) | Refused |
| An offset over 4 GB in `stco` | Refused |

## Tried before this plan

A prototype outside the repo does steps 1, 2 and 4 and these refusals. It gave a new title, once short and once of 9000
letters, to the qaac file, ten files from ffmpeg, and the MP4 samples of the mutagen, TagLib and ATL projects.

- Every file it wrote decodes to the same audio (MD5) and has the same chapters. This includes 255 chapters in one file.
- ffprobe and mutagen read the new title. Two exceptions come from the samples: ffprobe doesn't read `ilst` before `hdlr`, and
  mutagen doesn't read `meta` without its version field.
- It refused the cut, fragmented, encrypted and `mdta` files.

The built writer refuses two more kinds than the prototype, both because of ATL: see "Unusual files".

## Copy

| Before | After |
|---|---|
| M4A files can only be saved in Coral. | — |

| — | M4A files can only hold a whole number as BPM. |
| — | M4A files can only hold a number up to 65535 as BPM. |

The new lines name the tag: BPM, track number, total tracks, disc number, total discs or compilation (up to 255). All lines
come from the server. Web, Desktop and iOS have no line of their own about these types.

## Files

- `src/lib/Coral.Services/Tagging/Mp4File.cs`: new
- `src/lib/Coral.Services/Tagging/ITagFormat.cs`: the three file types, `StoredAs` and `TagValueException`
- `src/lib/Coral.Services/Tagging/TagWriter.cs`: uses `StoredAs` before the write and the check
- `src/lib/Coral.Services/Tagging/AtlOverrides.cs`: clears the freeform ISRC
- `src/lib/Coral.Services/Tagging/TagEditService.cs`: `TypeReason` and `OnlyInCoral` go, and the line of a value that
  doesn't fit
- `src/lib/Coral.Services/Indexer/IndexerService.cs` and `ReleaseTags.cs`: the freeform ISRC
- `src/lib/Coral.Services/Tagging/NativeTags.cs`: a total without a number
- `docs/plans/tag-editor.md`: its "Formats" part
- `tests/lib/Coral.Services.Tests/Tagging`: `Mp4FileTests` (new), `TagFixtures`, `TagWriterTests`, `TagEditServiceTests`,
  `AtlOverridesTests`

No API, database or app code changes.

## Tests

With files made by ffmpeg and atoms built in the test:

- AAC and ALAC join `Formats`: change, remove, other apps' data, a bad copy.
- One theory over layouts: `moov` first, last and between two `mdat`, free space in `meta`, behind `moov`, too small and
  none, `co64`, chapters, no tags. Each gets a longer and a shorter tag and a cover. ffmpeg decodes before and after, and
  the audio must match. The test also reads the bytes at every chunk offset itself. After Undo the file is the same byte
  for byte.
- Files without tags (no `udta`, one without `meta`, one that ends in a zero, `meta` without `ilst`): save, the same
  `AudioDigest`, and Undo back to the same bytes.
- Serato data, `iTunSMPB`, `chpl`, `uuid` and an unknown atom stay byte for byte.
- `trkn` and `disk`: only the number, only the total, one removed. `gnre`, `tmpo` with a freeform `BPM`, several values,
  several covers, and the values that don't fit.
- One test for each refused row. The file stays as it was, and "Save in Coral" works.
- `AudioDigest` is the same before and after a save that makes `moov` grow, with the audio before it, behind it and on
  both sides. A copy with one wrong chunk offset fails its check, for audio before `moov` and behind it.
- Track "01", disc "01" and their totals ("012"), BPM "0174" and "174.0": the save works and the file reads 1, 1, 12 and
  174. "0" removes the number and keeps the total. A FLAC and an MP3 keep "01".
- `AtlOverrides`: an ISRC removed or changed only in Coral also clears a freeform ISRC, in any case of its name. After
  "Save in Coral" without the ISRC and a full scan, the track has none and search doesn't find it by the old one
  (`TagEditServiceTests`).
- The scan reads the new values after a save, also the ISRC, and Undo works there (`TagEditServiceTests`).

Only the `Tagging`, `AtlFile`, `ReleaseTags` and the changed indexer tests run in the box. The pull request's checks run the
whole suite.

By hand, on copies, each saved and undone, decoded before and after, and read with **ffprobe and mutagen**: the qaac file and
the samples above, through Coral's own code this time. In the web app: tags, a cover and Undo on an M4A album, and playback
after the save.

**Kinds I have:** qaac (real), ffmpeg, and small samples made by iTunes 10, Nero, FAAC and fdkaac.
**Not here:** a full file bought from iTunes, a Bandcamp download, and a real DRM file. qaac and iTunes don't run in this
Linux box. The pull request will say so. Please test on copies of your own iTunes and Bandcamp files, and open one saved
file in Music or iTunes.

## Open questions

None that block the work. I assumed:

- `.alac` is included. It is the same container.
- `.mp4` and `.aac` stay out of the scan. Adding them is a task of its own.
- A BPM with decimals is refused. Rounding it would write another value than the user typed.

## Size

Planned: about 435 lines of app code. Built: about 610, of which 574 are in `Mp4File.cs`. The parts that took more than
planned are the refusals, the numbers, and reading and writing each kind of value. About 750 lines of tests.

## Next task

**A scan hangs on an MP4 whose last `mdat` has size 0.** ATL 7.22 never comes back from reading it, tried with a made file and
with a sample of the TagLib project. This was so before this task. The scan needs its own check before it gives a file to ATL.
