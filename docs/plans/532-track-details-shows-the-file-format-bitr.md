# 532: Track details shows the file: format, bitrate, sample rate, size and filename

## In the app now

I opened the web app on the test library (`http://coral:5000`) at 1280 × 800 and on a phone size.

- "BOOTLEGGERS-DELIGHT-VOL-5" lists "Modjo - Lady (Satl Bootleg)" twice. One is a 158 kbps AAC file (7 MB), the other a
  320 kbps MP3 (14 MB). The two rows look the same. Track details shows key, BPM and mood for both, and nothing about
  the file.
- The API already sends the codec, bitrate, sample rate, bit depth and channels with every track (`format`). The size and
  the filename are in the database only.
- `GET /api/tracks/{id}/file` gives the full path. It is for admins only (Show in Explorer in the desktop app).
- I also signed in as a user who isn't an admin. `POST /api/scan` and `GET /api/scan/active` gave that user the music
  folder's path (`"libraryName": "/music"`). See Open questions.

## Goal

- Track details has a File section, last in the dialog: format, bitrate, sample rate, bit depth, channels, size and the
  full filename. Admins also see the folder.
- FLAC files also show the MD5 checksum of the uncompressed audio, as foobar does. Every signed-in user sees it.
- The longest filename in the test library (96 characters) fits on one line on big screens. The folder can wrap.
- The format says "Lossless" or "Lossy".
- A value Coral doesn't know has no row.
- The folder and the full path never leave the server for a user who isn't an admin.
- Track lists stay as they are: no new field, no new join.

## What changes

### Server

- New `GET /api/tracks/{trackId}/file-info` for every signed-in user. It answers `TrackFileInfoDto`:
  `fileName`, `sizeInBytes`, `audioMd5`, and `folder` (null unless the user is an admin).
- `audioMd5` is read from the FLAC file's header (STREAMINFO, also after an ID3 tag) when Track details opens: 32 capital
  letters and digits. No database change and no new scan. All 283 FLAC files in the test library have one. It is null for
  other formats, for an all-zero MD5 (the encoder wrote none), and for a file that can't be read.
- A slow drive must not hold up the server. Each MD5 read has its own thread, outside the pool that answers requests, and
  at most 4 run at once. A request waits 2 seconds at most, then `audioMd5` is null and the rest is answered.
- The role is read from the database on each request, as `AdminOnly` does, so a role change counts at once.
- 404 "This track isn’t in the library." for an unknown track, as `/file` does.
- One query for one track, only when Track details opens. It selects the path, the size and
  the codec, nothing else.
- `/file` stays as it is, admins only. Opening it to everyone would make its `path` optional, which breaks the desktop app.
- The format is not in the answer. Every app has it with the track.

### Web

- `TrackDetails.tsx`: the File section. Format to channels show at once. Size, Audio MD5, filename and folder
  follow from the request. When it fails or the app is offline, those rows are left out.
- The title, × and the track's name stay in place and the lists scroll under them. The dialog is taller than an 800 px
  window now. Format and bitrate show without scrolling.
- The order at the end is Size, Audio MD5, Filename, Folder, so the rows that can wrap are together.
- The dialog is 720 px wide on big screens (it was 420), as the tracklist dialog is. On phones, and for even longer
  filenames, the filename still wraps so all of it shows.
- `lib/audioFormat.ts`: the codec names, the lossless list (moved from `player/stream.ts`) and the text of each value.

The design is in this commit. Its query has no request yet. For the screenshots I put real values from the test
library's database in the query cache.

### Copy

| Where | Before → after |
|---|---|
| Section label | — → File |
| Row | — → Format: "FLAC · Lossless", "MP3 · Lossy", "AAC · Lossy" |
| Row | — → Bitrate: "935 kbps" |
| Row | — → Sample rate: "44.1kHz", with every digit: "22.05kHz", "11.025kHz" |
| Row | — → Bit depth: "16-bit" |
| Row | — → Channels: "Mono", "Stereo", or the number ("6") |
| Row | — → Size: "32 MB" |
| Row, FLAC only | — → Audio MD5: "6EB5A6A61A7B57189FDC0D287554E09F" |
| Row | — → Filename: the full name |
| Row, admins only | — → Folder: the folder's full path |

"44.1kHz" has no space because Download quality writes it so in the desktop and iPhone apps. Codec names: FLAC, ALAC, MP3,
AAC, PCM, Opus, Vorbis, WavPack, APE, DSD, WMA. Any other codec shows in capitals.

## Files

- `src/lib/Coral.Dto/Models/TrackFileInfoDto.cs` (new)
- `src/lib/Coral.Services/LibraryService.cs` (and `ILibraryService`): the query
- `src/lib/Coral.Services/FlacHeader.cs` (new): reads the MD5 from a FLAC file's header
- `src/lib/Coral.Services/AudioMd5Reader.cs` (new): the thread, the limit of 4 and the 2 seconds
- `src/lib/Coral.Services/Models/TrackFile.cs` (new): the path, size and codec the query gives
- `src/server/Coral.Api/Controllers/TracksController.cs`: the endpoint. `ServiceCollectionExtensions.cs`: the reader
- Written by the build and the scripts: `openapi.json`, `schema.d.ts`, Desktop's `Models.g.cs`
- `src/clients/Coral.Web/src/ui/TrackDetails.tsx`, `src/lib/audioFormat.ts` (new), `src/player/stream.ts`,
  `src/api/queries.ts`, `src/index.css`
- `docs/design/web/README.md`: the File section, the dialog's width, and the exception to "No file specs in the UI"

## How I will test it

- **Server** (`TrackFileControllerTests`): an admin gets the folder. A user gets `folder: null`, and the whole JSON answer
  holds no part of the path but the filename. A user who was an admin until a moment ago gets none. An unknown track is 404.
- **Audio MD5** (`tests/lib/Coral.Services.Tests/FlacHeaderTests.cs`): a FLAC file, one with an ID3 tag before it, an
  all-zero MD5, a file that is cut short, and a missing file. MP3 and AAC files give null.
- **A slow drive** (`AudioMd5ReaderTests.cs`): a read that never answers gives null after the limit, 20 requests start no
  more than the allowed reads, and reads work again when the drive answers.
- **Audio MD5 on the test library:** "Ascent (feat. Linguistics & Charlie P)" gives `6EB5A6A61A7B57189FDC0D287554E09F` and
  "Music Talks" gives `39B7A18C4BFC02DC258FCE48502804EB`, the values from the user.
- **Real API:** the branch's server on a copy of the test library, signed in as an admin and as a user. `/file` is still
  403 for the user. The album and track list answers have the same bytes as on main.
- **Web unit tests** (`tests/clients/Coral.Web.Tests/audioFormat.test.ts`): every codec's name and Lossless or Lossy, 11.025,
  22.05, 44.1, 48, 88.2 and 96 kHz with every digit, mono, stereo and 6 channels, unknown values.
- **Web browser tests** (`e2e/track-file.spec.ts`, phone and desktop size): FLAC, MP3, AAC, a 255-character filename with
  no spaces, admin and user, a failed request, no Audio MD5 row for MP3 and AAC. At 1280 px a 96-character filename is on
  one line. At phone size it wraps with no sideways scroll. Also scrolling with the mouse and the keyboard with × still in view. The
  scrolling test also runs in Firefox. `key-bpm.spec.ts` changes, because the dialog has more rows.
- **Look at it** in Chromium and Firefox, dark and light. ESLint, and the server's tests.

## Open questions

- **A path that other API answers give today.** Any signed-in user can start a scan and read its progress, and both answers
  have the music folder's path. This is older than this task and isn't in Track details. I plan to leave it out here and
  fix it on its own (first under Next tasks). Say so if you want it in this task.
- A user who isn't an admin sees the full filename, as the task says.

## Next tasks

- Server: scan answers give the music folder's path to admins only.
- Desktop app: the File section, with the same API and words. Its Download quality rounds sample rates to one decimal, as
  the iPhone app's does. The File section must not.
- iPhone app: the same.

## Size

About 235 lines of app code: 130 on the server (it was 75, before the slow drive), 105 in the web app (most of it is in this commit). The generated files
are not counted.

## Answered by the user

- FLAC files show the MD5 of the uncompressed audio.
- It goes above Filename, so rows that wrap and rows that don't are not mixed.
- Sample rates are exact.
- A slow drive never holds up the server while it reads the MD5.
- The dialog is wide enough that the filename doesn't wrap. The folder can.
