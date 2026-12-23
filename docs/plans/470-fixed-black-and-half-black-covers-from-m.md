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
- After the read, the helper sets `Track.Path` to the real path through the property's private setter (reflection,
  one line, with a comment why). A test fails if an ATL update breaks it.
- When the reader picked by extension finds nothing (the track's format is unknown), the helper reads once more with
  an empty MIME type, so ATL sniffs the content, as the path constructor does.
- Pictures: `AlbumArtworkSource.Picture` reads `EmbeddedPictures` and then calls `AtlFile.Release(track)`, so the
  lazy picture read doesn't leave the file open. The helper finds the track's stream in a
  `ConditionalWeakTable<Track, WholeReadFile>` (thread-safe, no lock, gone with the track).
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

### 4. Fix covers that are already broken: data migration `2026_12_23_01_RepairCutCovers`

(src/lib/Coral.Services/DataMigrations/RepairCutCovers.cs, registered next to the other migrations)

- Albums: those with artwork whose original is in `ExtractedArtwork` (copies Coral made; folder images used in place
  are skipped).
- For each album, its tracks in album order (disc, then track number), only files that exist. With no file there
  (a drive that is offline) the album is skipped and keeps its cover.
- The first track whose picture (read with `AtlFile`) decodes completely is the reference. With none, keep the cover.
- New `ArtworkImage.LooksCut(string savedPath, byte[] picture)`. Both are decoded and scaled to 32×32. The saved
  cover looks cut when there is a row k (0 to 31) where:
  - every row from k down is near black in the saved cover, and not near black in the reference, and
  - every row above k matches the reference (small mean difference per channel). With k = 0 the whole cover is black.
  A JPEG saved again at quality 75 is not cut. A cover from another picture is not cut either, because its top
  doesn't match. The thresholds come from the tests.
- The cover looks cut: replace it. Every other result keeps the cover. This keeps a folder cover that Coral copied
  into `ExtractedArtwork`, also when the folder image has been moved or deleted since, and a cover from another
  track of the album.
- The new cover is made the same way a scan makes it: `ExtractEmbeddedArtwork`, `ProcessArtworksParallel`,
  then `DeleteArtwork` for the old one. The old cover is deleted only once the new one is saved.
- Idempotent: a second run finds no cover that looks cut. It only reads music files.

### 5. Copy (log lines and the migration's name)

| Where | Before | After |
| --- | --- | --- |
| `ArtworkImage.Decode`, incomplete picture | — | `Part of {what} is missing` |
| Migration description | — | `Fix covers that are black or cut off` |
| Migration, one album skipped | — | `Couldn't check the cover of {Album}: {Reason}` |
| Migration, the end | — | `Checked {Count} covers: {Fixed} fixed, {Skipped} skipped` |

`{what}` is "the embedded picture" or the image's path, as in the messages of today. The existing warning
"Couldn't read the picture embedded in {Track}: {Reason}" stays and shows the new reason.

## Files

- new `src/lib/Coral.Services/Indexer/AtlFile.cs` (helper and `WholeReadFile`)
- `src/lib/Coral.Services/Indexer/IndexerService.cs` (two reads, `PickArtwork`)
- `src/lib/Coral.Services/Indexer/AlbumArtworkSource.cs` (`Picture` releases the file, tracks with a picture in order)
- `src/lib/Coral.Services/ArtworkImage.cs` (`Decode`, `LooksCut`)
- `src/lib/Coral.Services/DataMigrations/ReadKeyAndBpmTags.cs` (uses the helper)
- new `src/lib/Coral.Services/DataMigrations/RepairCutCovers.cs` and its registration
- new tests in `tests/lib/Coral.Services.Tests` (below)

No API, DTO, database schema or config change, so no openapi.json, client or config version change.

## Tests (tests/lib/Coral.Services.Tests)

Fixtures are made in the test's temp folder: a tone as MP3, FLAC and M4A (ffmpeg, as `Ffmpeg.cs` does today) with
an embedded noise JPEG of about 300 KB. Test copies only; nothing in tests/Content or /music is written.

- `PortionStream` (test helper): a read-only file stream whose `Read` returns at most N bytes.
- `AtlFileTests`, for each format and for portions of 4 KB and 64 KB:
  - Without the wrapper the picture comes back short (this proves the test reproduces the bug).
  - With `WholeReadFile` over `PortionStream`, the picture bytes equal the ones ffmpeg embedded.
  - `AtlFile.Read(path)` gives the same title, artist, album, track and disc numbers, duration, bitrate, sample
    rate, format, codec (`AtlCodec`) and key/BPM tags as `new ATL.Track(path)`, and `Path` is the real path. This runs
    over every file in tests/Content and over each extension in `DirectoryScanner`'s list that ATL can read (a fixture
    per format), plus a FLAC with a `.mp3` name (the sniffing fallback) and a missing file (empty track, no throw).
  - After `Read` and after `Picture`, the file can be opened with `FileShare.None` (no handle left open).
- `ArtworkImageTests`: a JPEG cut at half its length is refused by `SaveAsJpeg` and `ProminentColors`. The whole one
  passes. `LooksCut` is true for a cover with black rows below a matching top and for an all-black cover. It is
  false for the same JPEG saved again at quality 75, for a different picture, and for a reference that is itself
  black at the bottom.
- `IndexerServiceTests`: an album whose first track has a cut picture gets the second track's picture. An album
  where every picture is cut and there is no folder image has no cover.
- `RepairCutCoversTests`: a black-bottomed cover is replaced with the whole one. A good cover stays (same Artwork id).
  A cover from a folder image stays, also when the folder image has been deleted (a copy in `ExtractedArtwork`
  that differs from the tracks' picture). An album whose files are missing keeps its cover. A second run changes nothing.

Checks outside the tests:
- Speed: time `new ATL.Track(path)` and `AtlFile.Read(path)` over every file in /music (two runs each, the order
  swapped), and show the numbers.
- End to end: `.kiruna/scratch-api.sh` on the test library, then break one album's saved original (paint its bottom
  half black), start again, and check that the migration fixes it and leaves the other covers alone.

## Open questions

- Albums on a drive that is offline when the migration runs keep their broken cover. A migration runs once, so they
  are fixed only by a later change of their files. I'll leave it like this unless you want a retry on a later start.
- A broken folder image in a one-album folder still wins over the tracks, as today, and the album then has no
  cover. Trying the tracks after it would need the folder image decoded at pick time. Out of scope unless you want it.
- Setting `Track.Path` needs reflection on a private setter. The other way is our own type in place of `ATL.Track`
  in all of the indexer, a much bigger change. I'll use reflection, with a test that guards it.
