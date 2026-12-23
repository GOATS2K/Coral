# 438: The desktop app checks for updates when asked, and installs them

## Goal

Coral Desktop looks for a newer release when the user asks (Settings › Updates) and once a day by itself. It
downloads and installs the update only after a click. It restarts only when the user clicks Restart. After the
restart it is back where it was: the queue, the position, paused. This is in the first public release, so later
releases never need a hand install.

Out of scope: updating a standalone server, the web app, iOS, a Windows certificate. No tag and no release.

## Velopack: proven here, and it fits

Read at tag `1.2.161` (commit `92d6a1c`, MIT) and tried in the box (linux-arm64: the box is aarch64, and the flow
is the same for x64). The test is in `/job/work/velopack-proof` (a 15-line app with `Velopack` 1.2.161):
1. Two self-contained publishes, 1.0.0 and 1.1.0. Each was packed with `vpk pack -r linux-arm64`, and 1.1.0 got
   release notes.
2. 1.0.0's AppImage ran from an install folder with `APPIMAGE_EXTRACT_AND_RUN=1` (the box has no FUSE). It read
   a local feed (`SimpleFileSource`) and found 1.1.0 with its notes. It downloaded the update with progress and
   called `ApplyUpdatesAndRestart`.
3. `UpdateNix` waited for the process, put the new AppImage in place of the file at `$APPIMAGE` (`mv`), and
   started it. It printed "restarted into 1.1.0" and kept the same data file.
4. Checking again said "up to date".
5. Damaged packages (one byte changed in the full and delta packages): the download threw
   `ChecksumFailedException` (SHA-256), and 1.0.0 still ran.
6. A read-only install folder: `mv` failed and `UpdateNix` tried `pkexec`. With no prompt available it gave up
   and restarted 1.0.0, which still worked.
7. vpk with its runtime file replaced by 420's pinned type2-runtime 20251108: the AppImage starts with exactly
   that runtime (same SHA-256) and runs.

What the source says (file:line in the Velopack tree):
- **Feed and hashes.** `GithubSource` reads `https://api.github.com/repos/<owner>/<repo>/releases?per_page=10`.
  For each release it reads only the asset named `releases.<channel>.json`, and takes each package's size and
  SHA-256 from it (`UpdateManager.cs:482-507`). The feed is not signed. Nothing checks a code signature before
  apply, on any OS. A package rebuilt from deltas is not hashed again (`UpdateManager.cs:270`).
- **Startup.** `VelopackApp.Run()` installs an update it finds downloaded at the next start, unless
  `SetAutoApplyOnStartup(false)` (`VelopackApp.cs:242`). Coral must turn this off, or a second start (or a
  crash and restart) would install without a click. The proof showed it doing this.
- **Where it applies.**
  - Linux: replaces the `$APPIMAGE` file with `mv`. With `--silent` there is no `pkexec`.
  - macOS: swaps the `.app` bundle with `renamex_np(RENAME_SWAP)`, and puts the old one back on failure. It
    asks for an admin password through `osascript` when it can't write.
  - Windows: `%LocalAppData%\<packId>\current`, per user, `asInvoker`. It renames `current` to a backup, then
    the new folder to `current`. It kills processes whose exe is under the root.
- **Packages folder.**
  - Linux: `/var/tmp/velopack/<id>/packages`.
  - macOS: `~/Library/Caches/velopack/<id>/packages`.
  - Windows: `<root>\packages`.
  - A download goes to `<file>.partial`. It is never resumed: a new try starts again. On a failure the
    `.partial` files are deleted.
- **Pre-releases.** `GithubSource(prerelease: false)` skips releases that GitHub marks as pre-releases. The
  versions compare by SemVer 2, so `2.0.0-beta.1 < 2.0.0`. Only the 10 newest GitHub releases are read.
- **vpk.**
  - It is a dotnet tool for net8, net9 and net10. On .NET 11 alone it needs `DOTNET_ROLL_FORWARD=Major` (it
    exits with 150 without it).
  - On Linux and macOS it needs `mksquashfs` and, for deltas, `zstd`.
  - `vpk [win] pack` runs on Linux. A macOS `pack` runs only on a Mac.

Velopack fits: it reads GitHub releases with no token, checks SHA-256, and swaps the app in one step on each OS.
Two gaps are closed in Coral (below): no auto-apply at start, and a signature check of the feed and of the macOS
app before applying. Recommended: Velopack 1.2.161 (the `Velopack` package and `vpk`, pinned to the same version).

## How it works

### The flow

`Services/Updates.cs` (new) owns update state in one loop fed by a `Channel` (no locks). Commands from the UI
are Check, Download, Cancel and Restart. The daily timer posts Check. `UpdatesViewModel` (designed on this branch)
shows the state.

- **Start (`Program.Main`).** `VelopackApp.Build().SetAutoApplyOnStartup(false).Run()` runs first, before the
  package check and the single-instance lock.
- **Check.** It runs `UpdateManager.CheckForUpdatesAsync`.
  - The source is `CoralReleaseSource` (`Services/ReleaseSource.cs`), Coral's own `IUpdateSource`: it reads
    GitHub's 30 newest releases itself (Velopack's `GithubSource` reads only 10), takes each release's feed and
    `.sig`, and accepts a feed only when its signature verifies (see "Trust"). Full packages only. What is new is
    the GitHub release text.
  - **Hand-written notes (the user, 2026-12-22):** when `docs/releases/<tag>.md` exists, `publish` gives it to
    `gh release create --notes-file`; else `--generate-notes`. The app shows only the bullets under its
    `## What's new` heading, as plain text (links, bold, italics and code taken out); generated notes give all
    their bullets. `docs/releases/README.md` says how to write one. No notes file is written in this task. The
    `.gitignore` rule `[Rr]eleases/` hid the folder, so `!docs/releases/` keeps it in git.
  - The channel is `desktop-<rid>` (`desktop-win-x64`, `desktop-osx-arm64`, `desktop-linux-x64`). The feed files
    are named after it: `releases.desktop-linux-x64.json`. A release that also holds the server zips (task 439)
    only gives Velopack this file, so the zips are never seen.
  - Pre-releases: `prerelease` is true only when the running version has a suffix (`2.0.0-beta.1`). Then it gets
    newer pre-releases and then the stable release. From a stable version it gets stable releases only.
- **Daily.** One minute after start, then every 24 h. It shows the notice and never downloads.
  `UpdateCheck.Enabled: false` in Coral's config.json on this computer (the file the built-in server uses, or
  `CORAL_UpdateCheck__Enabled=false`) turns the daily check off. The button still works.
- **Download.**
  - First, the free space where the package goes must be at least twice the package size (the download and
    its unpacking). Otherwise the state is NoSpace.
  - Then `DownloadUpdatesAsync` runs with progress and a cancellation token.
  - On macOS, the downloaded bundle's signature is checked next (see "Trust").
  - Errors: `ChecksumFailedException` gives Damaged. ENOSPC or `ERROR_DISK_FULL` gives NoSpace. Any other
    HTTP or IO error gives DownloadStopped.
  - Deltas are off (`UpdateOptions.MaximumDeltasBeforeFallback = 0`) because a package rebuilt from deltas is
    not hashed. Every update downloads the full package (see Sizes).
- **Restart** (only from the button).
  1. Coral writes `resume.json` in its app data: the queue, the index, the position, shuffle, repeat, where it
     plays from, `playing: false`, and the version it expects after the restart.
  2. It pauses the music and calls `WaitExitThenApplyUpdates(silent: true, restart: true)`.
  3. It closes the window. `Program.Main`'s normal shutdown stops the built-in server: workers, databases, then
     `coral.lock` (up to 30 s; Update waits up to 60 s for the process).
  4. Update swaps the app and starts it.
  5. At start, Coral reads `resume.json` once and deletes it, then `Player.Resume`s the state, paused.
  6. If the version is not the one expected, the state is NotInstalled. Update has already restarted the old
     version, which works.
- **Remote playback** (playing on another device): `resume.json` holds no queue, so nothing changes there.

### Copies that never update themselves

State Off with "This copy of Coral doesn’t update itself.", and no button and no daily check:
- debug builds (`#if DEBUG`)
- a build that Velopack did not install (`UpdateManager.IsInstalled` is false): `dotnet run`, the user's own
  checkout, a folder copied by hand
- try copies (`TryCopy.Task` is set, task 429)

### 1. The built-in server

- **It stops cleanly first.** The update only runs after Coral's process has exited. The exit already stops the
  built-in server in order: workers (scans, transcodes, analysis), the databases, then `coral.lock`. Windows'
  Update kills processes under its root only after the 60 s wait, and the server has a 30 s limit.
- **The built-in server's own update check is turned off.** `EmbeddedCoralOptions` sets
  `UpdateCheck.Enabled = false` for the embedded host. The app's check is the only one.
- **A newer database and an older server.** Today an older server runs `MigrateAsync`, sees no pending
  migrations, and uses a schema it doesn't know. Its queries may then fail anywhere. New in
  `CoralServer.InitializeDatabases`: when the database has applied migrations that this build doesn't know, it
  throws `DatabaseTooNewException` before anything else opens.
  - The standalone server prints "This music library was opened by a newer Coral. Update this server to use
    it." and exits with code 1, as `DataFolderInUseException` does.
  - Desktop's built-in server shows the existing "Coral can’t start" problem. The log has the line.
  - This protects every version from the first public release on. Older builds were never released.
- **Before it migrates**, the server copies `coral.db` (with SQLite's `VACUUM INTO`) to
  `backups/coral-before-<the last migration it had>.db`. It keeps only the newest copy, so going back by hand is
  possible. The server doesn't know which Coral version wrote the database, so the name is the migration's.
  - SQLite writes the copy (`VACUUM INTO`): a file copy can miss what is still in the WAL. A test checks a row
    that is only in the WAL.
  - No copy, no migration (the user, 2026-12-22): when the free space is less than the database and its WAL (plus
    16 MB), or the copy fails, the server throws `DatabaseBackupException` before anything changes and keeps the
    older copy. The standalone server prints "There is not enough space to back up the database. Free some space
    and start Coral again." (or "Coral can’t back up the database before it updates it. The log has the
    details.") and exits 1; Desktop's built-in server shows "Coral can’t start". This is for the standalone server
    too: the notes of the first release with it say so (the operator writes them).
- DuckDB (`embeddings.db`) creates its tables only when they are missing, so it has no migrations to guard.

### 2. Another server

Versions follow API compatibility (`docs/versioning.md`): an app on X.Y works with a server on X.Z when Z ≥ Y
(`CoralVersion.Supports`).
- **Built-in server:** always compatible (same package).
- **A standalone server** (remote, or `RunningConnection` on this computer): before Download is offered, Coral
  compares the release's major.minor with the server's version from `GET /api/version`. It keeps the last value
  in prefs for when it is offline.
  - When the server is too old, the state is NeedsNewerServer, "Update your server to 2.2 first.", with no
    button. What is new still shows.
  - With no known server version, Coral offers the update.
- **Several releases ahead:** Velopack offers the newest one. When that one needs a newer server, Coral shows
  NeedsNewerServer, even if an older release would fit. That keeps it simple. Open question 3.

### 3. One notice

- With the built-in server, the About card's "Server update available" line is hidden. The Updates card says
  it. The built-in server no longer checks (see 1), so its `latest` is null anyway.
- With a standalone server, the server's line stays (it is about the server). The Updates card is about the app.
  Both are correct and say different things.

### 4. Trust

- **What is checked:**
  - HTTPS to `api.github.com` and to GitHub's asset downloads (HttpClient checks the certificate). No token is
    in the app.
  - Each package's SHA-256 and size come from the feed `releases.desktop-<rid>.json` (Velopack).
  - **New: the feed is signed.** The release job (`sign-feeds`, tags, `release` environment) signs each feed
    file with an ECDSA P-256 key and uploads `releases.desktop-<rid>.json.sig`.
    - The keys (the user made them on 2026-12-22): curve P-256, made with `openssl genpkey -algorithm EC -pkeyopt
      ec_paramgen_curve:P-256`. The secret `UPDATE_FEED_KEY` holds the current private key as plain PKCS#8 PEM
      ("-----BEGIN PRIVATE KEY-----", no password). `sign-feed.sh key` writes it to a file only the job can read
      (umask 077, in a 0700 folder) and `cleanup` deletes it, as `sign-macos.sh` does.
    - The app holds two public keys, SubjectPublicKeyInfo PEM, in `Services/UpdateKey.cs`: the current one and
      the spare (its private half is kept offline). A feed counts when either verifies it, so the spare can take
      over without an app that refuses it. `UpdateKeyTests` pins both by the SHA-256 of their DER form
      (current `b8de01e5…d7d5ed2a`, spare `397ac830…d4123efd`).
    - `CoralReleaseSource` checks the signature with `ECDsa.ImportFromPem` and `VerifyData(…,
      DSASignatureFormat.Rfc3279DerSequence)`: openssl writes DER signatures, and .NET expects IEEE P1363 by
      default. A test signs a feed with openssl itself. A feed that fails is skipped and logged: after a key
      is replaced, older releases' feeds no longer verify, and newer ones must still count (code review). The
      check fails (CheckFailed) only when no feed counts.
    - So the hashes, and through them the packages, are only trusted when the release job made them.
    - **The right app (the user, 2026-12-22):** a signed feed counts only when its packages are `CoralDesktop`
      for this app's channel (`desktop-<rid>`, the file name `CoralDesktop-<version>-desktop-<rid>-full.nupkg`), and
      Velopack asks for that channel. A correctly signed feed of another platform is refused (`FeedMismatchException`,
      CheckFailed).
    - **Replacing a key:** `docs/versioning.md` › The update keys: the spare becomes current, a new pair becomes the
      spare, and one release signed with a key installed apps know ships both. The commands are there (Git Bash or
      WSL on Windows). Nobody asks for or pastes a private key.
    - **No key from outside.** The app reads the public key only from its own assembly. There is no
      environment variable, setting or argument that adds or replaces one. The key is an
      `AssemblyMetadata("CoralUpdateKey", …)` attribute set by the MSBuild property `CoralUpdateKey`. Its
      default is the release keys committed in `Services/UpdateKey.cs`. Only the CI update test passes another
      value (the test key's base64 body: an MSBuild property can't hold the PEM's lines), through `package.sh`'s
      fifth argument. `--check-package` and `--update-from` print the current key's fingerprint so CI can compare.
    - **What a tag does without the key:** the release job fails, and nothing is published, when
      `UPDATE_FEED_KEY` is missing, is not a P-256 PKCS#8 key, or its public half is not the current key of
      `UpdateKey.cs` (`sign-feed.sh check`). `publish` also needs a `.sig` for each feed. This is how 420 handles
      a partial set of macOS signing secrets. An unsigned or wrongly signed feed is never published, so installed
      apps never get stuck on CheckFailed because of a release. Only a `v*` tag can read the secret, so that the
      secret matches the current key is first checked on the first tag. On a pull request the secret is never
      used.
    - A build with no key at all (none in `UpdateKey.cs` and no test key) shows Off.
  - **macOS:** after the download and before apply, when the running app is signed with a Developer ID, Coral
    unpacks the new `Coral.app` from the package with `ditto` to a temporary folder and runs `codesign --verify
    --deep --strict -R='anchor apple generic and certificate leaf[subject.OU] = "<team>"'`, with the team taken
    from the running app's own signature.
    - When the running app is ad hoc signed (a release without the macOS keys), there is no team to compare and an
      ad hoc signature proves nothing about who made it: no codesign check runs, and the signed feed is the
      protection. (The plan had `--strict` here too; see the macOS risk below for why it would fail.)
    - Gatekeeper does not check the update: HttpClient downloads carry no quarantine flag. That is why Coral
      checks.
  - **Windows and Linux** are unsigned. HTTPS, the signed feed and the SHA-256 protect them.
- **Someone who can write to the GitHub releases** (a stolen maintainer token, or the workflow's `contents: write`):
  - Without the feed key, they can't make a feed Coral accepts. They can delete releases, which stops updates.
    They can upload a bad `Setup.exe`, AppImage or zip that new users download by hand, as for any GitHub
    release.
  - With the feed key (only the `release` environment has it, and only on `v*` tags), they can ship code to
    every Windows and Linux user. On macOS they would also need the Developer ID.
  - Protections:
    - the `release` environment limited to `v*` tags, with required reviewers
    - tag protection on `v*`
    - the key only in the step that signs
- **Someone who can write to the packages folder** (`/var/tmp/velopack/CoralDesktop`, `~/Library/Caches/velopack/…`,
  `%LocalAppData%\CoralDesktop\packages`):
  - The files are hashed after the download, and on macOS the signature is checked. Between that check and
    apply there is a short window.
  - Anyone who can write there is the same user, or root. On Linux, `/var/tmp` is shared, but Velopack makes
    the folder with the user's own permissions. Such a person can already change the app itself (it is in
    the user's home or LocalAppData) or the user's shell profile, so the update adds no new way in.
  - Linux has one extra step: Velopack makes `/var/tmp/velopack` with the default mode when it is missing, so it
    may be another user's. Before a download, `/var/tmp/velopack` must be this user's or root's, and nobody else
    may write it unless it has the sticky bit (as `/tmp`); otherwise someone could move Coral's folder away after
    the SHA-256 check. Coral's own folder and its packages folder are made `0700` (only their owner can, so this
    also checks they are this user's). If not, the state is DownloadStopped and the log says why.
- **vpk itself** ships `Update.exe`, `UpdateNix` and `UpdateMac` into every package. It is pinned to 1.2.161,
  and the tool's `.nupkg` is checked by SHA-512 in `package.sh`, like the AppImage tools.

### 5. The packages of 420

Velopack makes the packages. `vpk pack` runs on the same publish output as today, so the bundled libmpv,
ffmpeg, licenses and `SOURCES.txt` stay. `packId` is **`CoralDesktop`**, never `Coral`: on Windows the server's
data folder is `%LocalAppData%\Coral`, and Velopack's root (which it deletes when it uninstalls) is
`%LocalAppData%\<packId>`.

Per RID (names change; the `coral-desktop-<version>-` prefix stays on what people download):

| | Today (420) | After |
|---|---|---|
| Windows | `coral-desktop-<v>-windows-x64.zip` | `coral-desktop-<v>-windows-x64-setup.exe` (Velopack Setup: per user to `%LocalAppData%\CoralDesktop`, no admin, Start menu shortcut) and `coral-desktop-<v>-windows-x64-portable.zip` (Velopack's portable zip; it updates itself in its own folder) |
| macOS | `coral-desktop-<v>-macos-arm64.zip` (Coral.app) | `coral-desktop-<v>-macos-arm64.zip` (Velopack's portable zip: Coral.app with `UpdateMac`, made with ditto). No `.pkg`. Open question 4 |
| Linux | `coral-desktop-<v>-linux-x64.AppImage` | `coral-desktop-<v>-linux-x64.AppImage` (Velopack's AppImage, renamed; the update keeps whatever name the user gave it) |
| Update feed, per RID | — | `CoralDesktop-<v>-desktop-<rid>-full.nupkg`, `releases.desktop-<rid>.json`, `releases.desktop-<rid>.json.sig`, `assets.desktop-<rid>.json` (not uploaded) |

- **Sizes.** Each full `.nupkg` is about the same size as its package (Linux: the AppImage inside a zip, as in
  the proof, 39.3 MB for 39.9 MB). A release grows by one `.nupkg` per RID, about 100 to 120 MB each. An update
  downloads that once. With no deltas there are no `-delta.nupkg` files.
- **Windows.**
  - `vpk [win] pack` on ubuntu-latest, as today's cross build, with `--icon Coral.ico`.
  - The portable zip stays (renamed) and now updates itself too.
  - Setup.exe and Update.exe are Velopack's unsigned binaries. SmartScreen warns, as it does for today's zip.
- **macOS.** `vpk pack` needs a Mac, and it adds `UpdateMac` and `Contents/Resources/sq.version` (with a link in
  `Contents/MacOS`). Any signature made before it is then broken. So:
  As built, after a real update on a Mac (the operator, 2026-12-22, at 56d2f340): the update worked, but the
  updated Coral.app had no valid signature. codesign keeps the signature of a file that isn't Mach-O in extended
  attributes, and Velopack's `.nupkg` drops them (its own source says so, and puts `sq.version` in Resources with a
  link for that reason). Every `.dll` and `.json` in `Contents/MacOS` lost its signature, and `codesign --verify
  --deep --strict` failed; with a Developer ID every update would have ended in "The files were damaged". So:
  - **Only Mach-O files and links in `Contents/MacOS`.** The macOS app is published as a single file
    (`PublishSingleFile=true`, native libraries loose, no trimming): the managed code is inside the signed
    executable. The standalone server is published the same way with the same plugins, EF Core and native libraries,
    and the single-file Desktop passed the package check in the box (linux-arm64: server, scan, artwork,
    transcoding, sound analysis; libmpv isn't in the box). What is left (appsettings, `openapi.json`, `licenses/`)
    moves to `Contents/Resources/app` with a link in its place (`sign-macos.sh layout`), Velopack's own way; the app
    still reads them from `AppContext.BaseDirectory`. Windows and Linux stay as they are.
  - `sign-macos.sh check-layout` fails when `Contents/MacOS` holds a file that is neither Mach-O nor a link (or a
    folder); `verify` and `sign` run it.
  - `sign-macos.sh sign` signs the Mach-O files, the executable with the entitlements, then the bundle. No file is
    signed one by one for its extended attributes any more.
  - `desktop.yml` › `package` (osx-arm64, on the Mac): `layout`, `unsigned-Coral.app.zip` for `macos-sign`, `sign
    adhoc-hardened`, then `vpk pack --signAppIdentity - --signEntitlements Coral.adhoc.entitlements
    --signDisableDeep`: vpk adds `UpdateMac` and `sq.version`, signs them and the bundle again (ad hoc), and makes
    the `.nupkg` from the signed app. vpk's portable zip is `coral-desktop-<v>-macos-arm64.zip`. A release without
    the macOS keys now ships the ad hoc app with the hardened runtime (library validation off, as 420's pull request
    test had it); `check` verifies it as `adhoc-hardened`, and 420's separate re-signing steps go.
  - `macos-sign` (tags, `pack-macos.sh`): the same with the Developer ID: `sign <identity>`, then `vpk pack
    --signAppIdentity <id> --signDisableDeep --signEntitlements Coral.entitlements --keychain <ours>
    --notaryProfile coral-notary`; notarised and stapled. It also signs the older test package and runs
    `check-update.sh` on the two signed apps, strict, before anything is published.
  - `check-update.sh` runs `check-layout` and `codesign --verify --deep --strict` on the installed app before and
    after the update, also for ad hoc packages, so the loss shows on a pull request without a Developer ID.
  - **To prove on a Mac** (the operator's session, not GitHub's): whether vpk accepts `--signAppIdentity -` (it
    passes `--timestamp` and `--options runtime` to codesign), and that the updated app keeps a valid signature.
    If codesign refuses `-` with `--timestamp`, the fallback is to sign the bundle after vpk and rebuild the
    `.nupkg` and its feed entry from it.
- **Linux.**
  - vpk builds the AppImage itself, from an AppDir that `package.sh` makes (`--packDir <dir>.AppDir`, kept as
    it is). The app moves from `usr/lib/coral` to `usr/bin` (Velopack's place), and `AppRun` and
    `coral.desktop` change to match.
  - The licenses folder (`licenses/appimage-runtime`) stays.
  - **Runtime:** vpk ships its own type2-runtime build ("continuous, Mar 7 2026", not a tagged release).
    `package.sh` puts 420's pinned `runtime-x86_64` 20251108 (same SHA-256) in place of vpk's vendor file
    before it packs, and checks afterwards that the AppImage starts with exactly those bytes. Proven here with
    aarch64. So the static runtime and its license files stay exactly as 420 has them.
  - `mksquashfs` comes from the runner's `squashfs-tools` (the package job runs on `ubuntu-24.04`, as it
    installs by name). vpk compresses with gzip: it offers only gzip or xz. The linux-x64 AppImage built here is
    101 MB (420's zstd one was 95 MB). With no deltas, `zstd` is not needed. The old `appimagetool` download goes.
- **vpk pinned:**
  - `Packaging/vpk.sh`: downloads `vpk.1.2.161.nupkg`, checks its SHA-512, and installs it with `dotnet tool
    install` from a `nuget.config` that has only that folder.
  - `DOTNET_ROLL_FORWARD=Major` is set only for vpk.
  - The `Velopack` package reference is 1.2.161 too.
- **Publish:** `publish` uploads the Desktop files above with `gh release create`, as today. The Velopack
  upload command is not used. The three feeds have different channel names, so they sit in one release with
  the server zips of task 439.
- **Fitting 439 (as built):** 439's branch is merged into this one. `package.sh` keeps 439's SOURCES.txt from
  `sources.sh` and adds the vpk steps after it; `Program.cs` has no `UseOwnPrograms` and gains the Velopack start
  and `--update-from`; the csproj keeps 439's `Programs.targets` and gains the `Velopack` package and
  `CoralUpdateKey`; `publish` needs 439's five server jobs and `sign-feeds`.
- 439 adds `server.yml` and five `server-*` calls and drops linux-arm. This task changes
  `desktop.yml` (package, check, the update test), `macos-sign` (feed and `.nupkg`), and `publish`'s Desktop
  downloads and the `.sig` step. It does not touch the `server` jobs. Whichever PR merges second takes the
  other's `server` and `publish` `needs:` lists, and I check main and 439's branch again before building.
  439 also changes three Desktop files this task changes. The build starts from 439's versions of them (after 439
  merges, or rebased on its branch):
  - `Packaging/package.sh`: 439 moves the ffmpeg part of SOURCES.txt into `src/tools/libmpv-build/sources.sh`,
    which `package.sh` sources. SOURCES.txt keeps coming from `sources.sh`. This task only adds the vpk steps,
    the runtime swap, the AppDir layout and the names after that part, and touches no SOURCES.txt line except
    the AppImage runtime paragraph, which stays as 420 wrote it.
  - `Program.cs`: 439 removes `UseOwnPrograms` (the server finds its programs). This task adds
    `VelopackApp…Run()` and the resume on 439's `Main`, and does not bring `UseOwnPrograms` back.
  - `Coral.Desktop.csproj`: 439 moves the ffmpeg items to `src/tools/libmpv-build/Programs.targets`. This task
    adds only the `Velopack` package and the `CoralUpdateKey` attribute.

### 6. When it can't update

The old version keeps working in each case:

| Case | What happens | State and line |
|---|---|---|
| Read-only place, or an AppImage owned by root | Before Download, Coral checks that it can write the app's place: the `$APPIMAGE` file and its folder, the `.app`'s parent folder, or Velopack's root on Windows. `silent: true` stops `pkexec` and the admin prompt | CantUpdateHere, "Coral can’t update itself in this folder.", "Open release" opens the GitHub release page |
| macOS app run from Downloads (App Translocation: the path is under `/AppTranslocation/`) | the same check | CantUpdateHere, "Move Coral to Applications, then open it again." |
| Disk full | free-space check before the download, and ENOSPC during it. The `.partial` file is deleted | NoSpace, "This computer is out of space." |
| Coral running twice | One Coral per user (`SingleInstance`). A try copy has its own data and never updates. Velopack's packages lock makes a second downloader fail at once, and that shows as DownloadStopped. No auto-apply at start (see Velopack) | DownloadStopped |
| Lost connection | The download throws and the `.partial` file is deleted. The next try starts again | DownloadStopped, "The download stopped. Try again." |
| Damaged or changed package | SHA-256 mismatch, or the macOS signature check fails | Damaged, "The files were damaged. Try again." |
| The update does not start (Update fails, or the swap fails) | Linux: `mv` is atomic. macOS: the swap puts the old bundle back. Windows: the rename puts the old `current` back, except when the final rename fails (Velopack logs it). Velopack restarts the old version | NotInstalled, "The update didn’t install. Try again." |
| The feed signature is wrong, or GitHub can't be reached | | CheckFailed, "Couldn’t check for updates." |

### 7. Copies that never update

See "Copies that never update themselves": debug, not installed by Velopack (a checkout, `dotnet run`), and try
copies. One line: "This copy of Coral doesn’t update itself."

## Designs (on this branch, for approval)

Settings gets an **Updates** group after About, before Sign out. It is one card in the GPU card's layout:
- the title (17/600) with a 32px small pill at the right, or an 18px spinner while checking
- the 8px bar in the brand colour while downloading
- one 15px line: secondary, or the error colour when something failed
- what is new: "What’s new" (13/600 secondary) and the release notes' items, 15/22 with bullets
- Restart is the one accent small pill (the playing cover's accent, coral when nothing plays)

The **quiet notice** is an 8px brand-colour dot with a 2px ground ring on the sidebar's Settings gear and on the
tablet rail's initial circle. Its accessible name is "Settings, update available". Nothing pops up.

Files: `ViewModels/Updates.cs` (`UpdateState`, `UpdateText`, `UpdatesViewModel`), `Views/SettingsView.axaml`
(the card), `Views/Styles.axaml` (`smallPill.accent`, `updateLine`, `updateDot`), `Views/MainWindow.axaml` (the
dots), `ShellViewModel.Updates`, and `SettingsPageViewModel.Updates`. The render is
`tests/clients/Coral.Desktop.Tests/UpdatesViewTests.cs`: each state, light and dark, against the coral
service's library. Nothing is wired yet.

## Copy

All new (— → after):
- — → "Updates" (group header)
- — → "Coral 2.1.0" (title when idle, checking, up to date, could not check, or off)
- — → "Coral 2.2.0 is available"
- — → "Downloading Coral 2.2.0"
- — → "Coral 2.2.0 is ready"
- — → "Last checked today at 09:12." / "Last checked 21 Dec." (no line when never checked)
- — → "Checking for updates…"
- — → "Coral is up to date."
- — → "112 MB to download."
- — → "41% · 46 MB of 112 MB"
- — → "Restart Coral to finish the update."
- — → "Restart Coral to finish the update." is the only Ready line. It is the same while music plays (no line about the music).
- — → "Couldn’t check for updates."
- — → "The download stopped. Try again." (the GPU card's line)
- — → "The files were damaged. Try again." (the GPU card's line)
- — → "This computer is out of space."
- — → "The update didn’t install. Try again."
- — → "Coral can’t update itself in this folder."
- — → "Move Coral to Applications, then open it again."
- — → "Update your server to 2.2 first."
- — → "This copy of Coral doesn’t update itself."
- — → "What’s new"
- Pills: — → "Check now", "Download", "Cancel", "Restart", "Try again", "Open release"
- — → "Settings, update available" (the gear's accessible name with the notice)
- Standalone server: — → "This music library was opened by a newer Coral. Update this server to use it."
- `docs/versioning.md`: "The apps never offer a pre-release as an update." → "The server never offers a
  pre-release. Desktop on a pre-release also gets newer pre-releases, then the stable release."

The design rules (`docs/design/web/README.md`, Settings) get an "Updates (desktop)" entry with these states and
sizes, and the notice under Desktop › Window.

## Files

- `src/clients/Coral.Desktop/Coral.Desktop.csproj`: `Velopack` 1.2.161.
- `Program.cs`: `VelopackApp…Run()` first; the resume after an update.
- `Services/Updates.cs` (new): the loop, `CoralReleaseSource`, the space, write and translocation checks, the
  macOS signature check, and `resume.json`. `Services/UpdateKey.cs` (new): the public key.
- `ViewModels/Updates.cs`, `Settings.cs` (the server line hidden with the built-in server), `ShellViewModel.cs`,
  and `Playback/Player.cs` (the resume state).
- `Services/ThisComputer.cs`: the embedded host with `UpdateCheck` off.
- `src/server/Coral.Api/CoralServer.cs`, `CoralHost.cs`, `Program.cs`: `DatabaseTooNewException`, the backup,
  and the exit line.
- `Packaging/package.sh`: vpk (pinned and checked), the runtime swap, the AppDir layout, the new names, and
  `linux/AppRun` and `coral.desktop` for `usr/bin`.
- `Packaging/sign-macos.sh`: `profile` (a notarytool profile for vpk) and `keychain-path`.
  `Packaging/pack-macos.sh` (new): macos-sign's Developer ID packing. `Packaging/vpk.sh` (new): vpk, pinned.
  `Packaging/sign-feed.sh` (new): `key`, `check`, `sign`, `release-key`, `fingerprint`, `cleanup`.
  `Packaging/serve-cut.py` (new): the cut-off download. `Packaging/velopack/LICENSE` (Velopack's MIT license, in
  every package's `licenses/velopack`).
- `Packaging/check-update.sh` (new): the update test below.
- `.github/workflows/desktop.yml`: squashfs-tools and zstd, the update job. `create-release.yml`: `macos-sign`
  rebuilds the feed and signs it, and `publish` uploads the new files. The macOS update test does not block
  the other platforms.
- `docs/versioning.md`, `docs/design/web/README.md`, `src/clients/Coral.Desktop/README` (install and update per
  OS).

## Tests

Run in the box (aarch64): the whole update test (`check-update.sh`) on linux-arm64 AppImages built the way
`package.sh` builds them (`/job/work/box-pack-arm64.sh`), extracted (no FUSE): the shipped package refused the
test key, the older one checked and wrote its library, a damaged and a cut-off download each left it working with
no partial file, the update installed and the new version found the library ("Music folders already added: 1").
The package check stops at libmpv there (the box has none). `package.sh linux-x64` was also run, with a stand-in
libmpv folder: it made the AppImage (with 420's runtime bytes), the `.nupkg` and the feed.


- **Unit tests** (`tests/clients/Coral.Desktop.Tests`, fake source):
  - each state and its line
  - stable and pre-release choice (`2.0.0-beta.1` gets `2.0.0-beta.2` and `2.0.0`; `2.0.0` never gets
    `2.1.0-beta.1`)
  - NeedsNewerServer from server versions
  - Off for debug, not installed and try copies
  - `UpdateCheck.Enabled: false` stops the daily check, and the button still works
  - the feed signature is accepted and a changed feed is rejected
  - no auto-apply at start
  - `resume.json` restores the queue and position, paused
- **The server:** a test in `tests/lib/Coral.Api.EmbeddedTests` adds a fake applied migration to a data folder's
  database, and checks that the standalone server exits with the line and the built-in server reports
  StartFailed. The backup file is made once per version.
- **`UpdatesViewTests`**: the card's states and the notice (already on this branch), and the server line hidden
  with the built-in server.
- **CI update test** (`desktop.yml` › `update`, per RID, `Packaging/check-update.sh`):
  1. The job makes a throwaway test key pair. It builds an **older** package of the same commit, version
     `0.0.1-update.0` (as built: `<v>-update.0` is newer than `<v>` when `<v>` is itself a pre-release such as
     `2.0.0-beta.1`, by SemVer's rules for pre-release fields), with the test public key baked in (`package.sh --test-key`, which sets `CoralUpdateKey`).
     The **newer** package is the real package of this PR, as it ships, with the release key. The job writes a
     feed for it and signs the feed with the test key. So the update installs exactly the package that ships.
     No shipped build reads a key from outside (see Trust).
  2. **The shipped package rejects the test key:** the real package, installed, runs `--update-from` against the
     test-signed feed and must stay the same version. What it must show depends on `UpdateKey.cs`:
     - With the release key: it ends in CheckFailed with the log line about the signature, and its
       `--check-package` fingerprint is the release key's.
     - With no release key (as built, the keys are in `UpdateKey.cs`; this case stays for a build without them): its `--check-package` prints
       "update key: none", and `--update-from` ends in Off with the line "This copy of Coral doesn’t update
       itself." and reads no feed. The rest of the test runs the same: the test-key build still updates to this
       package, which then shows Off.
     The job reads `UpdateKey.cs` to know which case applies, so PR runs pass before and after the key is added.
  3. Install the older package the way a user does: Setup.exe with `--silent` on Windows, the AppImage copied to
     `~/Applications` on Linux (in both the FUSE and the container job), and the unzipped Coral.app on macOS.
  4. Run `--check-package`, which writes data to an empty data folder.
  5. Run the hidden `--update-from <feed folder>`: check, download and apply, the same code as the button.
  6. Check that the new version (the shipped package) runs the package check again on the **same data folder**, and finds the track
     scanned before.
  7. A damaged feed (one byte changed in the `.nupkg`) and a download cut off halfway (`serve-cut.py`, a small
     Python HTTP server that closes the connection halfway; `--update-from` also takes an `http://` address) each
     leave the old version working, with no `.partial` left.
  8. The macOS job has `continue-on-error` on pull requests and no other job `needs` it. A missing arm64 Mac
     holds up nothing. On tags it is strict.
- Run the whole Desktop test project, `Coral.Desktop.EmbeddedTests` and `Coral.Api.EmbeddedTests`.

## Open questions

1. **Feed signing key.** Settled: the user made the keys (current and spare) and set `UPDATE_FEED_KEY` on
   2026-12-22. That the secret matches the current key is first checked on the first `v*` tag.
2. **Database backup before a migration.** Built (`backups/coral-before-<migration>.db`, newest only).
3. **Several releases ahead with a too old server:** settled, NeedsNewerServer for the newest release only.
4. **macOS `.pkg`:** settled, no.
5. **Windows:** settled, both Setup.exe and the portable zip.
6. **439:** this branch now has 439's branch merged in (its server zips, `sources.sh`, `Programs.targets`, and
   `Program.cs` without `UseOwnPrograms`). The release workflow's `publish` needs both tasks' jobs.
   439 is being simplified (the user, 2026-12-22): `BundledPrograms.cs`, its tests and its calls go, because .NET
   starts a program next to the app before it looks on PATH. Nothing of this task uses `BundledPrograms`. Before the
   push, 439's finished branch is merged again, and its version wins where it removes that code (no copy of the old
   code is kept in a conflict). Done: 439's `ffcd5a59` is merged; `BundledPrograms` and its tests are gone, and
   `Program.cs` keeps only the Velopack start and `--update-from` next to 439's version.
