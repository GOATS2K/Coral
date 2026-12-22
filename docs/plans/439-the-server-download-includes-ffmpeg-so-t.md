# 439: The server download includes ffmpeg

## Goal

The standalone server zips (win-x64, linux-x64, linux-arm64, osx-x64, osx-arm64) carry Coral's own LGPL `ffmpeg` and
`ffprobe` (420's `src/tools/libmpv-build` programs) next to `Coral.Api`, with their licenses and `SOURCES.txt`. The
server finds them by itself, so transcoding, HLS and sound analysis work with no ffmpeg installed. linux-arm (32 bit)
is dropped. A pull request builds and checks the server zips, as 420 does for Desktop.

## What changes

### 1. Drop linux-arm

The only mention outside `bun.lock` (third-party packages) is the `server` matrix in `create-release.yml` (and its
header, "six RIDs"). Both go. No project file, script, README or doc names it.

### 2. One shared place that finds the bundled programs

- New `Coral.Encoders/BundledPrograms.cs`: `UseOwn()` looks for `ffmpeg` and `ffprobe` (`.exe` on Windows) in
  `AppContext.BaseDirectory`. When both are there, it runs `ffmpeg -version` and `ffprobe -version` at the same
  time, once, and waits up to 20 s. PATH stays as it is only when one fails to start or exits with an error (for
  example glibc older than 2.35). A program that is only slow (a first start that waits for the Windows virus scan,
  a Raspberry Pi's SD card) is still used: on a timeout the folder goes first on PATH and the log says so. The folder
  goes first once (nothing when it is already first). It returns a record (`Folder`, `Found`, `Used`, `Problem`,
  `Slow`) and writes no log itself: the server logs it (below). It is today's `Program.UseOwnPrograms`, moved, plus the
  start check. It runs once, before the host is built, with no lock: a plain process start and wait.
- `CoralServer.Build` calls it first. That covers the standalone server and Desktop's built-in server
  (`CoralHost.StartEmbedded` goes through `CoralServer.Build`). For a single-file `Coral.Api`, `AppContext.BaseDirectory`
  is the folder of the executable.
- Desktop's `Program.UseOwnPrograms` is removed. Its `--check-package` runs after the server started, so its
  "ffmpeg comes from the app's folder" check still holds.
- All callers keep running `ffmpeg` and `ffprobe` by name (Coral.Encoders, `Helpers/Ffprobe`, Coral.Inference's
  `AudioDecoder`), so nothing else changes.
- `WarnAboutMissingTools` logs one line from that record: which programs are used, or that the bundled ones do not
  start and PATH is used. Then it warns about missing programs as today.

### 3. Which ffmpeg wins, and how an admin uses their own

- **Default: the bundled programs win.** They are what the release checked.
- **Own ffmpeg:** delete `ffmpeg` and `ffprobe` from the server's folder. Coral then uses the ones on PATH. There is
  no existing setting for an ffmpeg path, and this needs no new one (no config version, no migration). The README
  says it.
- The Docker image and `dotnet run` have no bundled programs, so they keep using PATH as today.

### 4. The server's publish gets the programs (no second copy of the logic)

- The programs part of `Coral.Desktop.csproj` (the `CoralLibmpvDir`, `CoralLibmpvRid` and `CoralProgramsDir`
  properties and the `ffmpeg*`, `ffprobe*` and `licenses/ffmpeg` items) moves to
  `src/tools/libmpv-build/Programs.targets`. Desktop imports it as before.
- `Coral.Api.csproj` imports it only when `CoralBundlePrograms=true`. Only the server's package script sets it. So
  Desktop (which references Coral.Api) gets one copy, with no NETSDK1152 duplicate, and the Docker build and
  `dotnet run` copy nothing.
- The `SOURCES.txt` logic: `sources_of` and the ffmpeg paragraph move from Desktop's `package.sh` to
  `src/tools/libmpv-build/sources.sh` (shell functions). Desktop's `package.sh` sources it and keeps its libmpv and
  libfuse paragraphs. The server's script writes the ffmpeg paragraph only.
- New `src/server/Coral.Api/Packaging/package.sh <rid> <version> <libmpv folder> <output folder>`: the publish the
  release does today (`--self-contained`, single file, `-p:Version`, the web build) plus `-p:CoralBundlePrograms=true`
  and `-p:CoralLibmpvDir=...`. It fails when `ffmpeg`, `ffprobe` or `licenses/ffmpeg/BUILDINFO.txt` is missing,
  runs `chmod +x` on `Coral.Api`, `ffmpeg` and `ffprobe` (an artifact download loses the bits), writes
  `licenses/SOURCES.txt` and zips with `zip -r9` on Linux. The zip name stays `coral-v<version>-<folder>.zip`
  (`windows-x64`, `linux-amd64`, `linux-arm64`, `macos-x64`, `macos-arm64`).

Each zip then has, next to `Coral.Api`: `ffmpeg`, `ffprobe`, `licenses/ffmpeg/` (the LGPL text and
`BUILDINFO.txt`) and `licenses/SOURCES.txt`. About 14 MB more unpacked, less in the zip.

### 5. The workflow

- New reusable `.github/workflows/server.yml` (inputs `rid`, `version`), like `desktop.yml`:
  - `package` on `ubuntu-latest` (as today's server job): downloads `libmpv-<rid>`, runs the package script, uploads
    `server-<rid>`.
  - `check` on a new runner of that platform with no .NET (see Tests).
- `create-release.yml`: the `server` matrix becomes five calls, each after its own platform's libmpv:
  `server-windows` (libmpv-windows), `server-linux-x64` and `server-linux-arm64` (libmpv-linux), `server-macos-arm64`
  and `server-macos-x64` (libmpv-macos). A missing Mac stops only the two macOS zips on a pull request.
- The server jobs run on pull requests too (today they run on tags only). New paths in `pull_request`:
  `src/server/Coral.Api/Packaging/**`, `src/server/Coral.Api/Coral.Api.csproj`, `.github/workflows/server.yml`.
  `src/tools/libmpv-build/**` is already there.
- `publish` needs all five server calls. Nothing else in the release changes.

## Check 1: is our build enough for every server command line?

Yes, on every RID. The program build (`build.sh`, `build_programs`) has every native audio decoder
(`audio-decoders.txt`), every demuxer but rtsp/rtp/sdp/sap, every muxer but rtsp/rtp/rtp_mpegts/sap, all parsers and
bitstream filters, protocols `file`, `pipe` and `fd`, encoders `aac`, `alac`, `flac`, `pcm_f32le`, `pcm_s16le` (and
`aac_at` on macOS), and filters `aformat`, `aresample`, `anull` and the graph defaults.

| Where | Command line | Needs | In our build |
|---|---|---|---|
| `FlacFFmpeg` | `-i <file> -map 0:a:0 -c:a flac` (+ HLS or `-y <file>`) | source decoder, flac encoder, flac/hls/mp4 muxers | yes |
| `AlacFFmpeg` | `... -c:a alac` | alac encoder, ipod/mp4 muxer | yes |
| `FfmpegAac` (Linux, Windows) | `... -c:a aac -b:a <n>k` | aac encoder | yes |
| `AudioToolboxAac` (macOS) | `... -c:a aac_at -b:a <n>k` | aac_at (AudioToolbox) | yes, macOS only |
| `RemuxFFmpeg` | `... -c:a copy [-bsf:a aac_adtstoasc]` + HLS, only for codecs HLS carries (fmp4: flac, alac, aac, mp3, opus; mpegts: aac, mp3) | hls, mp4, mpegts muxers, aac_adtstoasc | yes (all muxers, all bsfs) |
| DSD sources (#288) | FLAC/ALAC with `-ar 88200`, AAC with `-ar 44100` | aresample, dsd_* and dst decoders | yes |
| HLS (`HlsArguments`) | `-f hls -hls_segment_type mpegts` or `fmp4 -hls_fmp4_init_filename init.mp4` | hls, mpegts, mp4 muxers | yes |
| `HlsSegmenterFromStdin` (qaac on Windows) | `-i - -c:a copy [-bsf:a aac_adtstoasc] -f hls ...` | `pipe` and `fd` protocols, aac demuxer | yes (`fd` was added for this in 420) |
| `AudioDecoder` (sound analysis) | `-nostdin -threads 1 -i <file> -map 0:a:0 -af aformat=sample_fmts=flt:channel_layouts=mono\|stereo -c:a pcm_f32le -f wav -` | aformat, pcm_f32le, wav muxer, pipe | yes |
| `Ffprobe` (indexer) | `-v quiet -print_format json -show_format -show_streams <file>` | demuxers, parsers | yes |
| Artwork | none: ATL and SkiaSharp read covers, every ffmpeg call maps `0:a:0` only | | |

The indexer's file types (`DirectoryScanner`: .flac .mp3 .mp2 .wav .m4a .ogg .alac .aif .opus .aiff, and since #288
.wv .ape .wma .dsf .dff) all have native decoders: flac, mp3, mp2, pcm_*, aac, alac, vorbis, opus, wavpack, ape,
wmav1/wmav2/wmapro/wmalossless/wmavoice, dsd_* and dst. `make-test-media.sh` makes one file of each: flac.flac,
flac.ogg, mp3, mp2, aac.m4a, aac.aac, alac.m4a, vorbis.ogg, opus.opus, wav 16/24/float, aiff, aif, and for #288
wavpack.wv and wmav2.wma (Ubuntu's ffmpeg encodes them), dsd.dsf and dsd.dff (DSD64, written by `make-dsd.py`: FFmpeg
can't write DSD), ape.ape and dst.dff (DST, compressed DSD) from FFmpeg's own test suite (FATE), committed in
`src/tools/libmpv-build/samples` (about 90 KB) so CI calls no new host.
The check below runs every command line above on each of them with the zip's own programs. verify.py plays them
with libmpv too, so Desktop's player is checked on them as well.

#288 is merged. All of its types decode with `audio-decoders.txt` as it is (checked with Ubuntu's ffmpeg in the box;
CI checks our build). DSD is never remuxed: DeliveryResolver sends it, WavPack, APE and WMA as FLAC, ALAC or AAC, or
as the stored file. If CI finds one that our build can't read, `audio-decoders.txt` gets the fix for both apps.
Changing `make-test-media.sh` changes the libmpv-build cache key, so the first CI run builds libmpv and the programs
again on every platform.

## Check 2: macOS

- What a user sees: the zip is unsigned today. A browser download puts the quarantine flag on the zip, and
  Archive Utility passes it to every file. `./Coral.Api` from Terminal then shows "Apple could not verify Coral.Api"
  and opens only after **Open Anyway** in Privacy & Security. With two more unsigned programs, the same block is
  expected for `ffmpeg` and `ffprobe` when the server starts them. Over SSH there is no dialog and the start fails,
  so transcoding fails. The binaries themselves run: the linker signs them ad hoc (needed on Apple silicon), and
  `cp` keeps that.
- Fix in this task: one README line, `xattr -dr com.apple.quarantine <folder>` once after unzip. It clears all three.
- 420's signing: `sign-macos.sh keys`, `keychain`, `notarise` and `cleanup` fit as they are. `sign` signs a `.app`
  bundle; the server needs a mode that signs each Mach-O in a folder (Coral.Api, ffmpeg, ffprobe, the native
  `.dylib`s) with the hardened runtime and the .NET entitlements, and notarises the zip. A zip cannot be stapled, so
  Gatekeeper checks the ticket online on first start. **Recommendation: a follow-up task** (about one new mode in
  `sign-macos.sh` and one job per macOS zip in the `release` environment).

## Check 3: the Docker image

Measured from Ubuntu 24.04 (noble) amd64 package lists, with the image's other packages already installed and
`--no-install-recommends` (the dependency closure of each package list):

- Ubuntu's `ffmpeg` adds **198 packages, about 401 MiB installed** (117 MiB of .deb files). The biggest are
  libllvm20 (137 MiB) and mesa (42 MiB), pulled in by libavdevice and SDL, then flite, codec2, x265 and libavcodec.
- Our two programs are about **14 MB**. The image would be about **385 MiB smaller**.
- Lost: nothing Coral uses. Ubuntu's build adds external encoders (mp3, opus, video), video, network and devices.
  Coral encodes only aac, alac, flac and pcm, decodes audio with native decoders, and reads local files.
- **Not in this task.** It is not a small change: `docker build .` from the repo would have to compile FFmpeg in a
  stage (Dockerfile.linux toolchain, many minutes) or get the libmpv artifact as build context in
  `server-image.yml`. Recommendation: a follow-up task. The test stage keeps Ubuntu's ffmpeg (the tests make
  mp3/opus files).

## Check 4: executable bits

- `zip` on Linux stores the Unix mode. `unzip` on Linux and macOS and Archive Utility restore it.
- `actions/download-artifact` loses the bits of the libmpv artifact, so the package script runs `chmod +x` before
  it zips.
- The check unpacks with `unzip` (Linux, macOS) and fails if `Coral.Api`, `ffmpeg` or `ffprobe` is not executable
  before anything runs them.

## Linux glibc

The programs are built on Ubuntu 22.04, so they need glibc 2.35 or newer, as Desktop does. On an older system (Debian
11, Raspberry Pi OS bullseye) the bundled ffmpeg does not start. `UseOwn` finds that at start, keeps PATH and logs one
line, so an admin who has their own ffmpeg keeps transcoding and analysis after the upgrade. With no ffmpeg on PATH,
the warning about missing programs follows, as today. The README says that Linux needs glibc 2.35 for the bundled
programs.

## osx-x64: no sound analysis

ONNX Runtime 1.32 has no osx-x64 native library (its NuGet package has android, ios, linux-arm64, linux-x64,
osx-arm64, win-arm64 and win-x64; 419 found the same). So the Intel Mac server cannot make embeddings, key, BPM or
mood. The server must say so clearly:
- Found at implementation: it was not clear. The pipeline is created on the first track, so every track failed with
  a DllNotFoundException, each with an error and a stack trace in the log, and each was recorded as failed.
- Added: `Coral.Inference/SoundAnalysisSupport.cs` looks once for ONNX Runtime's CPU library file, next to the app
  (a publish) or in `runtimes/<rid>/native` (a build without a RID). It loads nothing: `NativeLibrary.TryLoad`
  does not call `OnnxRuntimeLoader`'s DllImport resolver (checked with a test program), so loading it would put a
  second ONNX Runtime in a process that uses the GPU build. If the file is not there,
  the embedding worker skips every track and logs one line, and `/api/health` has a `sound-analysis` entry,
  Degraded, with the line below. No API type changes, so openapi.json stays the same. Checked by removing
  `libonnxruntime.so` from a linux-x64 zip: the log line and the health line appear, and the rest of the check passes.
- The README's Intel Mac line says sound analysis does not run there.

## Tests

`src/server/Coral.Api/Packaging/check-server.py <server folder> <tests/Content> <test-media>` (Python, run with `-I`;
every runner has Python 3). In `server.yml`'s `check` job, on a new runner with no .NET:

1. Unpack the zip (`unzip`, or `Expand-Archive` on Windows) and check the executable bits.
2. Run every command line of the table above with the zip's `ffprobe` and `ffmpeg` on each file of libmpv.yml's
   test media: probe, FLAC, ALAC and AAC (`aac`, or `aac_at` on macOS) to a file and to HLS (`-ar` for DSD as the
   server adds it), remux to HLS for the codecs HLS carries, the stdin segmenter, and the sound analysis decode.
3. Make one 80 s FLAC track with the zip's ffmpeg (sound analysis skips tracks under 60 s), as 420's check does.
4. Start `Coral.Api` on a free port of 127.0.0.1 with an empty data folder, an empty config folder and a PATH with
   no ffmpeg (system folders only; the script fails if ffmpeg is still found on it). The log must say the bundled
   programs are used.
5. Register the first user (`POST /api/auth/register`), add the music folder (`POST /api/music-folders`, as Desktop's
   check does), wait for the albums, read a track and the web page at `/`.
6. Transcode to AAC: `GET /api/stream/tracks/{id}` as HLS fMP4 AAC 256, then read the playlist and a segment. Also an
   AAC file (`delivery=original&quality=aac:256`). The test music is FLAC, so the server has no FLAC transcode to
   make: step 2 runs the FLAC and ALAC command lines.
7. Wait for sound analysis (`GET /api/sound-analysis` until not analysing, with embeddings). On osx-x64 this step
   checks that `/api/health` says sound analysis is not available. Step 2 still runs the analysis decode there.
8. Stop the server and print one line per step. On failure, print the server's log.

Runners: win-x64 on `windows-latest`, linux-x64 in an `ubuntu:22.04` container (the oldest glibc we claim),
linux-arm64 on `ubuntu-24.04-arm`, osx-arm64 on `macos-latest`, osx-x64 on `macos-latest` under Rosetta. The two
macOS checks wait for a Mac; the other three do not wait for them.

Local: `dotnet test` for the moved PATH code (a unit test of `BundledPrograms.UseOwn` with a temp folder: first on
PATH, once, nothing without ffmpeg, PATH kept when a program fails, still used when it is slow, both checked at the
same time), Desktop's `PackageCheck` tests, and a local run of the server's `package.sh`
for linux-x64 with a CI libmpv artifact if one can be read here (the box has no C compiler, so the programs cannot
be built here). CI runs the full check.

## Copy (before → after)

README: PR #286 rewrites the README and is still open. Main's README is unchanged today. Before writing, read main
again and fit the section into what is there then. The lines, as a new "Coral server" section after "Coral Desktop":
- — → "## Coral server"
- — → "Run Coral on a computer that stays on. Use it from a browser, the iOS app or Coral Desktop."
- — → "Download the zip for your system from the latest release. There are zips for Windows x64, Linux x64 and arm64, and macOS on Intel and Apple silicon."
- — → "Unzip it and start `Coral.Api` (`Coral.Api.exe` on Windows)."
- — → "The zip has its own ffmpeg and ffprobe. Coral uses them to transcode and to analyse sound."
- — → "To use your own ffmpeg, delete `ffmpeg` and `ffprobe` from the folder. Coral then uses the ones on PATH."
- — → "On Linux, the bundled ffmpeg needs glibc 2.35 or newer. On older systems, Coral uses the ffmpeg on PATH."
- — → "On macOS, run `xattr -dr com.apple.quarantine <folder>` once after you unzip it. The server is not signed."
- — → "On Intel Macs, sound analysis does not run."

Server log (at start, one of):
- — → "Using ffmpeg and ffprobe in {Folder}" (Information)
- — → "The bundled ffmpeg does not start ({Problem}). Coral uses ffmpeg from PATH." (Warning)
- — → "{Programs} took more than 20 s to start. Coral uses the bundled programs." (Warning)
- — → "Tracks won't be analysed: Sound analysis is not available on this computer. ({Reason})" (Warning, osx-x64,
  with the worker's existing prefix)
- — → "Sound analysis is not available on this computer." (the `/api/health` text)

`src/tools/libmpv-build/README.md`: "the `ffmpeg` and `ffprobe` programs that Desktop's built-in server runs" →
"the `ffmpeg` and `ffprobe` programs that Coral's server runs, in Desktop and in the server zips". The workflow
summary line "Pull request build. Nothing was published." stays.

## Files

- `.github/workflows/create-release.yml`: drop linux-arm, five server calls, PR paths, header.
- `.github/workflows/server.yml`: new (package and check).
- `src/server/Coral.Api/Packaging/package.sh`, `check-server.py`: new.
- `src/server/Coral.Api/Coral.Api.csproj`: import `Programs.targets` when `CoralBundlePrograms=true`.
- `src/server/Coral.Api/CoralServer.cs`: call `BundledPrograms.UseOwn()`, the log lines, the `sound-analysis`
  health entry if needed.
- `src/lib/Coral.Inference/SoundAnalysisSupport.cs`: new. `src/server/Coral.Api/Workers/EmbeddingWorker.cs`: skip
  analysis when ONNX Runtime cannot load.
- `src/lib/Coral.Encoders/BundledPrograms.cs`: new.
- `src/clients/Coral.Desktop/Program.cs`: remove `UseOwnPrograms`.
- `src/clients/Coral.Desktop/Coral.Desktop.csproj`: import `Programs.targets`.
- `src/clients/Coral.Desktop/Packaging/package.sh`: source `sources.sh`.
- `src/tools/libmpv-build/Programs.targets`, `sources.sh` (`sources_of`, `sources_header`, `sources_ffmpeg`): new.
  `README.md`: the lines above, and how the server finds the programs.
- `tests/lib/Coral.Encoders.Tests/BundledProgramsTests.cs`: the `UseOwn` tests.
- `README.md`: the server section.

## Decided (2026-12-22)

- Deleting the two files is how an admin uses their own ffmpeg. No new setting or variable.
- The bundled programs are used unless one fails to start or exits with an error (`-version`, once at start, both at
  the same time). A timeout (20 s) keeps them and logs it. (First 5 s and PATH on a timeout; changed by the user:
  a slow first start is no failed start.)
- osx-x64: the check runs the analysis decode and checks that the server says analysis is not available.
- macOS signing for the server and the smaller Docker image are follow-ups. The PR gives their numbers
  (Check 2 and Check 3) and builds neither.
- `.github/` changes: the user approves the push. No tag and no release.
