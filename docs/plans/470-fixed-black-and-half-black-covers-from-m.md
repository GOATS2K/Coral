# 470: Fixed black and half black covers from music on some drives

## Goal

Covers embedded in music files show whole on every drive. Some drives give a file in portions (network shares,
mounted and cloud drives). Today ATL then reads only the first part of the picture, and Coral saves a cover that is
black, or black below the top.

- Every ATL read of a file gets whole reads.
- A picture that doesn't decode completely is never saved.
- Covers that are already broken are fixed once after the update, without a full scan.
- Music files are never changed.

## The cause (checked in ATL 7.22's source)

- `BufferedBinaryReader.Read` (ATL/Utils/BufferedBinaryReader.cs:200-206) stops at the first short read:
  `if (read < toRead || ...) break;`. A `FileStream` on such a drive may return less than asked before the end.
  ATL also calls `Stream.Read` directly in many readers. In 7.22, ID3v2 (MP3) pictures come back cut; FLAC and MP4
  pictures are copied with a loop of ATL's own and come back whole (seen in the tests).
- `ArtworkImage.Decode` calls `SKBitmap.Decode(codec)`. It returns a bitmap for `SKCodecResult.IncompleteInput`
  too, with the missing rows black. `SaveAsJpeg` saves it, and the saved original is a whole JPEG from then on.

## What else ATL does that the fix must respect

- `new Track(path)` opens a `FileStream` per read (`FileShare.Read`, `Settings.FileBufferSize`,
  `FileOptions.RandomAccess`) and closes it. ATL catches every exception in `AudioDataManager.ReadFromFile`. A file
  that can't be opened gives an empty track and no exception.
- Pictures load lazily. `Track.EmbeddedPictures` calls `Update(onlyReadEmbeddedPictures: true)`, which opens the
  file again (path mode) or reads the given stream again from its start (stream mode). So a stream given to ATL must
  stay usable after the constructor.
- `new Track(stream, ".flac")` picks the reader by extension, exactly as the path does (`getFormatsFromPath`). It
  does not fall back to sniffing the content when that reader fails; the path constructor does (`AudioFileIO`, lines
  47-65). `Track(stream, "")` sniffs.
- In stream mode `Track.Path` is `"in-memory"`, and its setter is private. Coral uses `track.Path` everywhere
  (album folders, artwork, file paths in the database).

## What changes

### 1. One helper for every ATL read: `AtlFile` (src/lib/Coral.Services/Indexer/AtlFile.cs)

- `AtlFile.Read(string path) → ATL.Track`, used in place of each `new ATL.Track(path)` in src:
  - `IndexerService.ReadTracksInDirectory` (IndexerService.cs:1347)
  - `IndexerService.OtherDiscFolders` (IndexerService.cs:433)
  - `ReadKeyAndBpmTags` (DataMigrations/ReadKeyAndBpmTags.cs:53)
  - the new cover repair below
- `WholeReadFile : Stream` (same file, read-only):
  - Opens the `FileStream` on first use, with ATL's own options (`FileShare.Read`, `Settings.FileBufferSize`,
    `FileOptions.RandomAccess`), so an open error happens inside ATL and is caught there as today.
  - `Read` loops until it has the asked count or the inner read returns 0 (the end). `Seek`, `Position` and
    `Length` pass through. Write calls throw `NotSupportedException`.
  - `Release()` closes the inner file. The next ATL read opens it again. The helper calls it after the constructor,
    so no file stays open between reads.
- After the read, the helper sets `Track.Path` to the real path through the property's private setter (a delegate
  made by reflection, with a comment why). A stream-read track gets no title from its file name, so the helper fills
  it as ATL does (`Settings.UseFileNameWhenNoTitle`). Tests fail if an ATL update breaks either.
- When no reader for the extension read the file, the helper reads once more with an empty MIME type, so ATL sniffs
  the content, as the path constructor does. "No reader" is the unknown format, or, for an extension with two
  formats (.dsf: DSF, then PSF), the second one.
- A file ATL can't read at all (missing, not audio) is read with `new ATL.Track(path)` as today: a stream-read track
  of an unknown format has no MIME type, and its lazy picture read throws.
- Pictures: `AlbumArtworkSource.Picture` reads `EmbeddedPictures` and then calls `AtlFile.Release(track)`, so the
  lazy picture read doesn't leave the file open. `Release` takes the stream from ATL's private `stream` field
  (reflection, as for the path).
- `ReadByte` is forwarded to the file (Stream's own makes a new array per byte).
- Speed: the same buffer and options as ATL, and one extra loop that only runs on a short read. A full read of every
  file is never added, and pictures stay lazy.

### 2. `ArtworkImage` refuses an incomplete picture (src/lib/Coral.Services/ArtworkImage.cs)

- `Decode` allocates the bitmap from `codec.Info` and calls `codec.GetPixels`. Any result other than `Success`
  throws `InvalidDataException`. This covers embedded pictures and folder images alike (thumbnails and colours use
  the same `Decode`).
- `ArtworkService.ExtractEmbeddedArtwork` already turns that into a warning and `null`.

### 3. The album tries its next track (src/lib/Coral.Services/Indexer/IndexerService.cs, AlbumArtworkSource.cs)

- `PickArtwork` today extracts only the first track with a picture. It will go through the tracks with a picture in
  album order and take the first one that extracts.
- The folder image keeps its place in the order of today. In a folder that is one album it comes first. Elsewhere
  (Downloads) it is never used. When nothing works, the album has no cover.

### 4. Fix covers that are already broken: `CoverRepair` and data migration `2026_12_23_02_RepairCutCovers`

(src/lib/Coral.Services/Indexer/CoverRepair.cs; src/lib/Coral.Services/DataMigrations/RepairCutCovers.cs, found by
`DataMigrationRunner.Discover` like the others. `2026_12_23_01` is taken by DateFirstScanAlbums.)

- Albums: those with artwork whose original is in `ExtractedArtwork` (copies Coral made; folder images used in place
  are skipped).
- The saved cover is looked at first (`ArtworkImage.BlackAtBottom`: its last row, at 32 rows, is black). A cut cover
  always is, so every other cover is kept without opening a music file or touching the music drive. On the test
  library this leaves 2 of 25 covers.
- For each cover that is black at the bottom, its album's tracks in album order (disc, then track number), only files
  that exist.
- No file there (a drive that is off): the album keeps its cover and goes on a list (only covers that are black at the
  bottom get this far), `cover-checks.txt` in the data
  folder (one album id per line). At the end of every scan, `IndexerService.FinalizeIndexing` calls
  `CoverRepair.CheckPending`: it checks the albums on the list again, and keeps only those whose files are still
  missing. The file is deleted when the list is empty. This check never fails a scan: an error (the list can't be
  read or written, the database) is logged, and the next scan tries again.
- No image library (SkiaSharp can't load, e.g. a missing libfontconfig): nothing can be checked, so every cover from
  `ExtractedArtwork` goes on the same list. The migration is done, and the first scan that can read images checks
  them. Throwing instead would hold back every later migration on that server. Scans wait for the data migrations and run one at a time, so
  the list has one owner (no lock).
- The first track whose picture (read with `AtlFile`) decodes completely is the reference. With none, keep the cover.
- New `ArtworkImage.LooksCut(string savedPath, byte[] picture)`. Both must have the same size. Both are decoded and
  scaled to 32×32 rows. The saved cover looks cut when:
  - its first k rows match the reference (mean difference per channel at most 16 of 255),
  - the two rows after them are free (scaling blurs where the picture stops),
  - every row below those is black in the saved cover (its brightest channel's mean at most 10), and
  - the reference shows something in at least one of those rows (a mean of 24 or more). So a cover with a black
    border or a dark lower part is fixed when it was cut, and kept when it is whole.
  With k = 0 the whole cover is black. A JPEG saved again at quality 75 is not cut: all its rows match. A cover from
  another picture is not cut, because its top doesn't match.
- An all-black cover (`ArtworkImage.AllBlack`: no pixel above 8 of 255) also counts as cut, whatever its size, when a
  track has a picture. It can be a copy of a black folder image (section 6).
- The cover looks cut: replace it. Every other result keeps the cover. This keeps a folder cover that Coral copied
  into `ExtractedArtwork`, also when the folder image has been moved or deleted since, and a cover from another
  track of the album.
- The new cover is made the same way a scan makes it: `ExtractEmbeddedArtwork`, `ProcessArtworksParallel`. The old
  row is removed and the new one added in one save, and only then are the old files deleted (`ArtworkService.DeleteFiles`,
  split out of `DeleteArtwork`).
- Idempotent: a second run finds no cover that looks cut. It only reads music files.

### 5. Copy (log lines and the migration's name)

| Where | Before | After |
| --- | --- | --- |
| `ArtworkImage.Decode`, incomplete picture | — | `Part of {what} is missing` |
| Migration description | — | `Fix covers that are black or cut off` |
| Repair, one album skipped | — | `Couldn't check the cover of {Album}: {Reason}` |
| Repair, one cover fixed | — | `Fixed the cover of {Album} from {File}` |
| Repair at a scan's end, an error | — | `Couldn't check the covers that wait: {Reason}` |
| Repair, no image library | — | `Can't check covers now. {Count} covers wait for a scan that can read images` |
| Repair, the end | — | `Checked {Count} covers: {Fixed} fixed, {Skipped} skipped, {Missing} wait for their files. Read {Files} music files.` |

`{what}` is "the embedded picture" or the image's path, as in the messages of today. The existing warning
"Couldn't read the picture embedded in {Track}: {Reason}" stays and shows the new reason.

### 6. Black folder images (added 26 Dec 2026)

A tester's library had 94 covers that were the same all-black 200x200 JPEG, copied from the albums' folders. In a folder
that is one album, `PickArtwork` now treats an all-black folder image as no image, so the tracks' pictures are used. An
album with no other picture has no cover. The repair above fixes the covers saved before.

## Files

- new `src/lib/Coral.Services/Indexer/AtlFile.cs` (helper and `WholeReadFile`)
- `src/lib/Coral.Services/Indexer/IndexerService.cs` (two reads, `PickArtwork`)
- `src/lib/Coral.Services/Indexer/AlbumArtworkSource.cs` (`Picture` releases the file, tracks with a picture in order)
- `src/lib/Coral.Services/ArtworkImage.cs` (`Decode`, `LooksCut`)
- `src/lib/Coral.Services/DataMigrations/ReadKeyAndBpmTags.cs` (uses the helper)
- new `src/lib/Coral.Services/Indexer/CoverRepair.cs` (the check, the list of albums that wait)
- new `src/lib/Coral.Services/DataMigrations/RepairCutCovers.cs`
- `src/lib/Coral.Services/ArtworkService.cs` (`DeleteFiles`)
- new tests in `tests/lib/Coral.Services.Tests` (below)

No API, DTO, database schema or config change, so no openapi.json, client or config version change.

## Tests (tests/lib/Coral.Services.Tests)

Fixtures are made in the test's temp folder: a tone as MP3, FLAC and M4A (ffmpeg, as `Ffmpeg.cs` does today) with
an embedded noise JPEG of about 300 KB. Test copies only; nothing in tests/Content or /music is written.

- `PortionStream` (test helper): a read-only file stream whose `Read` returns at most N bytes.
- `AtlFileTests`, for MP3, FLAC and M4A and for portions of 4 KB and 64 KB:
  - Without the wrapper the MP3 picture comes back short (this proves the test reproduces the bug; ATL 7.22 reads
    FLAC and M4A pictures whole on its own).
  - With `WholeReadFile` over `PortionStream`, the picture bytes equal the ones ffmpeg embedded.
  - `AtlFile.Read(path)` gives the same title, artist, album, track and disc numbers, duration, bitrate, sample
    rate, format, codec (`AtlCodec`) and key/BPM tags as `new ATL.Track(path)`, and `Path` is the real path. This runs
    over every file in tests/Content and over each extension in `DirectoryScanner`'s list that ATL can read (a fixture
    per format, DSF and DFF), FLACs named `.mp3`, `.alac` and `.dsf` (the sniffing fallback), random bytes named
    `.mp3`, `.flac` and `.dsf`, and a missing file (an empty track, as ATL's).
  - After `Read` and after `Picture`, the file can be opened with `FileShare.None` (no handle left open).
- `ArtworkImageTests`: a JPEG cut at half its length is refused by `SaveAsJpeg` and `ProminentColors`. The whole one
  passes. `LooksCut` is true for covers saved from the first 15, 50 and 85 % of a picture's bytes (the way old Coral
  saved them), for an all-black cover, and for a cut cover with a black border on all sides. It is false for the same
  JPEG saved again at quality 75, for a whole cover with a black border, for a whole cover that is really black below
  the middle, for a different picture, and for another size.
- `IndexerServiceTests`: an album whose first track has a cut picture gets the second track's picture. An album
  where every picture is cut and there is no folder image has no cover.
- `IndexerServiceTests.RepairCutCovers_*`: a black-bottomed cover is replaced with the whole one, and a second run
  keeps it. A good cover stays (same Artwork id). A cover from a folder image stays, also when the folder image has
  been deleted. An album whose files are missing keeps its cover and goes on the list; once the files are back, the
  next scan fixes it and the list is gone. A cover whose last row shows something opens no music file: with its
  folder moved away it is kept, stays off the list, and the log says "Read 0 music files". Without the image library, every cover waits on the list, and the next
  scan with it fixes the cut one.

Checks outside the tests:
- Speed: time `new ATL.Track(path)` and `AtlFile.Read(path)` over every file in /music (two runs each, the order
  swapped), and show the numbers.
- End to end: `.kiruna/scratch-api.sh` on the test library, then break one album's saved original (paint its bottom
  half black), start again, and check that the migration fixes it and leaves the other covers alone.

## Open questions

- A broken folder image in a one-album folder still wins over the tracks, as today, and the album then has no
  cover. Trying the tracks after it would need the folder image decoded at pick time. Out of scope unless you want it.
- Setting `Track.Path` and releasing the file need reflection on ATL's private members. The other way is our own type in place of `ATL.Track`
  in all of the indexer, a much bigger change. I'll use reflection, with a test that guards it.
