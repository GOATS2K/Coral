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
- The format says "Lossless" or "Lossy".
- A value Coral doesn't know has no row.
- The folder and the full path never leave the server for a user who isn't an admin.
- Track lists stay as they are: no new field, no new join.

## What changes

### Server

- New `GET /api/tracks/{trackId}/file-info` for every signed-in user. It answers `TrackFileInfoDto`:
  `fileName`, `sizeInBytes`, and `folder` (null unless the user is an admin).
- The role is read from the database on each request, as `AdminOnly` does, so a role change counts at once.
- 404 "This track isn’t in the library." for an unknown track, as `/file` does.
- One query for one track, only when Track details opens. It selects the path and the size, nothing else.
- `/file` stays as it is, admins only. Opening it to everyone would make its `path` optional, which breaks the desktop app.
- The format is not in the answer. Every app has it with the track.

### Web

- `TrackDetails.tsx`: the File section. Format to channels show at once. Size, filename and folder follow from the
  request. When it fails or the app is offline, those rows are left out.
- The title, × and the track's name stay in place and the lists scroll under them. The dialog is taller than an 800 px
  window now. Format and bitrate show without scrolling.
- `lib/audioFormat.ts`: the codec names, the lossless list (moved from `player/stream.ts`) and the text of each value.

The design is in this commit. Its query has no request yet. For the screenshots I put real values from the test
library's database in the query cache.

### Copy

| Where | Before → after |
|---|---|
| Section label | — → File |
| Row | — → Format: "FLAC · Lossless", "MP3 · Lossy", "AAC · Lossy" |
| Row | — → Bitrate: "935 kbps" |
| Row | — → Sample rate: "44.1kHz" |
| Row | — → Bit depth: "16-bit" |
| Row | — → Channels: "Mono", "Stereo", or the number ("6") |
| Row | — → Size: "32 MB" |
| Row | — → Filename: the full name |
| Row, admins only | — → Folder: the folder's full path |

"44.1kHz" has no space because Download quality writes it so in the desktop and iPhone apps. Codec names: FLAC, ALAC, MP3,
AAC, PCM, Opus, Vorbis, WavPack, APE, DSD, WMA. Any other codec shows in capitals.

## Files

- `src/lib/Coral.Dto/Models/TrackFileInfoDto.cs` (new)
- `src/lib/Coral.Services/LibraryService.cs` (and `ILibraryService`): the query
- `src/server/Coral.Api/Controllers/TracksController.cs`: the endpoint
- Written by the build and the scripts: `openapi.json`, `schema.d.ts`, Desktop's `Models.g.cs`
- `src/clients/Coral.Web/src/ui/TrackDetails.tsx`, `src/lib/audioFormat.ts` (new), `src/player/stream.ts`,
  `src/api/queries.ts`, `src/index.css`
- `docs/design/web/README.md`: the File section, and the exception to "No file specs in the UI"

## How I will test it

- **Server** (`TrackFileControllerTests`): an admin gets the folder. A user gets `folder: null`, and the whole JSON answer
  holds no part of the path but the filename. A user who was an admin until a moment ago gets none. An unknown track is 404.
- **Real API:** the branch's server on a copy of the test library, signed in as an admin and as a user. `/file` is still
  403 for the user. The album and track list answers have the same bytes as on main.
- **Web unit tests** (`tests/clients/Coral.Web.Tests/audioFormat.test.ts`): every codec's name and Lossless or Lossy, 44.1,
  48, 88.2 and 96 kHz, mono, stereo and 6 channels, unknown values.
- **Web browser tests** (`e2e/track-file.spec.ts`, phone and desktop size): FLAC, MP3, AAC, a 255-character filename with
  no spaces, admin and user, a failed request, scrolling with the mouse and the keyboard with × still in view. The
  scrolling test also runs in Firefox. `key-bpm.spec.ts` changes, because the dialog has more rows.
- **Look at it** in Chromium and Firefox, dark and light. ESLint, and the server's tests.

## Open questions

- **A path that other API answers give today.** Any signed-in user can start a scan and read its progress, and both answers
  have the music folder's path. This is older than this task and isn't in Track details. I plan to leave it out here and
  fix it on its own (first under Next tasks). Say so if you want it in this task.
- A user who isn't an admin sees the full filename, as the task says.

## Next tasks

- Server: scan answers give the music folder's path to admins only.
- Desktop app: the File section, with the same API and words.
- iPhone app: the same.

## Size

About 150 lines of app code: 45 on the server, 105 in the web app (most of it is in this commit). The generated files
are not counted.
