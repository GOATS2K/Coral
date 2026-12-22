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
files, and 97 MB as tar.gz. The biggest parts: DuckDB 55 MB, ONNX Runtime 34 MB, CoreLib 18 MB, Skia 9 MB. libmpv
and the two ffmpeg programs add an estimated 30 to 40 MB unpacked.

Built here with `Packaging/package.sh linux-x64` (with the real ffmpeg programs, and no libmpv, which the box can't
build): 103 MB as tar.gz, 256 MB unpacked, without the 13 language folders. Estimates per package:

| Package | Download | Unpacked |
|---|---|---|
| `coral-desktop-<version>-windows-x64.zip` | about 120 MB | about 290 MB (adds the Windows SDK projection) |
| `coral-desktop-<version>-macos-arm64.zip` (Coral.app) | about 110 MB | about 270 MB |
| `coral-desktop-<version>-linux-x64.tar.gz` | about 110 MB | about 270 MB |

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
- **Linux: tar.gz** (keeps the executable bits), with one `Coral` folder, as in the Windows zip. Unpack, run
  `./Coral/Coral.Desktop`. AppImage or Flatpak is a follow-up.

Icons: `Packaging/icons.py` (Python standard library only) writes `Coral.ico` and `Coral.icns` from the existing
`Assets/logo.png` (256 px, stored as PNG inside both formats) at package time. Nothing binary is added to the repo. The
Windows build gets `-p:CoralAppIcon=<Coral.ico>`, which the csproj turns into `ApplicationIcon`. Other builds have
no icon file and change nothing.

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
`pull_request` on `src/clients/Coral.Desktop/**`, `src/tools/libmpv-build/**`, `VERSION` and the two workflows. All
runners are GitHub-hosted (`ubuntu-latest`, `windows-latest`, `macos-latest`). The repo is public, so they cost no
minutes. No job uses the self-hosted `coral-ios-vm`.

| Job | Runs on | When | What |
|---|---|---|---|
| `version` | ubuntu | always | reads `VERSION`, checks the tag, outputs version and pre-release |
| `libmpv` | (calls `libmpv.yml`) | always | builds libmpv and the ffmpeg programs and verifies them; cached by the hash of `src/tools/libmpv-build/**` |
| `server` | ubuntu, matrix of 6 RIDs | tags and dispatch | today's server zips. The pnpm steps are replaced by `oven-sh/setup-bun` (the web app moved to bun, so today's job can't build it) |
| `desktop` | ubuntu (win-x64, linux-x64), macos (osx-arm64) | always | `Packaging/package.sh <rid> <version>`: publish, add libmpv and ffmpeg, make the zip/tar.gz/.app, upload as artifact |
| `desktop-check` | fresh windows, ubuntu (in an `ubuntu:22.04` container), macos | always | runs the package check below on the artifact, with no .NET. macOS also verifies the ad hoc signature after the zip, signs a copy ad hoc with the hardened runtime and checks it again (below) |
| `macos-sign` | fresh `macos-latest` | tags only, `environment: release` | signs, notarises, staples, checks, runs the package check on the signed app |
| `publish` | ubuntu | tags only | `gh release create` (with `--prerelease` for a suffix) and uploads every zip. Replaces `vimtor/action-zip` and `svenstaro/upload-release-action` |

`libmpv.yml` gets `workflow_call` and an `actions/cache` step per build job (key: RID + hash of
`src/tools/libmpv-build/**`). A tag run reads main's cache. Its other steps and versions stay as they are.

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
  libfontconfig1 ca-certificates` (and git, for the checkout). This also proves the README's list for the server part.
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
  - none: uploads the ad hoc signed app with no hardened runtime (as `package.sh` made it and `desktop-check`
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
  2. every file in `Contents/MacOS` signed with `--options runtime --timestamp`, then `Coral.Desktop` with the
     entitlements, then the bundle. No `--deep`. Every file, also the .dll, .json and license files of the .NET
     publish: codesign counts everything in `Contents/MacOS` as code, and one unsigned file there fails
     `codesign --verify --strict` ("code object is not signed at all"). A file that is not Mach-O keeps its signature
     in extended attributes, which `ditto` keeps in the zip. Moving those files to `Contents/Resources` would need
     .NET to load its assemblies from another folder, which a self-contained app does not support. Avalonia's own
     macOS guide signs every file the same way.
  3. `ditto` zip, `notarytool submit --wait` with the API key, `stapler staple`, zip again
  4. `codesign --verify --strict --verbose=2`, the hardened runtime flag, `spctl --assess --type execute`,
     `stapler validate`
- The same `sign-macos.sh sign <app> <mode>` signs all three ways: `adhoc` (`package.sh`, every build: ad hoc, no
  hardened runtime; what a release without keys publishes), `adhoc-hardened` (the pull request test) and a Developer
  ID identity (tags with keys).
- Pull request test, so the first tag isn't the first try (`desktop-check` on macOS, no secrets): verify the `adhoc`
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
- — → "**Linux** (x64, glibc 2.35 or newer): unpack the file and run `Coral.Desktop` in the `Coral` folder."
- — → "It needs ALSA or PulseAudio, fontconfig, ICU and OpenSSL. Most desktops have them."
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

| Check | Windows zip | Linux tar.gz | macOS ad hoc | macOS ad hoc, hardened | macOS Developer ID (tag with keys) |
|---|---|---|---|---|---|
| icon and version resource (`check-exe.py`) | yes | | | | |
| `codesign --verify --strict` after the zip | | | yes | yes | yes |
| hardened runtime flag | | | no runtime (checked) | yes | yes |
| `spctl`, `stapler validate` | | | | | yes |
| package check, no .NET on the runner | yes | yes (`ubuntu:22.04`) | yes | yes | yes |

Not checked anywhere by CI: the app's window and menus (the check starts the server part), SmartScreen and
Gatekeeper prompts as a user sees them after a browser download, audio output and media keys on real hardware, and
unzipping with tools other than `ditto` and Finder.

Here in the box: `dotnet test` of `Coral.Desktop.EmbeddedTests`, `Coral.Desktop.Tests` and `UpdateCheckTests`;
`check-api-version.test.sh`; `actionlint` on the workflows; `package.sh linux-x64` and `win-x64` (with stand-in
libmpv files), `check-exe.py` on the Windows exe, and `check-package.sh` on the Linux package (every step but libmpv,
which the box lacks). Nothing on macOS: that runs first in the pull request's CI.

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
