# 548: The server image is less than half its size, with Coral's own ffmpeg

## In the app now

Checked on 2026-12-26 with the published `ghcr.io/goats2k/coral:latest` (commit 4627c35d) and the ffmpeg from the
v2.1.0-beta.2 server zip.

- I unpacked the image and started its own `Coral.Api` with its own ffmpeg (6.1.1) on a folder of 65 short files: every
  file type Coral indexes, and rarer codecs inside them. All 65 were indexed. I asked the API for each one as lossless
  HLS, AAC HLS and the original file.
- I did the same with our ffmpeg (n8.1.4) next to `Coral.Api`. **64 of 65 were indexed.** The missing one is an M4A with
  a compressed index. Every other file got the same answers.
- The sound analysis command gives the same result with both on the 300 songs of the test library, sample for sample.
  On the rarer files it fails with ours for **G.722, G.726 and ATRAC3+ in a WAV**, and for that M4A.
- So swapping the programs as they are would break the task's "Never". Part 1 fixes that first.

| Image | Before | After | |
|---|---|---|---|
| amd64, unpacked (measured) | 705 MB | 310 MB | 44% |
| arm64, unpacked (estimate) | 685 MB | about 312 MB | 46% |
| amd64, compressed (measured) | 286 MB | 148 MB | 52% |

Ubuntu's ffmpeg brings 189 packages, 394 MiB. Our two programs are 14 MB. "Less than half" is true for the unpacked size.
The compressed size is about half. The arm64 numbers come from the pull request run's summary.

## Goal

The image has Coral's own `ffmpeg` and `ffprobe` on amd64 and arm64, and no ffmpeg from apt. Every file that plays in
today's image still plays. Everything in the image has its license and source notice.

## The formats Coral indexes

The types are `DirectoryScanner.AudioFileFormats`. "Tested" means decoded with the server's analysis command by both
programs, with the same number of samples.

| Type | Codecs tested inside it | Does our ffmpeg read it? |
|---|---|---|
| .flac | FLAC, with JPEG and PNG covers | yes |
| .mp3 | MP3, with JPEG and PNG covers | yes |
| .mp2 | MP2 | yes |
| .m4a | AAC (LC, HE v2, ELD), ALAC, FLAC, Opus, MP3, AC-3, E-AC-3, MPEG-4 ALS, with covers | yes |
| .m4a | any codec, with a compressed index (`cmov`) | **no: needs zlib. Part 1** |
| .alac | ALAC in MP4 | yes |
| .ogg | Vorbis, Opus, FLAC | yes |
| .ogg | Speex | yes (the image's ffmpeg fails to decode the test file) |
| .opus | Opus | yes |
| .wav | PCM 16 and 24 bit, float 32 and 64, A-law, µ-law, MS and IMA ADPCM, GSM, TrueSpeech, MP3, AC-3, DTS, ATRAC3 | yes |
| .wav | G.722, G.726, ATRAC3+ | **no: decoders missing. Part 1** |
| .aif, .aiff | PCM 16 and 24 bit, float 32, IMA ADPCM | yes |
| .wv | WavPack | yes |
| .ape | Monkey's Audio 3.80, 3.94 and newer, 16 and 24 bit | yes |
| .wma | WMA 1, 2, Pro (stereo, 5.1), Lossless (16, 24 bit), Voice | yes |
| .dsf | DSD | yes |
| .dff | DSD, DST | yes |

DSD, DST, ATRAC3 and IMA ADPCM have the same length, with samples that are not bit for bit equal (another FFmpeg
version). G.722 and G.726 in AIFF are not tested: ffmpeg can't write G.722 there. Part 1 adds their decoders too.

**Why the decoders are missing.** `audio-decoders.txt` has the decoders' own names (`g722`). FFmpeg's configure wants its
build names (`adpcm_g722`) and ignores a name it doesn't know when others in the list match. 12 of the 211 are lost:
`8svx_exp`, `8svx_fib`, `acelp.kelvin`, `atrac3plus`, `atrac3plusal`, `g722`, `g726`, `g726le`, `interplayacm`,
`real_144`, `real_288`, `wavesynth`. The desktop app's libmpv is built from the same list.

## What changes

### Part 1. Our ffmpeg reads everything the image's ffmpeg reads (`src/tools/libmpv-build`)

- `list-audio-decoders.sh` writes configure's names (from the `codec_list.c` the build makes). The 12 names in
  `audio-decoders.txt` change with it.
- `build.sh` fails when a decoder in the list is not on in FFmpeg's `config_components.h`, for the library and the
  programs. A name can't be lost silently again.
- zlib for the Linux programs: built from a source pinned in `versions.sh` and linked in, as mbedTLS is for the library.
  The programs still need only glibc. zlib's license goes in `programs/licenses/`, and its commit in `BUILDINFO.txt`.
- Test media: `make-test-media.sh` adds G.722 and G.726 in WAV, and `linux/cmov.m4a`. `samples/` gets a short ATRAC3+ WAV
  from FFmpeg's own test suite. `check-server.py` runs them on every server zip and `verify.py` plays the WAVs in libmpv.
- `check-server.py`'s command lines get the server's `-format_whitelist`. They don't have it today.
- This folder's hash is the cache key, so the pull request's first run builds every platform once more, the Mac too.

### Part 2. The image takes our ffmpeg (`Dockerfile`, `server-image.yml`)

- `Dockerfile`: a stage `programs` with `ffmpeg`, `ffprobe` and `licenses/`. The runtime stage copies them to `/app` and
  `/app/licenses/ffmpeg`, before `Coral.Api`. `ffmpeg` leaves its apt line. The server already starts the programs next
  to it before PATH, so no C# changes.
- `server-image.yml` first calls `libmpv.yml` for Linux, the same call the release makes. It restores the cached, verified
  build and gives it to Docker as the `programs` stage (`build-contexts`). With no change in `libmpv-build`, nothing
  compiles. GitHub drops a cache after 7 days without use or when the repo is over its limit. Then one run builds again.
- On a release tag, the Release workflow calls `server-image.yml` before it publishes. Its image job waits for
  `libmpv-linux`, the job that builds the ffmpeg of the server zips, and takes that ffmpeg. So a release builds it once,
  also with an empty cache.
- A new commit on a pull request stops the older `server-image.yml` run. Runs of main and of a release are never stopped.
- `docker build .` and `docker compose` still work without CI: there the `programs` stage builds from source, with
  `build.sh linux-x64 programs`, which skips libmpv. The first build then takes about 5 minutes longer.
- The test stage keeps Ubuntu's ffmpeg: the tests make MP3 and Opus files. That stage is not in the image.
- The image is built and checked on pull requests that change `Dockerfile`, `server-image.yml`, `libmpv.yml` or
  `libmpv-build`. Those runs push nothing. Today the image is built only after a merge. On main and on a tag, the
  image is pushed without a tag, checked, and gets its tags only when the check passes.

### Part 3. Licenses and sources for everything in the image

Today the image has Ubuntu's copyright files for all 293 packages. It has no notice for .NET, the NuGet packages, the
web app's packages or the Inter font, and no copy of Coral's own license. I read "no program or library in the image" as
all of them. In `/app/licenses`:

- `LICENSE`: Coral's own.
- `ffmpeg/`: the LGPL, zlib's license and `BUILDINFO.txt`, from Part 1.
- `dotnet/<package>/`: the license and notice files of each package in the publish, .NET's runtime included. Some packages
  (CliWrap, RestSharp, ATL) ship only a license name. They get that license's text, with the package's copyright line. A
  package with neither stops the build. `PACKAGES.txt` lists where each package's source is. A package that carries
  someone else's native library (DuckDB, ONNX Runtime, Skia, SQLite) also needs that library's own notice, and its source
  is listed. A native library without them stops the build.
- `web.md`: written by Vite's own `build.license`. I tried it: it lists all 10 packages. It leaves out the Inter font, so
  its license is copied beside it.
- `SOURCES.txt`: where the sources of ffmpeg, zlib and Coral are, with commits, and of the Ubuntu packages, with versions.

## Files

- `src/tools/libmpv-build/`: `build.sh`, `versions.sh`, `list-audio-decoders.sh`, `audio-decoders.txt`,
  `make-test-media.sh`, `make-cmov.py` (new), `samples/`, `sources.sh`, `README.md`.
- `src/server/Coral.Api/Packaging/`: `check-server.py`, `check-image.sh` and `image-sources.sh` (new).
- `src/tools/licenses/licenses.cs` (new, run with `dotnet run`).
- `src/server/Coral.Api/Coral.Api.csproj`: one comment ("Docker uses Ubuntu's").
- `Dockerfile`, `.dockerignore` (`libmpv-build`'s `output` and `work`), `.github/workflows/server-image.yml`,
  `.github/workflows/create-release.yml`.
- `src/clients/Coral.Web/vite.config.ts`: `build.license`.
- `docs/building.md`.

## Copy (before → after)

- `docs/building.md`: — → "**Docker image**"
- `docs/building.md`: — → "Run `docker build .` in the repo. The first build also builds FFmpeg. This takes about 5 more minutes."
- `SOURCES.txt`: — → "Sources of the programs and libraries in the Coral server image"
- `SOURCES.txt`: — → "Ubuntu packages. Their licenses are in /usr/share/doc. Get their sources at https://launchpad.net/ubuntu."
- `SOURCES.txt`: — → ".NET and its packages. Their licenses are in licenses/dotnet. Their sources are in licenses/dotnet/PACKAGES.txt."
- `SOURCES.txt`: — → "The web app's packages. Their licenses are in licenses/web.md and licenses/inter.txt."
- Pull request title: "The server's Docker image is now less than half the size"

No screen changes.

## Tests

The box has no Docker, so the image is built and checked in CI, on the pull request. Our ffmpeg for linux-x64 was also
built in the box, with a compiler from conda-forge.

- **libmpv-build**: the new guard, `verify.py` on every platform, and `check-server.py` on all five server zips.
- **The image**, on native amd64 and arm64 runners: a container from it, with only Python added, runs `check-server.py
  /app`. It fails when an ffmpeg is on PATH. It runs every ffmpeg command line of the server on every test file, then
  starts the server, scans, streams HLS and a file, and analyses sound.
- **No package and no notice missing**: the check fails when dpkg lists `ffmpeg` or a `libav*` package, or when a Ubuntu
  package has no copyright file, or `/app/licenses` lacks a listed file.
- **The `docker build .` path**: the amd64 job builds the `programs` stage from source only when `libmpv-build` changed.
  This pull request does that.
- **Before merge**: I run today's comparison again with the new ffmpeg, on the same 65 files and
  the 300 songs. All 65 must be indexed, and the four broken ones must decode.
- **Size**: the job writes the unpacked and download size of the old and new image to its summary, for the pull request.
- **Local**: `actionlint`, `release-scope.test.sh`, `licenses.cs` on a real publish for both platforms, `bunx eslint .`
  and a web build. The .NET tests run in the pull request's checks.

## Open questions

1. Part 3 covers notices that were missing before this task. I plan it here, because of the "Never" line. It can be its
   own task if you want this pull request smaller.
2. The compressed M4A index is rare, from old QuickTime files. zlib for it adds a source to keep up to date. I plan it,
   because such a file plays today. Only the Linux builds get it: the Windows and macOS downloads never read these files.

This goes into 2.1.0-beta.3 (decided 2026-12-26). The pull request changes a workflow, so the user approves it.

## Size

About 230 lines without tests: `Dockerfile` 35, `server-image.yml` 55, `libmpv-build` 40, `licenses.cs` 90, the rest 10.

## Next tasks

- **An empty `.aiff` file stops the scan of the whole folder.** Found while testing. ATL throws a NullReferenceException,
  the scan job fails, and no music is added.
- The same license notices in the server zips and the desktop app.
- zlib in the Windows and macOS programs.
