# 445: Sign and notarise the macOS server zips

## Goal

On a v* tag with the five signing secrets, the osx-arm64 and osx-x64 server zips are published with every Mach-O
file signed with the Developer ID, the hardened runtime and a secure timestamp, and notarised. A new user unzips the
download and starts `Coral.Api` with no `xattr` step. Pull requests test the same signing path ad hoc on the Macs
they already use. In the first beta, v2.1.0-beta.1.

Also (the user, 2026-12-23): `sign-macos.sh` notarises in two steps, upload then wait. The submission id is in the log
at once, and a timeout fails with a line that has the id.

This builds on PR #305 (`ci/fewer-release-jobs`: release-scope.sh, the osx-arm64 checks of Coral's own pull requests
on satellite's VM). Before any code, this branch is rebased on it, or on main once #305 is merged.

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

To keep this true, check-server.py runs the server with `DOTNET_BUNDLE_EXTRACT_BASE_DIR` set to an empty folder and
fails when anything was written there (for every RID: it costs nothing).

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
  This means the pull request test can't test library validation. The signing test before the beta and the tag's
  check do (below).

### Stapling (Apple's documentation, "Customizing the notarization workflow")

- "While you can notarize a ZIP archive, you can't staple to it directly."
- "Although tickets are created for standalone binaries, it's not currently possible to staple tickets to them."
- The notary service "also publishes that ticket online where Gatekeeper can find it" ("Notarizing macOS software
  before distribution").

So the server zips have no stapled ticket. On first start of a quarantined `Coral.Api`, `ffmpeg` or `ffprobe`,
Gatekeeper looks the ticket up online. The first start needs the internet. Not checked: what Gatekeeper does offline
on that first start (we expect the same "could not verify" block as today).

### How a notarised plain program is checked

`spctl --assess --type execute` is for apps: it rejects a bare Mach-O program ("the code is valid but does not seem
to be an app") even when it is signed and notarised. So it is used only for `Coral.app`.

For the server's files: `codesign --verify --strict --check-notarization -R=notarized <file>`.

- codesign(1): `--check-notarization` makes the verification "force an online notarization check to see if a
  notarization ticket is available". `-R` verifies the path "against the code requirement specified". Exit code 3
  means the signature is valid but the requirement is not met.
- `notarized` is a keyword of Apple's code requirement language. Apple's DTS uses this exact check for code that
  can't be stapled (Developer Forums, threads 725942 and 130379). The man page itself doesn't list the keyword, so
  the signing test before the beta (below) confirms it.
- It needs the internet, as Gatekeeper does. GitHub's Macs have it.

### How vpk notarises (pack-macos.sh, the coral-notary profile)

Read in Velopack's source at tag 1.2.161 (`OsxBuildTools.Notarize`, `OsxPackCommandRunner.CodeSign`):

- vpk runs `xcrun notarytool submit -f json --wait --keychain-profile coral-notary` and reads the output only when
  the process ends. There is no `--timeout`, so a slow answer waits until the job's own timeout and the job is
  cancelled with no id in the log.
- On a failure it runs `notarytool log <id>` without `--keychain`, so the profile in our temporary keychain is not
  found, and the log is lost.
- vpk has no option to submit without waiting.

So the same can't hold inside vpk, and notarising moves out of vpk. vpk gets no `--notaryProfile`. It still adds
UpdateMac, signs it and the bundle with our identity, and writes the portable zip, the full package and the feed.
`pack-macos.sh` then notarises the `Coral.app` from vpk's portable zip itself, staples it, and zips it again with
vpk's own `ditto` options (`-c -k --rsrc --keepParent --sequesterRsrc`).

- The full package (`.nupkg`) and its SHA-256 in the feed stay as vpk wrote them. The app in it is the same signed
  app, so the same ticket covers it online. It has no stapled ticket. That doesn't matter for updates: Coral
  downloads them with HttpClient, which sets no quarantine flag, so Gatekeeper doesn't check them (438's plan).
  `check-update.sh` checks the update with `codesign --strict` and the team, as today.
- `sign-macos.sh profile` is then unused and is removed. `keychain-path` stays (vpk signs with it).

### Four submissions, one wait

A tag notarises four things: the release `Coral.app`, the older test `Coral.app` (`0.0.1-update.0`, for the update
test), and the two server zips. All four are submitted before the first wait. Apple works on them at the same time,
so the job waits about as long as the slowest one.

A real test on 2026-12-23 with these keys took 20 min 45 s for a tiny app. So each wait is 60 minutes.

## What changes

### 1. sign-macos.sh

New commands, notarising in two steps, and the notarisation check as its own command:

| Command | What it does |
| --- | --- |
| `sign-folder <folder> <mode>` | every Mach-O file in the folder (found with `file`): old signatures off, then each library and program with the mode's options, then `Coral.Api` with the mode's entitlements. Same modes and `options_for` as `sign` |
| `sign-zip <zip> <mode>` | unzips a server zip, `sign-folder`, `verify-folder`, then zips it again in place with `zip -qr9` as `package.sh` does (keeps the executable bits and the file name) |
| `verify-folder <folder> <mode>` | before notarising: `codesign --verify --strict` on each Mach-O file, the hardened runtime on each (except mode `adhoc`), and for a Developer ID the same team id on each |
| `verify <app> <mode>` | as today, without its spctl and stapler part: signature, layout, runtime, and the team for a Developer ID |
| `notarise-submit <file> <id file>` | uploads a `.zip` (or zips a `.app` first) without `--wait`, prints the submission id at once, and writes it to the id file |
| `notarise-wait <id file>` | `notarytool wait <id> --timeout 60m`, then `notarytool info <id>` for the status; when it isn't Accepted, `notarytool log <id>`, then fails |
| `check-notarised <app or folder>` | after notarising. An app: `spctl --assess --type execute` and `stapler validate`. A folder: `codesign --verify --strict --check-notarization -R=notarized` on each Mach-O file |
| `quarantine <folder>` | puts the quarantine flag on every file, as a browser download and Archive Utility do |

- `sign` and `sign-folder` share one inner function (remove signatures, sign the others, sign the main file).
- `notarise` (submit, wait, staple in one) goes. Its callers use the two steps.
- The API key file is decoded once into `$secrets_dir` and deleted by `cleanup`, as today. No secret goes to the log.
- A job run again after a timeout gets a new runner, keychain and submissions. Nothing from the first run is needed.
- The header and the usage line list the new commands.

### 2. Coral.entitlements and Coral.adhoc.entitlements

Only their comments change: they also name `Coral.Api` of the server zips. The keys stay the same.

### 3. pack-macos.sh: two steps

- `pack-macos.sh submit <unsigned-Coral.app.zip> <version> <work folder>`: signs the app (`sign-macos.sh sign`),
  runs vpk with no `--notaryProfile`, unpacks the portable zip and runs `notarise-submit` on that app. The id goes to
  `<work folder>/submission`.
- `pack-macos.sh finish <work folder> <output folder>`: `notarise-wait`, `stapler staple`, the zip again with
  vpk's `ditto` options, `verify` and `check-notarised` on a fresh unzip of it, then the three files as today.
- The work folder is the caller's (in `$RUNNER_TEMP`), so the two steps can run in different workflow steps.

### 4. server.yml (pull requests and tags, no secrets)

On #305, the osx-arm64 check of Coral's own pull requests runs on satellite's VM (`coral-ios-vm`, no sudo). The
osx-x64 check stays on GitHub's Mac. Both now:

1. check out `src/clients/Coral.Desktop/Packaging` too (sparse checkout),
2. after Unpack: `sign-macos.sh sign-folder <folder> adhoc-hardened` and `verify-folder <folder> adhoc-hardened`
   (neither needs sudo),
3. run check-server.py on that signed folder, as today (transcoding; sound analysis on osx-arm64; osx-x64 under
   Rosetta reads the "not available" line). check-server.py itself checks that nothing was unpacked.

No new macOS job. The zip upload stays on Linux.

### 5. release-scope.sh (from #305)

The server's check now uses `sign-macos.sh` and the two entitlements files. So a change to them sets `server=true`,
and `desktop=full` as today. Its test gets:

- `expect "desktop=full server=true" $app/Packaging/sign-macos.sh`
- `expect "desktop=full server=true" $app/Packaging/Coral.entitlements`
- `expect "desktop=full server=true" $app/Packaging/Coral.adhoc.entitlements`
- the three files in its "every file named in the script still exists" list.

### 6. create-release.yml: macos-sign signs the server zips too

One macOS job on a tag, the existing `macos-sign`, on GitHub's Mac (a tag uses only GitHub's runners). It already
has the keychain and the five secrets, so the server adds no Mac job and no second keychain. Each step is one call of
`sign-macos.sh` or `pack-macos.sh`, so a small test workflow can run the same commands (see "Test before the beta").

- `needs` adds `server-macos-arm64` and `server-macos-x64` (their zips and their ad hoc checks passed).
- It downloads `server-osx-arm64`, `server-osx-x64` and `test-media-macos`. Sparse checkout adds
  `src/server/Coral.Api/Packaging`.
- **All five secrets:**
  1. `keychain`.
  2. Submit all four: `pack-macos.sh submit` for the release app and for the old test app; `sign-zip` with the
     identity for each server zip, then `notarise-submit` for each.
  3. Wait: `pack-macos.sh finish` for both apps, `notarise-wait` for both server zips. The first failure stops the
     job.
  4. Check with no .NET (the step that already removes .NET): unzip each published server zip into a new folder,
     `quarantine`, `verify-folder`, `check-notarised`, then check-server.py: osx-arm64 with sound analysis
     (library validation with the real team id), osx-x64 with `--analysis unavailable`. Then Desktop's checks and
     update test, as today.
- **No secrets:** copy the two server zips as they are (unsigned, as today) and add a line to the step summary.
- **Some secrets:** the "Which keys" step fails, as today.
- It uploads the two server zips as a new artifact `server-macos-release`. Both uploads in this job get
  `overwrite: true`, so a job run again after a cancel can upload again.
- `timeout-minutes: 150`: about 20 minutes of signing and checks, plus 60 minutes for the slowest answer, with room.
  Each id is in the log when it is submitted, so even a job timeout leaves the ids.
- The `if: always()` cleanup step stays and deletes the keychain and key files.

`publish` downloads `server-win-x64`, `server-linux-x64`, `server-linux-arm64` and `server-macos-release` by name.
Today's `pattern: server-*` would also take the unsigned Mac zips, with the same file names. A signing or
notarising failure fails `macos-sign`, and `publish` needs it, so nothing is published. The header comment of the
workflow and of `macos-sign` say that it signs the server zips too.

### 7. README.md

The `xattr` line goes. docs/hosting.md is left to the other session (PR #286).

## Copy (before → after)

README.md:
- "On macOS, run `xattr -dr com.apple.quarantine <folder>` once after you unzip it. The server is not signed." → —

Log lines and the step summary:
- — → "Notarisation submitted: <id>"
- "Notarisation <id>: <status>" (stays)
- — → "The upload to the notary service failed."
- — → "Notarisation <id> had no answer after 60 minutes." and "To see the answer later, run xcrun notarytool info <id>."
- — → "Signed <mode>: <n> files in <folder>"
- — → "<file> has no hardened runtime."
- — → "<file> has another team id."
- — → "<file> is not notarised."
- — → "The macOS server zips are signed and notarised."
- — → "The macOS server zips are not signed. The release environment has no signing keys."
- — → "Coral.Api wrote files to DOTNET_BUNDLE_EXTRACT_BASE_DIR."
- — → "Unpacked nothing" (check-server.py)
- — → "<zip> should hold one folder."
- — → "<folder> has no Coral.Api."
- — → "Signed <zip>"
- — → "Verified <mode>: <n> files in <folder>"
- "Verified <mode>" (stays, for an app)
- — → "Notarised: <name>"
- — → "Quarantined <folder>"
- "The ad hoc app should have no hardened runtime." → "<path> should have no hardened runtime."
- "The app has no hardened runtime." → "<path> has no hardened runtime." (the same line as for a file above)
- "Signed, notarised and packed Coral <version> for macOS" (stays)
- The temporary Gatekeeper step's lines ("ffmpeg ran", "ffmpeg did not run: exit <n>", "Coral.Api is running",
  "Coral.Api stopped: exit <n>") go with the step.

## Files

- `src/clients/Coral.Desktop/Packaging/sign-macos.sh`
- `src/clients/Coral.Desktop/Packaging/pack-macos.sh`
- `src/clients/Coral.Desktop/Packaging/Coral.entitlements`, `Coral.adhoc.entitlements` (comments)
- `.github/scripts/release-scope.sh`, `release-scope.test.sh` (from #305)
- `.github/workflows/server.yml`
- `src/server/Coral.Api/Packaging/check-server.py` (the unpack check)
- `.github/workflows/create-release.yml`
- `README.md`

## How it is tested

- In the box: `bash -n` and `shellcheck` on the scripts, `release-scope.test.sh`, `actionlint` on the workflows
  (downloaded to /job/work/bin). The box has no `codesign`.
- On the pull request, with no secrets: the two server check jobs sign ad hoc with the hardened runtime, verify, and
  run check-server.py on the signed folder (transcoding; sound analysis on osx-arm64). osx-arm64 runs on
  satellite's VM, osx-x64 on GitHub's Mac. Desktop's `desktop.yml` checks run as before. I read the logs with
  `kiruna-ci`.
- **Gatekeeper on a GitHub Mac (found out on the pull request):** a tag runs on GitHub's Macs, so this runs in the
  osx-x64 check job (GitHub's Mac). Once, it puts the quarantine flag on a copy of the ad hoc signed folder and
  starts `Coral.Api` and `ffmpeg -version` from it. The step logs what happens and does not fail the job either way.
  Ad hoc code with the quarantine flag should be blocked. If it is blocked, the tag check's quarantine run is a real
  test of a browser download, and it stays. If it is not blocked, the runner doesn't enforce Gatekeeper for scripts,
  so the tag check relies on `check-notarised` alone. The quarantine run then stays only as a run of the server with
  the flag set, and the plan and the pull request say so.
  The step can only run in CI, and this branch has no run yet: kiruna pushes it after the code review. So the step
  stays in the first push. After that run, a follow-up commit on the pull request removes the step, and writes its
  result here (blocked or not, and so whether the tag's quarantine run tests a real browser download or depends on
  `check-notarised` alone) and in the pull request. Until then the result is open, and the tag check counts only on
  `check-notarised`. The first run (PR #307, run 51224255685) gave no result: its osx-x64 check was cancelled after
  15 minutes with no log, so it most likely never got a GitHub Mac. The step stays for the next run.
- The user approves and merges the pull request. No auto-merge.

### Test before the beta (the coordinator, with the user)

A tag runs the workflow file of its own commit. So a commit with a small test workflow in place of
create-release.yml, tagged like `v0.0.0-signing-test`, runs in the `release` environment with the real keys and
publishes nothing (done this way on 2026-12-23 for the keys). I don't push a tag. The pull request lists the commands
such a test runs, on a GitHub Mac, with the server zips of a manual run (or a fresh `package.sh`):

1. `sign-macos.sh keys`, then `sign-macos.sh keychain`
2. `sign-macos.sh sign-zip <zip> "$CORAL_SIGNING_IDENTITY"` for each server zip
3. `sign-macos.sh notarise-submit <zip> <id file>` for each, then `sign-macos.sh notarise-wait <id file>` for each
4. unzip each into a new folder, `sign-macos.sh quarantine <folder>`, `sign-macos.sh verify-folder <folder>
   "$CORAL_SIGNING_IDENTITY"`, `sign-macos.sh check-notarised <folder>`
5. with .NET removed: `check-server.py <folder> tests/Content <test media>` (osx-arm64: library validation with the
   real team id and sound analysis; osx-x64: `--analysis unavailable`)
6. optional, for Desktop: `pack-macos.sh submit` and `pack-macos.sh finish`
7. `sign-macos.sh cleanup` (`if: always()`)

What this confirms: the Developer ID signature of every file, the two-step notarising and its id lines, the
`-R=notarized` check, and the server under library validation with the quarantine flag. It still leaves untested:
the no-secrets and some-secrets paths of `macos-sign`, the timeout line, and the `publish` step. The pull request says
so.

## Open questions

None.
