# 420: Release Coral Desktop with the built-in server (Windows, macOS, Linux)

## Goal

A release has Coral Desktop for win-x64, osx-arm64 and linux-x64 next to the standalone server. Each package is
self-contained (no .NET needed). It has the built-in server, Coral's own libmpv and its licenses, and the programs the
server needs to transcode and analyse sound. A pull request that touches Desktop or its packaging builds and checks the
packages without publishing anything. On a `v*` tag, the macOS app is signed and notarised when the `release`
environment has the five keys.

Out of scope: other devices connecting to Desktop's built-in server, other RIDs (follow-up), a Windows certificate,
installers, auto-update.

## What is in each package

| | Bundled | Downloaded on first use |
|---|---|---|
| .NET runtime, Avalonia, ASP.NET Core (the built-in server) | yes (self-contained publish) | |
| libmpv (`src/tools/libmpv-build`) + `licenses/libmpv/` + `BUILDINFO.txt` | yes | |
| `ffmpeg` and `ffprobe` (new, built by `libmpv-build` from the same FFmpeg commit, LGPL) + `licenses/ffmpeg/` | yes | |
| SkiaSharp (artwork), DuckDB, SQLite, ONNX Runtime (CPU) native libraries | yes (NuGet runtime assets) | |
| Sound analysis models: embedding model 18.6 MB, mood models about 3.5 MB (`cdn.nectarine.sh`, checked by SHA-256) | | when sound analysis first runs (as today) |
| GPU files (NVIDIA, Windows and Linux) | | only when the user turns on GPU analysis (as today) |
| The web client (`wwwroot`) | no: the built-in server opens no port, so nobody can load it | |
| `qaac` (Windows AAC) | no: Apple's, not redistributable. FFmpeg's AAC encoder is the fallback, as today | |

Why ffmpeg must be bundled: the server runs `ffmpeg` and `ffprobe` from PATH (Coral.Encoders, Coral.Inference,
indexer). Without them there is no transcoding, no HLS and no sound analysis. A Mac app opened from Finder has no
Homebrew on PATH, and Windows has no ffmpeg. Desktop puts its own folder first on PATH at start (`Program.Main`), so
the built-in server finds the bundled copies.

Why build ffmpeg ourselves: `libmpv-build` already builds FFmpeg for all three RIDs with the same toolchains and
license rules. A pinned download from a third party has no LGPL macOS arm64 build. The program build is a second,
small FFmpeg configure (`--disable-everything` plus what Coral uses):
- every audio decoder in `audio-decoders.txt`, every non-streaming demuxer, every parser
- encoders `aac`, `alac`, `flac`, `pcm_f32le`, `pcm_s16le`, plus `aac_at` on macOS (AudioToolbox, `FfmpegForMacOS`)
- muxers `hls`, `mp4`, `ipod`, `mov`, `adts`, `flac`, `wav`, `mpegts`, `null`
- bitstream filter `aac_adtstoasc`, the filters `aformat`, `aresample`, `anull`, `abuffer`, `abuffersink`, `format`
- protocols `file`, `pipe`, `fd` (FFmpeg 8 reads `-i -` through `fd`). No network protocols, so Linux needs no
  mbedTLS and stays LGPLv2.1+

Built and tried here for linux-x64 (a conda gcc, as the box has none): `ffmpeg` and `ffprobe` are 7 MB each, need
only libc and libm, and ran every command Coral uses (AAC, ALAC and FLAC transcodes, a remux, HLS fMP4, ADTS from a
pipe, the WAV pipe for sound analysis, ffprobe JSON).

It goes to `output/<rid>/programs/` (`ffmpeg`, `ffprobe`, `licenses/`), so the csproj's `libmpv*` glob is untouched.

The csproj copies `programs/` (to the app folder, its licenses to `licenses/ffmpeg/`) only when
`$(CoralLibmpvDir)$(CoralLibmpvRid)\programs` exists, as it does for `BUILDINFO.txt`. A folder with only libmpv,
such as the try copy's (`.kiruna/try-desktop.ps1`, task 429, `-p:CoralLibmpvDir=%LOCALAPPDATA%\Coral Try\libmpv\`),
builds as today, and its built-in server uses the PC's ffmpeg from PATH. The try folder's one-time setup in
`.kiruna/README.md` does not change. The `libmpv-win-x64` artifact now also has `programs/`, so a fresh download of
it gives the try copy the bundled ffmpeg too. One sentence in that README says so.

### Sizes

Measured here: `dotnet publish src/clients/Coral.Desktop -c Release -r linux-x64 --self-contained` is 245 MB in 466
files, and 97 MB compressed. The biggest parts: DuckDB 55 MB, ONNX Runtime 34 MB, CoreLib 18 MB, Skia 9 MB. libmpv
and the two ffmpeg programs add an estimated 30 to 40 MB unpacked.

Built here with `Packaging/package.sh linux-x64` (with the real ffmpeg programs, and no libmpv, which the box can't
build): the AppImage is 95 MB (zstd squashfs), 256 MB unpacked, without the 13 language folders. The Windows zip
built the same way is 98 MB. Estimates per package with libmpv:

| Package | Download | Unpacked |
|---|---|---|
| `coral-desktop-<version>-windows-x64.zip` | about 120 MB | about 290 MB (adds the Windows SDK projection) |
| `coral-desktop-<version>-macos-arm64.zip` (Coral.app) | about 110 MB | about 270 MB |
| `coral-desktop-<version>-linux-x64.AppImage` | about 105 MB | about 270 MB (mounted, never unpacked) |

The PR gives the real sizes from CI. `SatelliteResourceLanguages=en` drops the 13 resource folders (cs, de, …), as the
app is English only.

## Package formats (recommendation)

- **Windows: zip.** Unzip the `Coral` folder, run `Coral.Desktop.exe`. An installer needs a signing certificate to be
  worth it (SmartScreen warns either way) and adds a tool (Inno Setup/WiX). Follow-up once there is a certificate.
- **macOS: `Coral.app` in a zip**, made with `ditto -c -k --keepParent` (keeps signatures and the stapled ticket). A
  DMG adds steps and nothing for one app. The bundle: `Contents/MacOS/` holds the whole publish output
  (`LibMpv.Candidates()` already looks there), `Contents/Info.plist` (bundle id `app.coral.desktop`, like
  `app.coral.ios`; name Coral; version from `VERSION`; `LSMinimumSystemVersion` 13.0, libmpv's minimum),
  `Contents/Resources/Coral.icns`.
- **Linux: one AppImage**, `coral-desktop-<version>-linux-x64.AppImage` (the user's choice, 2026-12-22; no second
  format). See [The AppImage](#the-appimage).

Icons: `Packaging/icons.py` (Python standard library only) writes `Coral.ico` and `Coral.icns` from the existing
`Assets/logo.png` (256 px, stored as PNG inside both formats) at package time. Nothing binary is added to the repo. The
Windows build gets `-p:CoralAppIcon=<Coral.ico>`, which the csproj turns into `ApplicationIcon`. Other builds have
no icon file and change nothing.

## The AppImage

Built in the `desktop` job on ubuntu-latest, from the same publish output (`Packaging/package.sh linux-x64`):
- AppDir: `AppRun` (`Packaging/linux/AppRun`, a shell script that starts `usr/lib/coral/Coral.Desktop`), `coral.desktop`
  (Name=Coral, Categories=AudioVideo;Audio;Player;, StartupWMClass=Coral.Desktop, which is Avalonia's X11 WM_CLASS:
  the entry assembly's name), `coral.png` and `.DirIcon` from `Assets/logo.png`, and the same in
  `usr/share/applications` and `usr/share/icons/hicolor/256x256/apps`. The MPRIS DesktopEntry is already `coral`.
- Tools, pinned and checked by SHA-256 in `package.sh`, like oasdiff in `dotnet.yml`:
  - appimagetool 1.9.1 (`appimagetool-x86_64.AppImage`, `ed4ce84f…`)
  - the static type 2 runtime, release 20251108 (`runtime-x86_64`, `2fca8b44…`), given with `--runtime-file`, so
    appimagetool never downloads one. appimagetool runs with `APPIMAGE_EXTRACT_AND_RUN=1`, so the build needs no FUSE.
    It needs `file` (on the runner).
- The runtime (type2-runtime `src/runtime/runtime.c`, `Makefile`) is linked statically with libfuse 3, squashfuse,
  zstd, zlib, mimalloc and musl, so users need no libfuse2. To mount, it looks on PATH for a setuid `fusermount` or
  `fusermount3` and needs `/dev/fuse`. Without them it prints "Cannot mount AppImage, please check your FUSE setup."
  and `--appimage-extract-and-run` (or `APPIMAGE_EXTRACT_AND_RUN=1`) extracts to `$TMPDIR` and runs from there.
- Its licenses, in `licenses/appimage-runtime/` (from `Packaging/linux/appimage-runtime/`): the full text, with its
  copyright lines, of each part, from the version the pinned runtime was built with, and a `README.txt` table of them.
  The versions come from the runtime's build scripts at tag 20251108, the version strings in `runtime-x86_64`, and
  Alpine 3.21's package index (the runtime is built on Alpine 3.21):
  - type2-runtime 20251108: MIT
  - libfuse 3.15.0 (`lib/`): LGPL 2.1 (`LGPL2.txt` and `LICENSE` from the release tarball, checked by the SHA-256 in
    the runtime's script)
  - squashfuse 0.5.2: BSD 2-Clause (from the tarball, checked the same way)
  - zstd 1.5.6: BSD 3-Clause
  - zlib 1.3.1: the zlib license (the notice in `zlib.h` 1.3.1)
  - mimalloc 2.1.7: MIT
  - musl 1.2.5: MIT (`COPYRIGHT` from the tarball, checked against Alpine's SHA-512)
- The other license folders have full texts too (checked against the sources at the pinned tags): `licenses/libmpv`
  has mpv's LGPL and Copyright, FFmpeg's LGPL, libplacebo, libass, freetype (with FTL), fribidi and harfbuzz, and
  mbedTLS's Apache 2.0 on Linux. Added: FFmpeg's `LICENSE.md` and `CREDITS` (which license covers what, and where
  its authors are) in `licenses/libmpv` and `licenses/ffmpeg`, and FFmpeg's GPLv3 text next to the Linux library's
  LGPLv3, which adds its terms to the GPLv3.

Inside an AppImage the app folder is a read-only mount with a new path at each start. Checked in the code:
- The bundled ffmpeg: `Program.UseOwnPrograms` puts `AppContext.BaseDirectory` on PATH in this process at each start.
  The server's ffmpeg and ffprobe are child processes and inherit that PATH. Nothing stores it.
- libmpv: `LibMpv.Candidates()` looks in `AppContext.BaseDirectory` at each start.
- Licenses are only files in the package. ONNX models (`Models`), GPU files (`gpu-runtime`), HLS, transcodes,
  artwork, plugins, data protection keys and the databases are all in the data folder (`PathSettings`). Desktop's
  logs, preferences, cache and lock are in its app data (`AppData`).
- The embedded server's content root is `AppContext.BaseDirectory`. It only reads `appsettings.json` there.
- Nothing restarts the app by its path: the GPU "Restart Coral" asks the user, and the built-in server restarts in the
  same process.
- Tried here: the check on the extracted app with its folder made read-only (`chmod -R a-w`): every step passed up to
  libmpv (the box has none), and no file in the folder changed.

CI runs the real AppImage twice:
- `desktop.yml` › `check` in the `ubuntu:22.04` container (no FUSE): `APPIMAGE_EXTRACT_AND_RUN=1`. The check's ffmpeg line must
  be in `/tmp/appimage_extracted_…`.
- `desktop.yml` › `check-fuse` on ubuntu-latest itself, mounted: `/dev/fuse`, `fusermount3` from `fuse3` if the image has no
  fusermount, the README's libraries (the runner is a server image with no PulseAudio, which libmpv needs; the
  first run failed on it), .NET removed. The ffmpeg line must be in `/tmp/.mount_…`. If FUSE does not work on the runner, this job
  fails, and the PR says so.

upload-artifact and a browser download drop the executable bit: `check-package.sh` runs `chmod +x`, and the README
says to.

## Sources of the LGPL parts

Each package has `licenses/SOURCES.txt` (`package.sh` writes it):
- the Coral commit it was built from (`https://github.com/<repo>/tree/<commit>`; a pull request's head commit, a
  tag's commit), and where the build scripts and options are in it: `src/tools/libmpv-build` (`build.sh`,
  `versions.sh`, `audio-decoders.txt`, the Dockerfiles) and `Packaging/package.sh`
- libmpv: each source linked into it (mpv, FFmpeg, libplacebo, libass, freetype, fribidi, harfbuzz, and mbedTLS on
  Linux) with its tag, commit and repository, from `licenses/libmpv/BUILDINFO.txt`
- ffmpeg and ffprobe: FFmpeg's tag, commit and repository, from `licenses/ffmpeg/BUILDINFO.txt`
- Linux: libfuse 3.15.0 (its tarball URL and SHA-256), the type2-runtime 20251108 tree and its build scripts, and
  the runtime file's URL and SHA-256

`build.sh` now writes the repository URL next to each commit in `BUILDINFO.txt`, and the exact FFmpeg configure
options and mpv meson options (one per line). The libraries in a package come from the same `src/tools/libmpv-build`
as the commit named (CI's cache key is a hash of that folder).

LGPL 2.1, what it asks:
- Section 4 (libmpv and ffmpeg/ffprobe, which are LGPL code we distribute as object code): give the complete source
  with it, or "equivalent access to copy the source code from the same place".
- Section 6 (the AppImage runtime, a work linked statically with libfuse): say that libfuse is used and is under the
  LGPL, give a copy of the license, and allow changes for the user's own use. And one of: (a) give libfuse's source
  and the runtime's source or object code, so the user can link it again with a changed libfuse; (c) a written offer,
  valid 3 years; (d) equivalent access to copy those from the same place as the binary; (e) check the user already
  has them.

Concluded: the notice, the license copy and the relinking are covered (the runtime is MIT, its source and build
scripts are public and pinned, and `SOURCES.txt` names libfuse's exact tarball). What is not fully covered is the
"same place": the sources are linked from their upstream homes, which we don't control, and not offered next to the
release files. The strict way to meet sections 4 and 6(d) is to attach the sources to each GitHub release (libfuse
3.15.0's tarball, type2-runtime 20251108, and the libmpv and FFmpeg sources at the BUILDINFO commits). That is a
follow-up for `publish`; this task only names them.

## What the Linux package needs from the system

From `readelf -d` (the `Needs:` lines `build.sh` prints, in CI's libmpv builds of linux-x64 and linux-arm64, and the
libraries in the AppImage):
- `libmpv.so.2` needs `libasound.so.2` and `libpulse.so.0` (both, always: they are linked, so libmpv doesn't load
  without either, also with no sound server), plus glibc 2.35 or newer.
- `libSkiaSharp.so` needs `libfontconfig.so.1`. .NET and ONNX Runtime need `libstdc++.so.6` and `libgcc_s.so.1`,
  which every distro has.
- .NET loads ICU and OpenSSL 3 at run time (not in DT_NEEDED).
- ffmpeg and ffprobe need only glibc.
- The AppImage runtime needs FUSE (`fusermount3` or `fusermount`, `/dev/fuse`) to mount.

The README names these, with the Debian/Ubuntu and Fedora packages. The first FUSE check (on a server image with no
PulseAudio) showed that "ALSA or PulseAudio" was wrong: libmpv didn't load without `libpulse.so.0`.

Runners: a job that installs packages by name runs on the named release they belong to, never `ubuntu-latest`,
which moved to 26.04 (no `libicu74`): `check-fuse` and `verify-linux` (linux-x64) run on `ubuntu-24.04`. The
container check names its image (`ubuntu:22.04`), and the toolchains run in their Dockerfiles' named images. Jobs
on `ubuntu-latest`, `windows-latest` and `macos-latest` install nothing by a release's package name. One left on an
image's version: `macos-latest`'s Rosetta, which the osx-x64 verify needs (`arch -x86_64`). Apple plans to drop
Rosetta in a later macOS; when the image moves past it, that verify fails and needs a named runner.

## Version and tags

- The version comes from `VERSION`, as for the server.
- The tag check accepts `v<VERSION>` and `v<VERSION>-<suffix>` (suffix `[0-9A-Za-z.]+`, so `v2.0.0-beta.1`). Anything
  else fails, as today. A tag with a suffix is published as a GitHub pre-release.
- A tagged build passes `-p:Version=<tag without v>`, so Settings › About shows `2.0.0-beta.1`.
- Update notice: `GitHubReleaseSource` reads `/releases/latest`, which skips pre-releases, and `CoralVersion.TryParse`
  drops the suffix, so `2.0.0-beta.1` is never newer than `2.0.0`. Web, iOS and Desktop all read this one value from
  `/api/version`. A new test in `tests/lib/Coral.Api.Tests/UpdateCheckTests.cs` pins both parts.

## The workflow

`.github/workflows/create-release.yml`, with `name: Release`. Triggers: `v*` tags, `workflow_dispatch`, and
`pull_request` on `src/clients/Coral.Desktop/**`, `src/tools/libmpv-build/**`, `VERSION`, this workflow, `libmpv.yml` and `desktop.yml`. All
runners are GitHub-hosted (`ubuntu-latest`, `windows-latest`, `macos-latest`). The repo is public, so they cost no
minutes. No job uses the self-hosted `coral-ios-vm`.

| Job | Runs on | When | What |
|---|---|---|---|
| `version` | ubuntu | always | reads `VERSION`, checks the tag, outputs version and pre-release |
| `libmpv-windows`, `libmpv-linux`, `libmpv-macos` | (call `libmpv.yml` with `platform`) | always | each builds and verifies one platform's libmpv and ffmpeg programs; cached by a hash of the tracked files in `src/tools/libmpv-build` |
| `server` | ubuntu, matrix of 6 RIDs | tags and dispatch | today's server zips. The pnpm steps are replaced by `oven-sh/setup-bun` (the web app moved to bun, so today's job can't build it) |
| `desktop-windows`, `desktop-linux`, `desktop-macos` | (call `desktop.yml` with `rid`) | after that platform's libmpv passed | the package and its checks, below |
| `desktop.yml` › `package` | ubuntu (win-x64, linux-x64), macos (osx-arm64) | | `Packaging/package.sh <rid> <version>`: publish, add libmpv and ffmpeg, make the zip, AppImage or .app, upload as artifact |
| `desktop.yml` › `check` | fresh windows, ubuntu (in an `ubuntu:22.04` container), macos | | runs the package check below on the artifact, with no .NET. macOS also verifies the ad hoc signature after the zip, signs a copy ad hoc with the hardened runtime and checks it again (below) |
| `desktop.yml` › `check-fuse` | fresh ubuntu | linux-x64 | the AppImage mounted with FUSE, with the package check |
| `macos-sign` | fresh `macos-latest` | tags only, `environment: release` | signs, notarises, staples, checks, runs the package check on the signed app |
| `publish` | ubuntu | tags only, after every libmpv, package, check and the signing passed | `gh release create` (with `--prerelease` for a suffix) and uploads every zip. Replaces `vimtor/action-zip` and `svenstaro/upload-release-action` |

`libmpv.yml` gets `workflow_call` and an `actions/cache` step per build job (key: RID + a hash of the tracked files in
`src/tools/libmpv-build`, taken once before the build with `git ls-files -s | git hash-object`; the first CI run
showed `hashFiles` failing in the cache's post step, when the build's root-owned `work/` folder is there). A tag run reads main's cache.

One missing runner must not stop the other platforms (the second CI run: GitHub had no free Apple silicon runner,
and every package job was skipped). So:
- `libmpv.yml` takes a `platform` input (windows, linux or macos; empty for all). Release calls it three times, and
  each platform's `desktop.yml` call needs only its own. `publish` needs all of them.
- The test media is its own job (in the Windows toolchain image, as before), with the artifact named after the
  platform (`test-media-<platform>`), so the three calls don't clash.
- `libmpv.yml` no longer has a `pull_request` trigger: Release has the same paths and calls it, so a pull request that
  changes only libmpv-build still gets the full build and verify, once. Main keeps its push trigger: main's caches
  (which tags read) and the `libmpv-win-x64` artifact try copies use.
- macOS: one Mac job builds osx-arm64 and osx-x64 and verifies both (osx-x64 under Rosetta), and saves the cache
  only after both passed (`actions/cache/save`, `enableCrossOsArchive`). A `macos-cache` job on Linux restores it
  first; on a hit, it uploads both libraries and no Mac runs.

Mac jobs per pull request:

| Pull request changes | Before | After |
|---|---|---|
| `src/tools/libmpv-build` | 10: libmpv.yml on its own (2 builds, 2 verifies) and through Release (the same 4), Desktop package and check | 3: one libmpv job, Desktop package and check |
| only Desktop (libmpv cached) | 6: Release's libmpv (2 builds that restore the cache, 2 verifies), package, check | 2: package and check |

Action versions: `create-release.yml` uses `checkout@v3`, `setup-dotnet@v3`, `setup-node@v3.6.0`,
`pnpm/action-setup@v2`, `cache@v3`, `github-script@v4`. They become `checkout@v7`, `setup-dotnet@v6`,
`upload-artifact@v7`, `download-artifact@v8`, `setup-bun@v2`, each pinned to a commit SHA in this file. `github-script`
goes (the version is read in bash). `setup-node` and pnpm go (unused).

Permissions: `contents: read` at the top. Only `publish` gets `contents: write`.

### The package check (Done when)

A hidden command in the app itself: `Coral.Desktop --check-package <music folder>`. It runs before the one-per-user
lock and the window, so it needs no display. With `CORAL_Paths__Data` and `CORAL_DESKTOP_DATA` pointing at empty
folders it:
1. starts the built-in server through `ThisComputer`, as "Use this computer" does
2. signs in, adds the folder, waits for the scan (as `Library.WaitForAlbums` in the embedded tests)
3. reads a track's bytes, an album's artwork (Skia), and an AAC transcode and an HLS playlist (the bundled ffmpeg)
4. checks that `ffmpeg` and `ffprobe` resolve to the app's own folder
5. waits until sound analysis has an embedding for a track (ONNX Runtime and DuckDB; downloads the 22 MB of models)
6. loads libmpv and plays the track's local file with `ao=null` until its time passes 0.5 s
7. prints one line per step and exits 0, or names the failed step and exits 1

`Packaging/check-package.sh` copies `tests/Content` and runs it. The test tracks last 2 s, and sound analysis only
analyses tracks of 60 s or more, so the script first makes one 80 s track with the package's own ffmpeg
(`-stream_loop`). CI runs the script on each package:
- **Linux**: in `ubuntu:22.04` (the oldest glibc libmpv supports) with only `libicu70 libssl3 libasound2 libpulse0
  libfontconfig1 ca-certificates` (and git, for the checkout), running the AppImage with extract-and-run. This also
  proves the README's list for the server part. A second job runs the AppImage mounted with FUSE (above).
- **Windows**: moves `C:\Program Files\dotnet` away first. The check fails if the ffmpeg it finds is outside the
  app's folder.
- **macOS**: removes `/usr/local/share/dotnet` and `~/.dotnet`, runs `Coral.app/Contents/MacOS/Coral.Desktop`.
- Each job fails if `dotnet` is still on PATH.

`tests/clients/Coral.Desktop.EmbeddedTests/PackageCheckTests.cs` runs the same check in process against
`tests/Content` (libmpv, the bundled-path and sound analysis steps off: the box has no libmpv, and the tests
download no model).

Run here on the linux-x64 package from `package.sh`, with `env -i` and no `DOTNET_ROOT`: every step passed up to
libmpv, which failed as expected (the box has no libmpv).

## macOS signing and notarisation

Runner: GitHub's hosted `macos-latest` (Apple Silicon). Each job gets a new VM that is deleted after it, so the keys
never sit on a machine that runs pull request jobs. The `coral-ios-vm` Mac is never used here because it runs jobs for
agent branches.

- Only `macos-sign` names `environment: release`, and it runs only for `refs/tags/v*`. The user limits the
  environment to `v*` tags, so no branch or PR job can read the secrets. Nothing uses repository secrets.
- It counts the five secrets (`MACOS_CERTIFICATE_P12`, `MACOS_CERTIFICATE_PASSWORD`, `NOTARY_KEY_P8`, `NOTARY_KEY_ID`,
  `NOTARY_ISSUER_ID`):
  - none: uploads the ad hoc signed app with no hardened runtime (as `package.sh` made it and `desktop.yml`
    checked it) and writes "The macOS app is ad hoc signed. The release environment has no signing keys." to the job
    summary. A valid ad hoc signature matters: on Apple silicon an app with a broken or missing bundle signature
    shows as "damaged", with no Open Anyway
  - some: fails and names the missing ones
  - all five: signs. Any failure fails the job, and `publish` needs it, so an unsigned app is never published after
    a signing failure
- Signing (`Packaging/sign-macos.sh`, Apple's tools only: `security`, `codesign`, `xcrun notarytool`, `stapler`,
  `spctl`):
  1. a temporary keychain in `$RUNNER_TEMP` with a random password, the .p12 imported for `codesign` only. A last
     step with `if: always()` deletes the keychain and the decoded .p12 and .p8 files
  2. the old signatures removed from every Mach-O file first (`codesign --remove-signature`): codesign reads a
     signature it replaces and refuses ONNX Runtime 1.32.0's, whose signing time and secure timestamp are 181 s
     apart ("timestamps differ by 181 seconds", the first macOS package build)
  3. every file in `Contents/MacOS` signed with `--options runtime --timestamp`, then `Coral.Desktop` with the
     entitlements, then the bundle. No `--deep`. Every file, also the .dll, .json and license files of the .NET
     publish: codesign counts everything in `Contents/MacOS` as code, and one unsigned file there fails
     `codesign --verify --strict` ("code object is not signed at all"). A file that is not Mach-O keeps its signature
     in extended attributes, which `ditto` keeps in the zip. Moving those files to `Contents/Resources` would need
     .NET to load its assemblies from another folder, which a self-contained app does not support. Avalonia's own
     macOS guide signs every file the same way.
  4. `ditto` zip, `notarytool submit --wait` with the API key, `stapler staple`, zip again
  5. `codesign --verify --strict --verbose=2`, the hardened runtime flag, `spctl --assess --type execute`,
     `stapler validate`
- The same `sign-macos.sh sign <app> <mode>` signs all three ways: `adhoc` (`package.sh`, every build: ad hoc, no
  hardened runtime; what a release without keys publishes), `adhoc-hardened` (the pull request test) and a Developer
  ID identity (tags with keys).
- Pull request test, so the first tag isn't the first try (`desktop.yml` › `check` on macOS, no secrets): verify the `adhoc`
  app after the artifact's unzip, run the package check; sign a copy `adhoc-hardened` with
  `Packaging/Coral.adhoc.entitlements`, zip and unzip it with `ditto`, `codesign --verify --strict` and the hardened
  runtime flag, run the package check again. Ad hoc signatures have no team id, so library validation would refuse
  every library: `Coral.adhoc.entitlements` adds `disable-library-validation` to `allow-jit`. The real signing never
  uses that file.
- Secrets go in through `env:` of only the steps that use them (keys, keychain, notarise), and files in
  `$RUNNER_TEMP`, never on a command line that is echoed. No `set -x`. `security import` takes the .p12 password
  as an argument (it has no other way); GitHub masks it in the log.
- Entitlements (`Packaging/Coral.entitlements`), the fewest that work:
  - `com.apple.security.cs.allow-jit`: CoreCLR's JIT writes code into `MAP_JIT` memory. Without it the hardened
    runtime stops the app at start.
  - Library validation stays on: every library in the bundle (libmpv, SkiaSharp, DuckDB, ONNX Runtime, .NET's own) is
    re-signed with the same Developer ID, so `disable-library-validation` is not needed. The macOS app never loads the
    downloaded GPU files (NVIDIA only).
  - If the signed package check shows .NET needs more (for example `allow-unsigned-executable-memory`), it is added
    with the reason in the file. The package check after signing is what proves libmpv, Skia, DuckDB and ONNX Runtime
    still load.

## README

A "Coral Desktop" section in `README.md` (copy below): download, open, and what each system shows the first time.

## Copy (before → after)

README:
- — → "## Coral Desktop"
- — → "Coral Desktop plays the music on your computer. You need no separate server."
- — → "Download the file for your system from the latest release."
- — → "**Windows**: unzip the file and open `Coral.Desktop.exe`."
- — → "Windows shows "Windows protected your PC" the first time. The app is not signed yet. Select **More info**, then **Run anyway**."
- — → "**macOS** (Apple silicon): open the zip in Finder and move Coral to Applications. Open it."
- — → "A build that Apple has not notarised does not open the first time. macOS says it could not verify Coral. Select **Done**, then open **System Settings › Privacy & Security** and select **Open Anyway**."
- — → "**Linux** (x64, glibc 2.35 or newer): the file is an AppImage. Make it executable, then open it:"
- — → "`chmod +x coral-desktop-*-linux-x64.AppImage` and `./coral-desktop-*-linux-x64.AppImage`."
- — → "It needs these libraries. Most desktops have them. PipeWire desktops usually have the PulseAudio library too."
- — → table "Library | Debian, Ubuntu | Fedora": "ALSA (`libasound.so.2`) | `libasound2` (`libasound2t64` on Ubuntu 24.04 and newer) | `alsa-lib`", "PulseAudio client (`libpulse.so.0`), also without a PulseAudio server | `libpulse0` | `pulseaudio-libs`", "fontconfig | `libfontconfig1` | `fontconfig`", "ICU | `libicu72`, `libicu74` or your release's `libicu` | `libicu`", "OpenSSL 3 | `libssl3` (`libssl3t64` on Ubuntu 24.04 and newer) | `openssl-libs`", "FUSE, to open the AppImage | `fuse3` | `fuse3`"
- — → "Without FUSE, the AppImage says it cannot mount. Install `fuse3`, or run it with `--appimage-extract-and-run`."

`coral.desktop` (Linux menu):
- — → "Name=Coral"
- — → "Comment=Play the music on this computer"
- — → "On first start, pick **Use this computer** and then your music folder."

Package check (log lines, `Coral.Desktop --check-package`; the errors after "Check failed" are for CI logs):
- — → "Server started"
- — → "Scanned {n} albums"
- — → "Read {track} ({bytes} bytes)"
- — → "Read artwork"
- — → "ffmpeg: {path}"
- — → "ffprobe: {path}"
- — → "Transcoded to AAC"
- — → "Sound analysis done"
- — → "libmpv played {track}"
- — → "Check passed"
- — → "Check failed: {step}. {error}"

`.kiruna/README.md` (try copy setup):
- — → "The artifact also has `programs\` with ffmpeg and ffprobe. Without it, the try copy uses ffmpeg from PATH."

Job summaries:
- — → "The macOS app is ad hoc signed. The release environment has no signing keys."
- — → "Missing secrets: {names}."
- — → "Signed and notarised."
- — → "Pull request build. Nothing was published."

The app's own screens do not change.

## Files

- `.github/workflows/create-release.yml`: rewritten as above
- `.github/workflows/libmpv.yml`: `workflow_call`, cache
- `src/tools/libmpv-build/build.sh`, `README.md`: the ffmpeg programs
- `src/clients/Coral.Desktop/Coral.Desktop.csproj`: copy `programs/` and its licenses, `ApplicationIcon` from
  `CoralAppIcon`, `SatelliteResourceLanguages`, and `Product`, `AssemblyTitle` and `Company` "Coral" for the .exe's
  version resource
- `src/clients/Coral.Desktop/Program.cs`: the app folder first on PATH, `--check-package`
- `src/clients/Coral.Desktop/Services/PackageCheck.cs` (new)
- `src/clients/Coral.Desktop/Packaging/linux/` (new): `AppRun`, `coral.desktop`, `appimage-runtime/` (license texts)
- `src/clients/Coral.Desktop/Packaging/` (new): `package.sh`, `Info.plist`, `Coral.entitlements`,
  `Coral.adhoc.entitlements`, `sign-macos.sh`, `check-package.sh`, `icons.py`, `check-exe.py`
- `.github/scripts/check-api-version.sh`: skips tags with a suffix; `check-api-version.test.sh` (new), run by
  `dotnet.yml`; `docs/versioning.md` says so
- `tests/clients/Coral.Desktop.EmbeddedTests/PackageCheckTests.cs` (new)
- `tests/lib/Coral.Api.Tests/UpdateCheckTests.cs`: pre-release test
- `README.md`: the Coral Desktop section
- `.kiruna/README.md`: one sentence on `programs/` in the try folder's libmpv artifact

## How it is tested

Which check runs on which package, in CI on every pull request and tag:

| Check | Windows zip | Linux AppImage | macOS ad hoc | macOS ad hoc, hardened | macOS Developer ID (tag with keys) |
|---|---|---|---|---|---|
| icon and version resource (`check-exe.py`) | yes | | | | |
| `codesign --verify --strict` after the zip | | | yes | yes | yes |
| hardened runtime flag | | | no runtime (checked) | yes | yes |
| `spctl`, `stapler validate` | | | | | yes |
| package check, no .NET on the runner | yes | yes: extract-and-run in `ubuntu:22.04`, and mounted on ubuntu-latest | yes | yes | yes |

Not checked anywhere by CI: the app's window and menus (the check starts the server part), SmartScreen and
Gatekeeper prompts as a user sees them after a browser download, audio output and media keys on real hardware, and
unzipping with tools other than `ditto` and Finder.

Here in the box: `dotnet test` of `Coral.Desktop.EmbeddedTests`, `Coral.Desktop.Tests` and `UpdateCheckTests`;
`check-api-version.test.sh`; `actionlint` on the workflows; `package.sh linux-x64` and `win-x64` (with stand-in
libmpv files), `check-exe.py` on the Windows exe, and `check-package.sh` on the Linux package (every step but libmpv,
which the box lacks); the AppImage with `APPIMAGE_EXTRACT_AND_RUN=1` (the same, ffmpeg from
`/tmp/appimage_extracted_…`). The box has no `/dev/fuse`, so the mounted run is CI only. Nothing on macOS: that runs
first in the pull request's CI.

## Steps for the user (in the PR)

1. Repository Settings › Environments › New environment, named `release`.
2. Deployment branches and tags: "Selected branches and tags", add a tag rule `v*`. Optional: a required reviewer.
3. Add the five environment secrets with exactly these names: `MACOS_CERTIFICATE_P12` (the Developer ID Application
   .p12 as base64: `base64 -i cert.p12 | pbcopy`), `MACOS_CERTIFICATE_PASSWORD`, `NOTARY_KEY_P8` (the .p8 as base64),
   `NOTARY_KEY_ID`, `NOTARY_ISSUER_ID`.
4. Merge with `VERSION` at 2.0.0 and push the tag `v2.0.0-beta.1`. It becomes a pre-release.

## The Windows .exe

The win-x64 package is built on Linux. The SDK writes the icon and the version resource there too: checked on a
package built here (a 256 px icon; ProductName Coral, ProductVersion `2.0.0-beta.1+<commit>`, FileVersion 2.0.0.0).
`package.sh` runs `Packaging/check-exe.py` on every Windows build, which reads the PE resources and fails without
the icon or a Coral version resource for this version. So it stays on `ubuntu-latest`.

## API version check and pre-releases

`.github/scripts/check-api-version.sh` compared with the newest `v*` tag, so a `v2.0.0-beta.1` tag would have become
the release it compares with. It now takes only tags of the form `v1.2.3`. `check-api-version.test.sh` makes a
scratch repo with a stand-in oasdiff and checks: no tag, a release and a later pre-release (compares with the
release), a release after the pre-release, and only a pre-release (nothing to compare). The old script fails it.

## Decided (2026-12-22)

- ffmpeg is built in `libmpv-build`.
- The pull request paths stay as planned. No run on every push to main.
- Other RIDs are a follow-up.
- No tag and no release from this task. Auto-merge stays off.
