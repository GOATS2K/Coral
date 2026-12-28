# 562: Convert tracks to MP3, AIFF, WAV and other formats (desktop)

## In the app now

Run headless with the real window on the real music of the `coral` server.

1. The ··· menu of the album Mountains has Play next, Add to queue, Add to playlist, Download, Add to favourites. Nothing
   converts.
2. Download saves into Coral's own folder, as `<track id>.<type>`, as the original or AAC 320. The user picks no format, name
   or folder.
3. Edit tags › Tag to filename shows every file's new name before anything changes. Convert uses that list and that template.
   A track without a number can't be named with `{track} - {artist} - {title}`: "Track number is empty".

Tried with ffmpeg 8 (LAME 3.100): a FLAC album track to V0 takes about 4 s. A 96 kHz, 24-bit source gives a 48 kHz MP3 with
no option for it. AIFF keeps 96 kHz and 24 bits.

## Goal

Right-click tracks, an album or a playlist, pick a preset, and get the files in a folder. This pull request makes the user's
foobar preset work from start to end. The rest of foobar's settings follow (see "Next tasks").

## Decided with the user

| Question | Answer |
| --- | --- |
| Starting | A submenu, as in foobar: the presets, last used first. One click starts. The last row opens the window |
| The window | Presets at the left, settings at the right, all on one page |
| Progress | Small, over the player bar. Failed files open in a window at the end |
| Lossy sources | The preset says: Copy (the start value) or Convert |
| Where presets are | In the app, on this computer (`prefs.json`) |
| Any command-line encoder | No |
| Optional tags | `?` after the name: `{year?} - {album?}/{track? - }{artist} - {title}`. Square brackets stay plain text |

The last menu row is "More…". The user pictured "…", which a screen reader can't say.

## Presets

Coral starts with six. All of them can be changed, renamed, copied and deleted. A change is kept at once, as in Settings.
All start with: ask for the folder, `{track? - }{artist} - {title}`, ask when a file exists, all tags, the cover, copy lossy
sources.

| Name | ffmpeg |
| --- | --- |
| MP3 V0 | `libmp3lame -q:a 0`, ID3v2.3 |
| MP3 320 | `libmp3lame -b:a 320k`, ID3v2.3 |
| AIFF | `pcm_s16be` or `pcm_s24be`, the source's bit depth |
| WAV | `pcm_s16le` or `pcm_s24le`, the source's bit depth |
| FLAC | `flac`, the source's bit depth |
| AAC 256 | `aac_at` on macOS, else `aac`, 256 kbps |

ALAC is in the format list too. The user's own preset is MP3 V0 with a folder, their template and `*.jpg`.

## How it works

**The server converts, the app writes the files.** The server has the originals and ffmpeg. The app fetches each finished file.
This is the same with a server elsewhere and with the built-in one.

**What downloads give, checked in the code.** Reused: `TranscoderService` (its background lane, so playing goes first, and its
cancel), and `DownloadTransfer`'s way of writing `.part` and renaming. Not reused: the download list, its folder and sync jobs.
They keep files by track id, start again after a restart, and delete files. A conversion is one run into the user's own folder.

### Server: `api/convert` (signed-in users, as downloads)

1. `POST tracks` with track ids and patterns: for each track its tags as the tag editor reads them (`TagEditService.GetTags`),
   the file's name and size, whether it is lossy, and the names of the matching files in its folder.
2. `GET tracks/{id}/file` with the format options: the finished file.
   - ffmpeg makes the audio with no tags and no picture.
   - Coral's own tag writers (`TagFormats`) then put in every text tag and the cover. `Mp3File` and `ChunkFile` write ID3v2.3
     already, with label, catalogue number, ISRC, UPC and unknown tags as `TXXX`. Serato's text tags in a FLAC go along as
     `TXXX`, as foobar does.
   - The cover is the file's own, at full size, else the album's original.
   - The temporary file is deleted once it is sent. A closed connection cancels the job. It is never kept as the streaming
     transcodes are: a playlist as AIFF would fill the server's disk.
3. `GET tracks/{id}/other/{name}`: a file next to the track. Only pictures and text types (jpg, png, gif, webp, pdf, txt, log,
   cue, nfo, m3u), only in the track's own folder, no links and no paths.

A **lossy source with Copy**: an MP3 keeps its audio (`-c:a copy`) and gets the preset's tags, cover and ID3 version. Other
lossy types go byte for byte. Both keep their file type.

### The template

`?` goes into `TagTemplate`, `tagPattern.ts` and `templates.json`, for Convert and for the tag editor.

- **Writing:** `{tag?text}` gives the tag and the text, or nothing when the tag is empty. A tag without `?` stays required.
- **A loose tune** with a year gives `2026 -/Artist - Title`, and without one `-/Artist - Title`, as in the user's folder today.
- **Reading (Fill from filename):** the tag and its text may be missing in the name. That tag then stays as it is.
- **Errors:** `{?}` gives "A {} has no tag name.", as `{}` does.

### The app

- **Names:** the app fills in the template and shows it before anything is written. `TagTemplate` already turns
  `\ / : * ? " < > |` into "-" and cuts dots and spaces at the end, on every system. Convert adds two things for USB sticks:
  names Windows keeps for itself (`CON`) get "_", and a long name is cut to 255 bytes.
- **One owner:** `Converter` runs one conversion at a time from a `Channel`. A second one waits. It fetches 4 files at once.
  No locks.
- **Writing:** into `.coral-<id>.part` in the target folder, flushed to the disk, then renamed. After a cancel or an error the
  part is deleted. What a crash or a pulled stick left is deleted at the next conversion into that folder, by that exact name
  pattern only.
- **Sources are safe:** the app only ever writes in the target folder. Replace never touches a file that has the name and the
  size of a picked source. That track is listed as failed. The server never writes to a source.
- **Equal names** (case and accents ignored, as FAT32 does): the first track is made, the others are listed. The preview shows
  it before the start.
- **A file exists:** Skip, Replace, or Ask once for the whole run, before the first file.
- **A bad file** is listed and the run goes on. A full disk or a missing folder ends the run, with one reason for the rest.
- **Other files** go next to the new files. One that is there already stays, unless the preset says Replace.

### Coral's ffmpeg (`src/tools/libmpv-build`)

- `versions.sh`: LAME 3.100, from Debian's git mirror (`upstream/3.100`), as `fetch` needs git. Same version as foobar's pack.
- `build.sh`: a static `libmp3lame` for the programs only, as `build_zlib` does. `program_encoders` gets
  `libmp3lame,pcm_s16be,pcm_s24be,pcm_s24le`.
- **Licence:** LAME is LGPL 2. It needs no `--enable-gpl`, so the programs stay LGPL. Its licence text goes into
  `programs/licenses`, and its source and commit into `BUILDINFO.txt`, which `sources.sh` copies into every release.
- **Size:** about 250 KB more for `ffmpeg` (Ubuntu's `libmp3lame.so` is 248 KB).
- **Releases:** no workflow file changes. The build cache is keyed by a hash of this folder, so the next run of the Release
  workflow builds all five platforms again, once. The Docker image takes the same programs.
- `check-server.py` tries the new command lines with every release's own programs. It is no workflow file.
- A server that runs an ffmpeg of its own without LAME answers 503, and the app says "The server can’t make MP3 files."

This box has no C compiler, so the build runs first in CI.

## Design

Built with the real styles and shown on the task: the menu, the window (top, names, end, AIFF, quality menu), files that
exist, progress, done, failed files. Dark and light.

- The tag editor's field and name-list styles moved to `Views/NameStyles.axaml`, so both windows share them. The tag editor's
  12 rendered images are the same, byte for byte.
- Tracks with a problem come first in the preview. Then four names, then "Show all".
- The failed files use the tag editor's window ("2 files not saved") with "converted".
- `MenuTests` fails on this branch until the build: five tests list the menus without Convert.

### Copy

| Place | Before → after |
| --- | --- |
| Track, album, playlist and pick menu | — → Convert |
| Submenu | — → the presets' names, More… |
| Ready-made presets | — → MP3 V0, MP3 320, AIFF, WAV, FLAC, AAC 256 |
| Window title | — → Convert 7 tracks |
| Buttons | — → Close, Convert, New preset |
| Preset menu | — → Copy, Delete |
| New presets' names | — → New preset, USB stick copy |
| Labels | — → Name, Format, Quality, Bit depth, Lossy tracks (MP3, AAC), Folder and names, Folder, If a file exists, Template, Templates |
| Labels | — → Tags, All tags, Cover, ID3 version, Other files, Copy files, When done, Open folder |
| Values | — → V0, about 245 kbps, 320 kbps, 16-bit, 24-bit, Same as source, Copy, Convert, Ask each time, Choose folder…, Ask, Skip, Replace, 2.3, 2.4 |
| Templates | — → Number, artist, title · Artist and title · Year and album folder · Artist and album folder |
| Under the template | — → {album?} can be empty. {track? - } adds “ - ” only after a number. |
| Preview | — → Title is empty · Another track has this name · Show all 13 |
| Files exist | — → 10 files exist already · Skip makes the other 3. Replace makes all 13. · Cancel, Replace, Skip |
| All exist | — → Skip makes no files. Replace makes all 13. |
| Progress | — → Converting · 5 of 13 · Cancel |
| Done | — → 13 files converted. · 3 files converted. 10 skipped. · Open folder |
| After Cancel | — → Stopped. 5 files converted. |
| Preset deleted | — → MP3 V0 deleted · Undo |
| Failed files | — → 2 files not converted · 11 files converted. · Done |
| Reasons | — → Title is empty. · Another track has this name. · Coral can’t read this file. · This is the source file. · The disk is full. · Can’t find the folder. · Can’t reach the server. · The server can’t make MP3 files. |
| Offline | — → Can’t convert offline. |

## Files

- **Server:** `Controllers/ConvertController.cs` and `Services/Convert/ConvertService.cs` (new), `Coral.Dto` (options and answers),
  `Coral.Encoders` (`MP3/`, `PCM/`, the options in `TranscodingJobRequest`), `TranscoderService` (a job of its own per request),
  `openapi.json`.
- **Template:** `TagTemplate.cs`, `tagPattern.ts`, `templates.json`, and Fill from filename in both editors.
- **Desktop:** `ViewModels/Convert.cs`, `Views/ConvertView.axaml`, `Services/Converter.cs` and `ConvertNames.cs` (new),
  `Menus.cs`, `Picking.cs`, `PreferencesStore.cs`, `CoralApi.cs`, `Models.g.cs`.
- **ffmpeg:** `build.sh`, `versions.sh`, the README, `check-server.py`.
- **Docs:** `docs/design/web/README.md` gets a "Convert" part, the menus and the `?` syntax.
- `VERSION` stays 2.1.0: the API only gains, and 2.1.0 isn't released.

Order of commits: ffmpeg, template, server, app.

## Tests

- **The user's preset from start to end** (`Coral.Desktop.EmbeddedTests`, a real built-in server), read back with ffprobe
  (codec, ID3 version, tags, cover size, length):
  - an album with label, catalogue number, ISRC, UPC and an unknown tag, with `*.jpg` next to the new files
  - a loose tune without album and number
  - a file with a cover, one with only cover.jpg, one with neither
  - slash, colon, "ø", Japanese and an emoji in names
- **Files:** exists with Skip, Replace and Ask. The same playlist twice makes nothing new. Two equal names, also "A" and "a".
  Cancel halfway leaves no `.part`. An unreadable source is listed and the rest are made. A folder that goes away and a full
  disk (a fake file layer).
- **Sources:** SHA-256 of every source before and after, also with the source's folder as the target and Replace on.
- **Formats:** 16-bit 44.1 kHz and 24-bit 48 and 96 kHz to all six formats: codec, rate, bit depth. MP3 and M4A sources with
  Copy and with Convert.
- **Server:** the options' limits, `other/{name}` with `..`, a link, another folder and a type that isn't allowed; no file left
  in Transcodes after a send and after a cancel.
- **Template:** new cases in `templates.json`, run by C# and by TypeScript, with "[{edition}]" as it is now.
- **UI:** `ConvertViewTests`, `MenuTests`, `CopyViewTests`, `ButtonNameTests`, presets in `prefs.json` after a restart.
- Around it: `TagEditorViewTests`, `TranscoderServiceTests` and its concurrency tests, `Coral.Encoders.Tests`, the delivery tests. The whole suite runs in CI.
- **By hand:** the app on `.kiruna/scratch-api.sh`, the user's preset on Mountains and on the loose tunes.

## Limits

- Serato's cue points in an MP3, AIFF or WAV are binary frames. They stay in an MP3 that is copied. A conversion to another
  type leaves them out.
- ffmpeg gives 24-bit WAV the "extensible" header, which some older CD players refuse. AIFF has no such header.

## Open questions

None that stop the work.

## Next tasks

1. **Sound settings:** sample rate, channels, dither, FLAC compression, volume by ReplayGain (off at the start).
2. **Opus:** needs libopus (BSD) in Coral's ffmpeg.
3. **Into the source's folder:** only when the music is on this computer.
4. **One file:** all tracks in one file.
5. **Coral.Web.**

## Size

About 1,170 lines of app code, without tests and generated files:

| Part | Lines |
| --- | --- |
| Desktop UI, already on the branch | 500 |
| Desktop: converter, names, API client | 280 |
| Server | 300 |
| Template (C# and TypeScript) | 40 |
| ffmpeg build | 50 |
