# 445: Sign and notarise the macOS server zips

## Goal

On a v* tag with the five signing secrets, the osx-arm64 and osx-x64 server zips are published with every Mach-O
file signed with the Developer ID, the hardened runtime and a secure timestamp, and notarised. A new user unzips the
download and starts `Coral.Api` with no `xattr` step. Pull requests test the same signing path ad hoc on the Macs
they already use. In the first beta, v2.1.0-beta.1.

Also (the user, 2026-12-23): `sign-macos.sh` notarises in two steps, upload then wait. The submission id is in the log
at once, and a timeout fails with a line that has the id.

## What was checked

### What the server folder holds on macOS

A `dotnet publish -r osx-arm64` of this branch (as `package.sh`, without the web app) gives these Mach-O files:

| File | What |
| --- | --- |
| `Coral.Api` | the single-file app (.NET's runtime is linked into this host) |
| `libSkiaSharp.dylib`, `libduckdb.dylib`, `libe_sqlite3.dylib`, `libonnxruntime.dylib` | NuGet native libraries |
| `ffmpeg`, `ffprobe` | libmpv-build's programs, linked statically, ad hoc signed by build.sh |

The rest (`.pdb`, `.json`, `wwwroot`, `licenses`) is not Mach-O and needs no signature. A plain folder has no bundle
seal, so those files stay as they are. Task 443 may leave some of them out. The signing finds Mach-O files by
looking at each file, so 443's changes don't clash with it.

### Does the single-file Coral.Api unpack native libraries at start?

No. `Coral.Api.csproj` sets `PublishSingleFile` with no `IncludeNativeLibrariesForSelfExtract` or
`IncludeAllContentForSelfExtract`. So the four `.dylib` files stay next to `Coral.Api` (the publish above shows them
there), and the bundle holds only managed assemblies, which .NET reads from memory (compressed too). Nothing is
written to `$TMPDIR/.net` at start. So every library that loads is a file in the zip, signed by us.

To keep this true, the Mac checks run the server with `DOTNET_BUNDLE_EXTRACT_BASE_DIR` set to an empty folder and
fail when anything was written there.

### Library validation and entitlements

- `Coral.Api` gets `Coral.entitlements` (only `com.apple.security.cs.allow-jit`), the file Coral Desktop already
  uses. CoreCLR needs it for its JIT. Microsoft lists four default entitlements for .NET's own `dotnet` host
  (learn.microsoft.com, "macOS Catalina Notarization"). Desktop runs with only allow-jit under the hardened runtime
  since 420, and the server's runtime is the same CoreCLR. So the server uses the same file.
- Library validation stays on for the Developer ID build: `Coral.Api` and the four libraries are signed with the same
  team id.
- `ffmpeg` and `ffprobe` get the hardened runtime and no entitlements. They load only system libraries.
- The ad hoc pull request test uses `Coral.adhoc.entitlements` (allow-jit and disable-library-validation), the same
  file Desktop's test uses. Ad hoc signatures have no team id, so library validation would refuse every library.
  This means the pull request test can't test library validation. The tag's check does (below).

### Stapling (Apple's documentation, "Customizing the notarization workflow")

- "While you can notarize a ZIP archive, you can't staple to it directly."
- "Although tickets are created for standalone binaries, it's not currently possible to staple tickets to them."
- The notary service "also publishes that ticket online where Gatekeeper can find it" ("Notarizing macOS software
  before distribution").

So the server zips have no stapled ticket. On first start of a quarantined `Coral.Api`, `ffmpeg` or `ffprobe`,
Gatekeeper looks the ticket up online. The first start needs the internet. Not checked: what Gatekeeper does offline
on that first start (we expect the same "could not verify" block as today).

### How vpk notarises (pack-macos.sh, the coral-notary profile)

Read in Velopack's source at tag 1.2.161 (`OsxBuildTools.Notarize`, `OsxPackCommandRunner.CodeSign`):

- vpk runs `xcrun notarytool submit -f json --wait --keychain-profile coral-notary` and reads the output only when
  the process ends. There is no `--timeout`, so a slow answer waits until the job's own timeout (6 hours) and the job
  is cancelled with no id in the log.
- On a failure it runs `notarytool log <id>` without `--keychain`, so the profile in our temporary keychain is not
  found, and the log is lost.
- vpk has no option to submit without waiting.

So the same can't hold inside vpk. **Change:** `pack-macos.sh` gives vpk no `--notaryProfile`. vpk still adds
UpdateMac, signs it and the bundle with our identity, and writes the portable zip, the full package and the feed.
Then `pack-macos.sh` unpacks the portable zip, notarises that `Coral.app` with `sign-macos.sh notarise` (upload, then
wait), staples it, and zips it again with vpk's own `ditto` options (`-c -k --rsrc --keepParent --sequesterRsrc`).

- The full package (`.nupkg`) and its SHA-256 in the feed stay as vpk wrote them. The app in it is the same signed
  app, so the same ticket covers it online. It has no stapled ticket. That doesn't matter for updates: Coral
  downloads them with HttpClient, which sets no quarantine flag, so Gatekeeper doesn't check them (438's plan).
  `check-update.sh` checks the update with `codesign --strict` and the team, as today.
- `sign-macos.sh profile` is then unused and is removed. `keychain-path` stays (vpk signs with it).

## What changes

### 1. sign-macos.sh

New commands, and notarising in two steps:

| Command | What it does |
| --- | --- |
| `sign-folder <folder> <mode>` | every Mach-O file in the folder (found with `file`): old signatures off, then each library and program with the mode's options, then `Coral.Api` with the mode's entitlements. Same modes and `options_for` as `sign` |
| `verify-folder <folder> <mode>` | `codesign --verify --strict` on each Mach-O file, the hardened runtime on each (except mode `adhoc`). For a Developer ID: the same team id on each, and `spctl --assess --type execute` on `Coral.Api`, `ffmpeg` and `ffprobe` |
| `notarise-submit <file>` | uploads a `.zip` (or zips a `.app` first) without `--wait` and prints the submission id at once |
| `notarise-wait <id>` | `notarytool wait <id> --timeout 30m`, then `notarytool info <id>` for the status; when it isn't Accepted, `notarytool log <id>`, then fails |
| `notarise <app>` | as today for Desktop: `notarise-submit`, `notarise-wait`, `stapler staple` |

- `sign` and `sign-folder` share one inner function (remove signatures, sign the others, sign the main file).
- The API key file is decoded once into `$secrets_dir` and deleted by `cleanup`, as today. No secret goes to the log.
- A job run again after a timeout gets a new runner, keychain and submission. Nothing from the first run is needed.
- The header and the usage line list the new commands.

### 2. Coral.entitlements and Coral.adhoc.entitlements

Only their comments change: they also name `Coral.Api` of the server zips. The keys stay the same.

### 3. pack-macos.sh

No `--notaryProfile`. Notarise, staple and zip again after vpk, as in "How vpk notarises". The header says so.

### 4. server.yml (pull requests and tags, no secrets)

The two Mac check jobs (osx-arm64, osx-x64) already exist. They now:

1. check out `src/clients/Coral.Desktop/Packaging` too (sparse checkout),
2. after Unpack: `sign-macos.sh sign-folder <folder> adhoc-hardened` and `verify-folder <folder> adhoc-hardened`,
3. run check-server.py on that signed folder, as today (transcoding; sound analysis on osx-arm64; osx-x64 under
   Rosetta reads the "not available" line), with `DOTNET_BUNDLE_EXTRACT_BASE_DIR` set to an empty folder that must
   stay empty.

No new macOS job. The zip upload stays on Linux.

### 5. create-release.yml: macos-sign signs the server zips too

One macOS job on a tag, the existing `macos-sign`. It already has the keychain and the five secrets, so the server
adds no Mac job and no second keychain.

- `needs` adds `server-macos-arm64` and `server-macos-x64` (their zips and their ad hoc checks passed).
- It downloads `server-osx-arm64`, `server-osx-x64` and `test-media-macos`. Sparse checkout adds
  `src/server/Coral.Api/Packaging`.
- **All five secrets:** after the keychain, for each zip: `unzip`, `sign-folder` with the identity, `verify-folder`
  (signature and team only, before notarising), `zip -qr9` again as `package.sh` does (keeps the executable bits),
  same file name. Then `notarise-submit` for both zips, then `notarise-wait` for each. Then Desktop's
  `pack-macos.sh` as today.
- **Check after notarising, with no .NET** (the step that already removes .NET): unzip each published zip into a new
  folder, put the quarantine flag on every file (as a browser download and Archive Utility do), run `verify-folder`
  (now with `spctl`), then check-server.py: osx-arm64 with sound analysis, osx-x64 with `--analysis unavailable`.
  This is the real check of library validation with the Developer ID.
- **No secrets:** copy the two zips as they are (unsigned, as today) and add a line to the step summary.
- **Some secrets:** the "Which keys" step fails, as today.
- It uploads the two zips as a new artifact `server-macos-release`. Both uploads in this job get `overwrite: true`,
  so a job run again after a cancel can upload again.
- `timeout-minutes: 120` on the job: up to three notary waits of 30 minutes, plus the checks.
- The `if: always()` cleanup step stays and deletes the keychain and key files.

`publish` downloads `server-win-x64`, `server-linux-x64`, `server-linux-arm64` and `server-macos-release` by name.
Today's `pattern: server-*` would also take the unsigned Mac zips, with the same file names. A signing or
notarising failure fails `macos-sign`, and `publish` needs it, so nothing is published. The header comment of the
workflow and of `macos-sign` say that it signs the server zips too.

### 6. README.md

The `xattr` line goes. docs/hosting.md is left to the other session (PR #286).

## Copy (before → after)

README.md:
- "On macOS, run `xattr -dr com.apple.quarantine <folder>` once after you unzip it. The server is not signed." → —

Log lines and the step summary:
- — → "Notarisation submitted: <id>"
- "Notarisation <id>: <status>" (stays)
- — → "The upload to the notary service failed."
- — → "Notarisation <id> had no answer after 30 minutes." and "To see the answer later, run xcrun notarytool info <id>."
- — → "Signed <mode>: <n> files in <folder>"
- — → "<file> has no hardened runtime."
- — → "<file> has another team id."
- — → "The macOS server zips are signed and notarised."
- — → "The macOS server zips are not signed. The release environment has no signing keys."
- — → "Coral.Api wrote files to DOTNET_BUNDLE_EXTRACT_BASE_DIR."

## Files

- `src/clients/Coral.Desktop/Packaging/sign-macos.sh`
- `src/clients/Coral.Desktop/Packaging/pack-macos.sh`
- `src/clients/Coral.Desktop/Packaging/Coral.entitlements`, `Coral.adhoc.entitlements` (comments)
- `.github/workflows/server.yml`
- `.github/workflows/create-release.yml`
- `README.md`

## How it is tested

- In the box: `bash -n` and `shellcheck` on the scripts, `actionlint` on the workflows (downloaded to /job/work/bin).
  The box has no `codesign`.
- On the pull request (macOS runners, no secrets): the two server check jobs sign ad hoc with the hardened runtime,
  verify, and run check-server.py on the signed folder (transcoding; sound analysis on osx-arm64). Desktop's
  `desktop.yml` checks run as before. I read the logs with `kiruna-ci`.
- **Gatekeeper on a GitHub Mac (found out on the pull request):** the osx-arm64 check job, once, puts the quarantine
  flag on a copy of the ad hoc signed folder and starts `Coral.Api` and `ffmpeg -version` from it. The step logs what
  happens and does not fail the job either way. Ad hoc code with the quarantine flag should be blocked. If it is
  blocked, the tag check's quarantine run is a real test of a browser download, and it stays. If it is not blocked,
  the runner doesn't enforce Gatekeeper for scripts, so the tag check relies on `spctl --assess` (in `verify-folder`)
  alone. The quarantine run then stays only as a run of the server with the flag set, and the plan and the pull
  request say so. The test step is removed again before the pull request is ready, and its result goes in the pull
  request.
- **Not tested before a tag:** the Developer ID signature, library validation with a real team id, notarising, the
  split submit and wait, the timeout line, Gatekeeper with the quarantine flag, `pack-macos.sh` without vpk's
  notarising, and the no-secrets and some-secrets paths of `macos-sign`. The pull request says so.
- The user approves and merges the pull request. No auto-merge.

## Open questions

1. Is a test of the real signing wanted before v2.1.0-beta.1? The `release` environment takes only v* tags, so the
   first real run is a tag. A throwaway tag would publish a release. My assumption: no, the beta tag is the test,
   and a failure there publishes nothing.
