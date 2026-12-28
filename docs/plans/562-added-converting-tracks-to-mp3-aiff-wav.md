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

"The source's bit depth" is 16 or 24, whichever holds all of it: 24 for 32-bit and DSD, and ffprobe is asked when the scan has none.
A lossy source gives 16.

Undo of a deleted preset puts only that one back, into the list as it is then.

ALAC is in the format list too. The user's own preset is MP3 V0 with a folder, their template and `*.jpg`.

## How it works

**The server converts, the app writes the files.** The server has the originals and ffmpeg. The app fetches each finished file.
This is the same with a server elsewhere and with the built-in one.

**What downloads give, checked in the code.** Reused: `TranscoderService` (its background lane, so playing goes first, and its
cancel), and `DownloadTransfer`'s way of writing `.part` and renaming. Not reused: the download list, its folder and sync jobs.
They keep files by track id, start again after a restart, and delete files. A conversion is one run into the user's own folder.

### Server: `api/convert` (signed-in users, as downloads)

1. `POST tracks` with track ids and patterns: for each track its tags as the tag editor reads them (`TagEditService.GetTags`),
   the file's name, the names a link leads to, whether it can be read, whether it is lossy, and the names of the matching files in its folder.
2. `GET tracks/{id}/file` with the format options: the finished file.
   - ffmpeg makes the audio with no tags and no picture.
   - Coral's own tag writers (`TagFormats`) then put in every text tag and the cover. `Mp3File` and `ChunkFile` write ID3v2.3
     already: label and ISRC in their own frames, catalogue number, UPC and unknown tags as `TXXX`. Serato's text tags in a
     FLAC go along as `TXXX`, as foobar does. Common tags get the new format's own name (see "Tag names between formats").
   - The cover is the file's own, at full size, else the album's original.
   - The temporary file is deleted once it is sent. A closed connection cancels the job. It is never kept as the streaming
     transcodes are: a playlist as AIFF would fill the server's disk.
3. `GET tracks/{id}/other/{name}`: a file next to the track. Only pictures and text types (jpg, png, gif, webp, pdf, txt, log,
   cue, nfo, m3u), only in the track's own folder, no links and no paths.
4. `GET tracks/{id}/beside/{name}`: whether a file is in the track's folder. Only names of the form `.coral-<id>.part`.

A **lossy source with Copy** keeps its file type and its audio. MP3, M4A, OGG and Opus get the preset's tag and cover switches
(see "A copied file"). Other lossy types go byte for byte.

### Tag names between formats

Today `Id3Naming` writes a FLAC's `COMPOSER` as `TXXX:COMPOSER`, and an MP3's `TCOM` would become a field named `TCOM` in a
FLAC. ffmpeg writes `TCOM`, `TCOP` and `USLT` for such a FLAC, so players expect those. Convert gets one table:

| Tag | ID3 (MP3, AIFF, WAV) | FLAC | M4A |
| --- | --- | --- | --- |
| Composer | `TCOM` | `COMPOSER` | `©wrt` |
| Label | `TPUB` | `LABEL`, also read from `ORGANIZATION` and `PUBLISHER` | freeform `LABEL` |
| Remixer | `TPE4` | `REMIXER`, also read from `REMIXED BY` and `MIXARTIST` | freeform `REMIXER` |
| Lyricist, conductor | `TEXT`, `TPE3` | `LYRICIST`, `CONDUCTOR` | freeform, the same names |
| Copyright | `TCOP` | `COPYRIGHT` | `cprt` |
| Lyrics | `USLT` | `LYRICS`, also read from `UNSYNCEDLYRICS` | `©lyr` |
| Grouping, subtitle | `TIT1`, `TIT3` | `GROUPING`, `SUBTITLE` | `©grp`, freeform `SUBTITLE` |
| Original artist, original date | `TOPE`, `TDOR` (2.3: `TORY`) | `ORIGINALARTIST`, `ORIGINALDATE` | freeform, the same names |
| Encoded by, media, language | `TENC`, `TMED`, `TLAN` | `ENCODEDBY`, `MEDIA`, `LANGUAGE` | freeform, the same names |
| Mood | `TMOO` (2.3: `TXXX:MOOD`) | `MOOD` | freeform `MOOD` |
| Sort names: title, artist, album, album artist | `TSOT`, `TSOP`, `TSOA`, `TSO2` | `TITLESORT`, `ARTISTSORT`, `ALBUMSORT`, `ALBUMARTISTSORT` | freeform, the same names |

- **Label:** `VorbisNaming` knows only `LABEL`, so a FLAC with `PUBLISHER` would get `TXXX:PUBLISHER` and no `TPUB`. Convert takes
  the first of `LABEL`, `ORGANIZATION`, `PUBLISHER`, the order of Coral's own scan (`ReleaseTags`). The others keep their own names.
  `{label}` in a template reads the same value.
- A tag that isn't in the table keeps its own name, as `TXXX`, a FLAC field or a freeform atom.
- `Mp3File` learns to read and write `USLT` as text for Convert. It has a language and a description, as `COMM`.
- What describes the old file stays behind: `TSSE`, `TLEN`, `TSIZ` and `ENCODER`.
- The table works only in Convert. The keys of the tag editor ("tcom") stay, because tags changed only in Coral are saved
  under them.

### A copied file

ffmpeg drops binary frames: a test MP3 with a `GEOB` frame lost it with `-c:a copy`, also without `-map_metadata -1`. So a
copied MP3, M4A, OGG or Opus file never goes through ffmpeg. The writers in `TagFormats` start from the source's own file and
write a new one, as they do today for the tag editor. The audio's bytes are copied.

- **What stays:** every tag, frame and picture nobody changes keeps its own bytes: Serato's `GEOB`, `PRIV`, ratings, unknown
  ones. A copied MP3 keeps the ID3 version it has. The preset's version is only for converted files.
- **What is written new:** tags changed only in Coral, and the album's cover when the file has none.
- **All tags off** removes the text tags. Other apps' binary data stays in the file. **Cover off** removes the cover.
- **A tag Coral can't write safely:** the file is copied byte for byte.

### The template

`?` goes into `TagTemplate`, `tagPattern.ts` and `templates.json`, for Convert and for the tag editor.

- **Writing:** `{tag?text}` gives the tag and the text, or nothing when the tag is empty. A tag without `?` stays required.
- **A loose tune** with a year gives `2026 -/Artist - Title`, and without one `-/Artist - Title`, as in the user's folder today.
- **Braces first:** the template is read into tags and text, and split at the slashes after that. A slash in optional text
  (`{album?/}`) starts a folder when the tag has a value. A slash in a tag's value is still "-".
- **An empty folder is left out** when only optional tags are in it. `{album?}/{title}` and `{album?/}{title}` give the same:
  `Low/Tide` with an album, `Tide` without one. In Convert the file is then in the chosen folder itself. In Tag to filename
  it stays in the folder it is in.
- **Refused:** only a required tag that is empty, in any part, or a file name with nothing left. `Empty` lists an optional tag
  only in that last case (`{title?}` without a title).
- **Text keeps a folder:** the " - " in `{year?} - {album?}` is no tag, so that folder is there also when both are empty.
- **Reading (Fill from filename):** the tag and its text may be missing in the name. That tag then stays as it is.
- **A wrong template never starts,** also one that leaves no file name (empty, or `{album}/`: "The template gives no file name.",
  the tag editor's words). In the window Convert is off. A click on such a preset in the menu opens the window with it picked.
- **Errors:** `{?}` gives "A {} has no tag name.", as `{}` does. `HasFolder` and `WriteError` split in the same way.

New cases in `templates.json`, for a track with the title "Tide":

| Template | Other tags | Folder and name |
| --- | --- | --- |
| `{album?}/{title}` | none | `Tide`, no folder |
| `{album?}/{title}` | album "Low" | `Low/Tide` |
| `{album?/}{title}` | none | `Tide`, no folder |
| `{album?/}{title}` | album "Low" | `Low/Tide` |
| `{artist?}/{album?}/{title}` | artist "Moon Band" | `Moon Band/Tide` |
| `{album?}/{title}` | album "AC/DC" | `AC-DC/Tide` |
| `{album?}/{title}` | album "..." | `Tide`, no folder |
| `{artist}/{title}` | none | refused, artist is empty |
| `{year?} - {album?}/{track? - }{title}` | year 2026 | `2026 -/Tide` |
| `{year?} - {album?}/{track? - }{title}` | none | `-/Tide` |
| `{title} [{edition}]` | edition "VIP" | `Tide [VIP]` |

### The app

- **Names:** the app fills in the template and shows it before anything is written. `TagTemplate` already turns
  `\ / : * ? " < > |` into "-" and cuts dots and spaces at the end, on every system. Convert adds two things for USB sticks:
  names Windows keeps for itself (`CON`) get "_", and a long name is cut to 255 bytes.
- **One owner:** `Converter` runs one conversion at a time from a `Channel`. A second one waits. It fetches 4 files at once.
  No locks.
- **Writing:** into `.coral-<id>.part` in the finished file's own folder (after the template's subfolders), flushed to the disk,
  then renamed. After a cancel or an error the
  part is deleted. What a crash or a pulled stick left is deleted at the next conversion into that folder, by that exact name
  pattern only.
- **Sources are safe:** the app only ever writes in the target folder, and the server never writes to a source.
  - When Replace would write over a file that has the name of a picked source, ignoring case and Unicode form as
    for equal names, the app asks the server, right before the rename, whether the app's
    own `.coral-<random id>.part` is in that source's folder. Yes means the target is the source: it stays, and the track is
    listed with "This is the source file." When the server can't answer, nothing is replaced.
  - A track whose file is a link counts with every name and folder on the way to the real file, so that one stays too.
  - Why this check: only the source's own folder can have that random name. It compares no paths, so it also works for network
    drives and linked folders. An earlier copy in another folder is replaced as asked, also with the same name and size.
- **Equal names** (case and Unicode form ignored, accents count: "Rose" and "Rosé" are two files): the first track is made, the
  others are listed. The preview shows it before the start.
- **The same track twice** in a playlist makes one file. The second is not listed.
- **A folder Coral can't write to** gives "Coral may not change files in this folder.", the tag editor's words.
- **A file exists:** Skip, Replace, or Ask once for the whole run, before the first file.
- **A bad file** is listed and the run goes on. A full disk or a missing folder ends the run, with one reason for the rest.
- **Other files** go next to the new files. One that is there already always stays, also with
  Replace: it can be another album's own cover.jpg. This needs no check.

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

Tried here with a compiler from the internet (Zig): LAME builds for Linux, Windows and macOS, and ffmpeg links with it on Linux
and makes all six formats. CI builds every platform with its own compiler.

## Design

Approved by the user. The UI code on the branch stays, with no new screens. Shown on the task: the menu, the window (top, names, end, AIFF, quality menu), files that
exist, progress, done, failed files. Dark and light.

- The tag editor's field and name-list styles moved to `Views/NameStyles.axaml`, so both windows share them. The tag editor's
  12 rendered images are the same, byte for byte.
- Tracks with a problem come first in the preview. Then four names, then "Show all".
- The failed files use the tag editor's window ("2 files not saved") with "converted".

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
| Reasons | — → Title is empty. · Another track has this name. · Coral can’t read this file. · This is the source file. · Coral may not change files in this folder. · The disk is full. · Can’t find the folder. · Can’t reach the server. · The server can’t make MP3 files. |
| Offline | — → Can’t convert offline. |

## Files

- **Server:** `Controllers/ConvertController.cs` and `Converting/ConvertService.cs` (new), `Coral.Dto` (options and answers),
  `Tagging/SharedTagNames.cs` (new, the table), `TagEditService.cs` (composer, conductor and copyright of a WavPack or APE), `Mp3File.cs` (`USLT`), `Coral.Encoders` (`MP3/`, `PCM/`, the options in `TranscodingJobRequest`), `TranscoderService` (a job of its own per request),
  `openapi.json`.
- **Template:** `TagTemplate.cs`, `tagPattern.ts`, `templates.json`, and Fill from filename in both editors.
- **Desktop:** `ViewModels/Convert.cs`, `Views/ConvertView.axaml`, `Services/Converter.cs`, `ConvertNames.cs` and `ConvertPreset.cs` (new),
  `Menus.cs`, `Picking.cs`, `PreferencesStore.cs`, `CoralApi.cs`, `Models.g.cs`.
- **ffmpeg:** `build.sh`, `versions.sh`, the README, `check-server.py`.
- **Docs:** `docs/design/web/README.md` gets a "Convert" part, the menus and the `?` syntax.
- `VERSION` stays 2.1.0: the API only gains, and 2.1.0 isn't released.

Order of commits: ffmpeg, template, tag names, server, app.

## Tests

- **The user's preset from start to end** (`Coral.Desktop.EmbeddedTests`, a real built-in server), read back with ffprobe
  (codec, ID3 version, tags, cover size, length):
  - an album with label, catalogue number, ISRC, UPC and an unknown tag, with `*.jpg` next to the new files
  - a loose tune without album and number
  - a file with a cover, one with only cover.jpg, one with neither
  - slash, colon, "ø", Japanese and an emoji in names
- **Files:** exists with Skip, Replace and Ask. The same playlist twice makes nothing new. Two equal names, also "A" and "a", and "é" in its two
  Unicode forms. "Rose" and "Rosé" are two files.
  Cancel halfway leaves no `.part`. An unreadable source is listed and the rest are made. A folder that goes away and a full
  disk (a fake file layer).
- **Sources:** SHA-256 of every source before and after, also with the source's folder as the
  target and Replace on, and through a linked folder.
  A source whose name differs only in case or Unicode form is kept. Two albums with a cover.jpg each, Replace on, into the folder
  of one of them: both cover.jpg stay as they are. An earlier copy in another folder with the same name and size is replaced.
  With no answer from the server, nothing is replaced. The user's template with the music folder as the target, Replace on
  and an MP3 that is copied: no source changes, also through a linked folder.
- **Formats:** 16-bit 44.1 kHz and 24-bit 48 and 96 kHz to all six formats: codec, rate, bit depth. MP3 and M4A sources with
  Copy and with Convert.
- **Label:** a FLAC and an OGG with only `PUBLISHER`, only `ORGANIZATION`, and all three names: `TPUB` in the MP3, and `{label}` in
  the name.
- **Tag names:** composer, copyright, remixer and lyrics in FLAC → MP3, AIFF, M4A and in MP3, M4A → FLAC, read with ffprobe and
  ATL. The frames themselves are checked too (`TCOM`, `TCOP`, `TPE4`, `USLT`), with no `TXXX` beside them. Every row of the
  table there and back. An unknown tag keeps its name.
- **A copied file,** each for MP3, M4A, OGG and Opus: the album's cover goes in when there is none, and the file's own cover stays.
  All tags off, Cover off, and both. The audio's SHA-256 is the source's.
- **A copied MP3:** Serato's `GEOB`, a `PRIV` and a rating are the same bytes, also with All tags off. The ID3 version stays: 2.2,
  2.3 and 2.4, with the preset at 2.3. A tag Coral can't write and a WMA: the file is the same bytes.
  Coral's library has no raw AAC files.
- **Server:** the options' limits, `other/{name}` with `..`, a link, another folder and a type that isn't allowed; no file left
  in Transcodes after a send and after a cancel.
- **Template:** the new cases in `templates.json`, run by C# and by TypeScript, with "[{edition}]" as it is now.
- **UI:** `ConvertViewTests`, `MenuTests`, `CopyViewTests`, `ButtonNameTests`, presets in `prefs.json` after a restart.
- Around it: `TagEditorViewTests`, `TranscoderServiceTests` and its concurrency tests, `Coral.Encoders.Tests`, the delivery tests. The whole suite runs in CI.
- **By hand:** the app on `.kiruna/scratch-api.sh`, the user's preset on Mountains and on the loose tunes.

## Limits

- Serato's cue points in an MP3, AIFF or WAV are binary frames. A copied MP3 keeps them. A file that is converted leaves them out.
- Lossy types without a writer in `TagFormats`, such as WMA and raw AAC, and files whose tag Coral can't write safely, are copied
  as they are. The tag and cover switches don't count for them.
- An M4A holds only a whole number as the BPM. Another value (174.5) is left out of it.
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

About 1,250 lines of app code, without tests and generated files:

| Part | Lines |
| --- | --- |
| Desktop UI, already on the branch | 500 |
| Desktop: converter, names, API client | 280 |
| Server, with the tag names and the copied files | 360 |
| Template (C# and TypeScript) | 60 |
| ffmpeg build | 50 |
