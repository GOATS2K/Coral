# 557: Track details in the iPhone app show the file's format, bitrate, sample rate, size and name

## In the app now

I built the app from main, signed in to the coral service (31 albums, 596 tracks) on the simulator, searched for a
track and opened Track details from its menu.

- "Don't You Know by Now" (FLAC) and "The World Is Filled..." (AAC) both show Key, BPM and Mood. Nothing names the file.
- The service already answers `GET /api/tracks/{trackId}/file-info`. The app's generated API client does not have it yet.
- The longest filename in the library has 97 characters. It takes three lines at the default text size.
- iOS adds hyphens when it breaks a long word. A filename or MD5 at a large text size then showed hyphens it does not
  have. The design turns this off.

## Goal

- A File section below Mood, with the web app's rows, words and order.
- Format, bitrate, sample rate, bit depth and channels come with the track and show at once.
- Size, Audio MD5 (FLAC), Filename and Folder (admins) come from the server when the sheet opens. They are left out when
  the server can't answer, or offline.
- An empty or unknown value has no row. With no rows there is no File section.
- No request before the sheet opens.

## What changes

Done with this plan (the design, with fake rows):

- `TrackDetails.swift`: the File section. A row's value goes under its label when it does not fit beside it. Audio MD5,
  Filename and Folder are always under the label and wrap, as on the web. Key and BPM use the same row, so they are also
  whole at large text sizes.
- `FileRow` in `TrackAnalysis.swift`, a "File" `#Preview`, and shot cases.

After approval:

- Run `scripts/generate-client.sh` for `trackFileInfo`. No server change.
- `Coral/App/TrackFile.swift` (new): the rows from the track's `format` and the server's answer, with the rules of the
  web's `audioFormat.ts`. The lossless list is the one in `DownloadFormat`. `FileRow` moves here.
- `TrackDetailsSheet` asks for the file info in `.task`, so closing the sheet cancels it. Offline it does not ask. A
  failure is logged and shows no message.
- Sample rates keep every digit ("22.05kHz"). `DownloadFormat.khz` rounds to one, so it is not used here.
- `docs/design/ios/README.md`: the File section.

### Copy

All of it is the web app's.

| Where | Before → after |
|---|---|
| Section label | — → File |
| Row | — → Format: "FLAC · Lossless", "AAC · Lossy" |
| Row | — → Bitrate: "847 kbps" |
| Row | — → Sample rate: "44.1kHz" |
| Row | — → Bit depth: "16-bit" |
| Row | — → Channels: "Mono", "Stereo", or the number |
| Row | — → Size: "18 MB", "5.4 MB" |
| Row, FLAC | — → Audio MD5: the 32 characters |
| Row | — → Filename: the full name |
| Row, admins | — → Folder: the full path |

## Files

- `Coral/API/Generated/*` (by the script)
- `Coral/App/TrackFile.swift` (new), `Coral/App/TrackAnalysis.swift`
- `Coral/UI/TrackDetails.swift`
- `CoralTests/TrackFileTests.swift` (new), `CoralTests/Shots/ShotCases.swift`
- `CoralUITests/TrackDetailsUITests.swift` (new)
- `docs/design/ios/README.md`

## How I will test it

About 15 minutes.

- **Unit tests** (`TrackFileTests`): codec names, Lossless or Lossy, 22.05, 44.1 and 96 kHz, mono, stereo and 6 channels,
  sizes in MB and GB, and no row for null, 0 or empty values. With no server answer only the format rows are there.
  `TrackAnalysisTests` still pass.
- **UI test** (`TrackDetailsUITests`): open Track details from a track's menu, scroll to File, and see the format and
  the filename.
- **Real app:** a FLAC, an MP3 and an AAC track, then with the server out of reach. The server's log shows no file-info
  request before the sheet opens.
- **Shots:** dark and light, and the largest text size.
- CI runs the unit and smoke tests on the PR, so the whole suite does not run here.

## Open questions

None that stop the work. Assumed: the values can't be selected or copied. On the web they can.

## Next tasks

- At the largest text size the title of this sheet is missing. `SheetTitle`'s side space grows with the text until no
  room is left. Other sheets use it too.

## Size

About 80 lines of app code: 35 in this design and 45 after approval. Generated code, previews and tests are not counted.
