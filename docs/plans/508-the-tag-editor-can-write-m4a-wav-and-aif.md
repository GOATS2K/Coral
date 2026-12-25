# 508: The tag editor can write M4A, WAV and AIFF files

## In the app now

**The tag editor (#463) is not in main yet.** It is only on `kiruna/463-added-a-tag-editor-fix-titles-artists-al`
(be1f2625). Main has no "Edit tags". I ran that branch on a copy of the test music:

- An MP3 saved from the web app's editor: "Saved 1 file." with Undo.
- The M4A in the same folder, a WAV and an AIFF, asked through the API: not writable, "M4A files can only be saved in
  Coral." (WAV, AIFF). A save of the M4A's title answered "not saved", with "Save in Coral" on offer. The file kept
  every byte.
- For these types the editor shows what ATL reads. That view shows a Serato play count as a normal tag, and for a WAV
  also Serato's binary overview.

## Goal

The editor writes M4A, WAV and AIFF with #463's promises:
- The audio never changes by a bit.
- Everything that wasn't edited stays byte for byte.
- A kill leaves the old or the new file.
- Undo puts the exact old bytes back.

## Order

1. **#463 is merged first.** No code starts before that: on top of its branch, this pull request would hold its
   19,000 lines too. Then main is merged into this branch.
2. **This branch is M4A only.** WAV and AIFF follow as a pull request each, with their sections below as the plan.

#463 already has the copy, check, swap, journal, recovery and Undo (`TagWriter`, `TagSteps`). A new format is one
class behind `ITagFormat`. No screen, endpoint, DTO or setting changes.

## M4A (this pull request)

`Tagging/Mp4File.cs`, with `Mp4Boxes.cs` for the box tree.

### Which bytes change

Only the edited items of `moov/udta/meta/ilst`, the sizes of the boxes around it, `free` boxes, and chunk offsets when
the audio moves. The box tree keeps raw bytes and unknown boxes as they are: `chpl` and chapter tracks, iTunSMPB,
Serato's `----` items, boxes with unprintable names, a `meta` without its version field (QuickTime), items in any order.

### Where the audio goes

1. The change fits a `free` box next to `ilst`, or the top-level `free` before `mdat`: the audio stays in place. The
   real test file has 136 bytes in the first and 4,096 in the second.
2. `moov` is after the audio: it grows, and nothing else moves.
3. Else the audio moves by some bytes. Every `stco` and `co64` entry of **every track** (chapters have their own) that
   points behind the change moves by the same number.

A `free` box is 0 or at least 8 bytes. A rest of 1 to 7 bytes counts as "does not fit". Room over 1 MB after a removed
cover is given back, as in #463.

### Left out

These keep "Save in Coral":
- fragmented files (`moof`, `mvex`, `sidx`)
- a compressed `moov`, two `moov` boxes, or two `ilst` boxes
- boxes with file positions Coral does not move (`iloc`, `saio`)
- audio in another file
- a 32-bit offset that would pass 4 GB
- a box longer than its parent

### Tag names

| Coral | M4A |
|---|---|
| title, artist, album, album artist | `©nam`, `©ART`, `©alb`, `aART` |
| year, genre, comment | `©day`, `©gen` (also reads `gnre`), `©cmt` |
| track and total, disc and total | `trkn`, `disk` |
| BPM, compilation | `tmpo`, `cpil` |
| label, catalogue number, UPC, ISRC, key | `----:com.apple.iTunes:` LABEL, CATALOGNUMBER, UPC, ISRC, initialkey |

- The other spellings #475 reads count as the same tag, in any case ("label", "PUBLISHER", "CATALOG", "BARCODE").
  A tag in the file keeps its own name. Two names for one tag both get the new value.
- A changed `gnre` becomes `©gen`.
- `tmpo` holds whole numbers. The real file has `tmpo` and a `bpm` text item. "174.5" writes 175 into `tmpo` and the
  exact value into the text item. The editor then shows 174.5 alone.
- Track, total, disc and BPM must be numbers in M4A. "A1" is refused for that file, with a reason (see Copy).
- The first picture in `covr` is the cover. The others stay.
- Items of other apps (`com.serato.dj` and the like) are read-only lines, all of them, also the play count.

### Undo and checks

- **Kept for Undo:** every byte of the file outside the contents of `mdat`, and the length of each `mdat`. Undo puts
  the audio back between them, so the old file returns byte for byte, also after the audio moved.
- **The audio's digest** covers the contents of every `mdat`.
- **Two checks more on the copy**, before the swap: each chunk of each track points at the same place inside the same
  `mdat` as before; every box outside `ilst` is unchanged apart from its size, `free` and the offsets.
  `ITagFormat` gets one new method for this (`SameRest`). The other formats answer true.

## WAV (next pull request)

### What other programs read

| Program | ID3 chunk | LIST/INFO | How I know |
|---|---|---|---|
| Serato | yes | – | Seen: both WAV files in the test music have Serato's cue points, key and BPM in an `id3 ` chunk (ID3v2.3), and no INFO |
| rekordbox | no | yes | Import tests by [CrateEdit](https://github.com/thomaswening/CrateEdit/pull/18) and [sc-digger](https://github.com/tripitest-art/sc-digger/issues/27); [rbxport](https://github.com/chrisle/rbxport/pull/231) studied 7.2.19. No official page found |
| Windows Explorer | unclear | yes | [Mp3tag's forum](https://community.mp3tag.de/t/about-tagging-wav-files/48164) and [Audacity's list](https://sourceforge.net/p/audacity/mailman/message/31251096/); [one table](https://github.com/Borewit/music-metadata/wiki/RIFF-WAVE) says the opposite |
| Mixed In Key | probably | not found | Its [forum](http://community.mixedinkey.com/Topics/9080/mik-5-mac-serato-2-0-wav-aiff) is old and contradicts itself |
| Coral (ATL) | yes, first | yes, second | ATL's source |

The task guessed that rekordbox reads ID3 from a WAV. The tests say it reads INFO only.

### Decision: both

This is clear enough to need no question. One chunk alone always leaves Serato or rekordbox without the tags.

- An edit goes into the ID3 chunk and into INFO, when INFO has a place for it: title, artist, album, genre, comment,
  date and track number. Label, key, BPM and cover go into ID3 only.
- A missing chunk is made after the audio: LIST first, then `id3 `. It starts with the file's own values from the other
  chunk, so rekordbox does not show a title without its artist.
- An INFO value the user did not edit stays, also when it differs from ID3. The editor shows ID3 first, as the scan does.
- INFO text is UTF-8, which rekordbox reads. Windows may show other letters than A to Z wrong.
- A new ID3 chunk is version 2.3, as Serato writes it. An existing one keeps its version and the case of its name.
- **Nonsense track numbers** (not a number, or above 9999, as in #475): the editor shows an empty field. Coral never
  copies the value into another chunk. A save of another tag leaves the old bytes alone, and a new number replaces it
  in both chunks.

### Bytes

- Every other chunk is copied in its place, with its pad byte: bext, cue, smpl, LIST/adtl, acid, iXML, unknown ones.
- WAV has no file positions inside, so a LIST in front of the audio may grow where it is.
- RF64 and BW64: the sizes in `ds64` change. A RIFF file that would pass 4 GB is left out. Audio is always streamed,
  never held in memory.
- Two ID3 or two INFO chunks, a chunk past the end of the file, or a wrong RIFF size: left out.
- Undo keeps every byte outside the `data` contents.
- `Mp3File` is split: its ID3 frames go to `Id3Tag.cs`, which MP3, WAV and AIFF share. MP3's own tests stay as they are.

## AIFF (last pull request)

- Tags go into the `ID3 ` chunk (rbxport names it as rekordbox's source for AIFF too). A `NAME` or `AUTH` chunk that is
  already there gets the new title or artist.
- `COMM`, `SSND`, `MARK`, `INST`, `COMT`, `APPL` and unknown chunks stay as they are. AIFC works the same way.
- AIFF ends at 4 GB: a file that would pass it is left out.

## Copy

| Where | Before → after |
|---|---|
| Reason, M4A pull request | "M4A files can only be saved in Coral." → goes |
| Reason, WAV and AIFF pull requests | "WAV files can only be saved in Coral.", "AIFF files can only be saved in Coral." → go |
| Reason for "A1" as a track number in M4A | — → "M4A files need a number here." |

## Files (M4A)

- `src/lib/Coral.Services/Tagging/Mp4File.cs`, `Mp4Boxes.cs` (new)
- `Tagging/ITagFormat.cs`: `.m4a` and `SameRest`. `TagWriter.cs`: calls it, and the reason for a value that must be a
  number. `TagEditService.cs`: the reasons.
- `tests/lib/Coral.Services.Tests/Tagging/`: `Mp4FileTests.cs` (new), M4A in `TagFixtures.cs`, `TagWriterTests.cs` and
  the step test in `TagEditServiceTests.cs`

## How it will be tested

All on copies. The test music is read-only.

- **In the repo, with files ffmpeg makes:** AAC and ALAC, `moov` first and last, with chapters, cover, Serato-like
  items and an unknown box. Each one: a small edit that fits, one that does not, each number type, cover added,
  replaced and removed, then Undo with every byte compared.
- **Offsets:** growth of 1 byte up to 2 MB, `stco` and `co64`, two tracks. A deliberately wrong offset must fail the check.
- **Kills:** M4A joins #463's test that stops every step of a save and of its Undo.
- **Left-out forms:** each says so and keeps every byte.
- **Independent readers:** ffmpeg hashes the audio packets before and after, and decodes the whole file. mutagen reads
  every tag, chapter and picture. ATL reads the copy in every save already.
- **Files from different programs:** the qaac and Serato M4A from the test music, and the 27 M4A, M4B and MP4 test files of
  mutagen and TagLib (Nero chapters, Opus and FLAC audio, damaged and fragmented ones). They stay out of the repo.
- **In the app:** the branch's server on a copy of the music. Edit, play while saving, Undo, rescan, in the web app.
- **WAV and AIFF:** the same list, with bext, cue, smpl, acid and iXML chunks, RF64, a sparse file over 4 GB, and
  mutagen and TagLib's WAV and AIFF files.
- I cannot run rekordbox, Serato, Mixed In Key, iTunes or Windows Explorer here. Each pull request lists what to open
  there once.

## Assumptions

- `.m4b` and `.mp4` are left out: the scan does not read them.
- An M4A over 4 GB is rare enough to leave out.

## Open questions

1. **More of your own files?** The test music has 1 M4A and 2 WAV files, both WAV files from Serato. Copies of a
   master from Ableton, a store M4A (iTunes, Beatport, Bandcamp) and a file rekordbox has touched would test more than
   made files can. The work can start without them. I found no public example of Ableton's track number.
2. **INFO or ID3 for WAV:** both, as above, unless you say otherwise. It is decided before the WAV pull request.
