# 334: a script that starts the branch's API on the test library

## Goal

Agents test their own API changes on a scratch Coral.Api. Today the docs tell them to register it on `tests/Content`
(2 s tone albums), on ffmpeg sine albums, or on tracks downloaded from the `coral` service. Screenshots then show
fake music with no covers, embeddings, key, BPM or mood. After this task:

- The box itself gets the machine's `coral-lib` test data (kiruna #333, `data:` on an area).
- `.kiruna/scratch-api.sh` starts the branch's own Coral.Api on a fresh copy of it and prints the URL, a token, the
  PID and the stop command.
- The docs send agents to that script for every screenshot or check of the branch's API. `tests/Content` stays for
  unit/e2e tests, CI and first-run/empty-library states.

## What I found in the code (it shapes the script)

- `ApplicationConfiguration` (src/lib/Coral.Configuration/Configuration.cs): in a container (`/.dockerenv`, which the
  agent box has) **with a `/config` folder**, `CORAL_Paths__Data` is ignored and config.json is read from `/config`.
  So the box data must **not** be mounted at `/config`. Without `/config`, `CORAL_Paths__Data=$RUN` makes Coral read
  `$RUN/config.json` and keep its data in `$RUN` (coral.db, embeddings.db, Thumbnails, Models, DataProtection-Keys).
  The env var also wins over `Paths.Data` inside config.json (environment variables are added after the JSON file).
- coral.db stores absolute paths: `MusicLibrary.LibraryPath` and `AudioFile.FilePath` (under `/music`) and
  `Artwork.Paths` (a JSON column, under the data folder, `/data/...` in coral-lib since the image made it).
  `ScheduledTasks.ScanOnStartup` is true, so a library whose files are not at the stored paths would be emptied by
  the first scan. The copy in `$RUN` is a new folder each start, so the script rewrites these prefixes in the copy.
- Analysis (embeddings, key, BPM, mood) runs in the server process: Coral.Inference (ffmpeg decode, ONNX models in
  `<data>/Models`, see InferenceService). Coral.Essentia.Cli is no longer called, so `-p:SkipEssentiaBuild=true`
  (which only skips copying the CLI into the output) does not stop a re-analysis. The models come with the copied
  `data/`. A missing optional mood model is downloaded from the CDN on first use.
- The web sign-in cookie is protected by the keys in `DataProtection-Keys` (in the data folder), and bearer tokens
  by `Jwt.Secret` in config.json. A copy of both would keep old cookies valid across starts.

## What changes

### 1. `.kiruna/areas.yml`

The server, web, desktop and ios areas get box data (#333's `BoxDataSpecSchema = { data, mounts }`), with the same
mount syntax as the service:

```yaml
x-coral-lib: &coral-lib
  data: coral-lib
  mounts:
    /music: { from: music, ro: true }  # the library was registered at /music
    /coral-lib/config: config          # copied for each run
    /coral-lib/data: data              # copied for each run
```

and `data: *coral-lib` on each of the four areas. Config and data go under `/coral-lib`, never `/config`, for the
reason above. The `coral` service stays as it is. The header comment says what the box gets.

### 2. `.kiruna/scratch-api.sh`

```
.kiruna/scratch-api.sh            # starts the branch's Coral.Api on a copy of coral-lib
.kiruna/scratch-api.sh stop <pid> # same as the printed stop command
```

Steps:
1. **Find the test data.** The three folders come from #333's variables (`dataVar(path)` for `/music`,
   `/coral-lib/config` and `/coral-lib/data`; in a box the mount path, on the Mac the real folder). If a variable is
   not set, the box path itself. `CORAL_LIB=/path/to/coral-lib` (with `music/`, `config/`, `data/`) overrides all
   three, for a run by hand. If `music/`, `config/config.json` or `data/coral.db` is missing it stops with
   "No test library. This area has no coral-lib, or the machine has none." and exit 2.
2. **Fresh folder.** `RUN=$(mktemp -d /tmp/coral-scratch.XXXXXX)`. Copy `config/config.json` to `$RUN/config.json`
   and `data/.` into `$RUN` (`cp -a`), without `DataProtection-Keys`. Each start gets its own folder.
3. **Point the copy at it.** A short `python3 -I` step (stdlib `json` and `sqlite3`, on the box and the Mac):
   - config.json: `Paths.Data = $RUN`, a new random `Jwt.Secret`.
   - coral.db: replace the old music prefix (`/music`, the stored `MusicLibrary.LibraryPath`) with the real music
     folder in `MusicLibrary.LibraryPath` and `AudioFile.FilePath`, and the old data prefix (read from the copied
     config's `Paths.Data`, `/data`) with `$RUN` in `Artwork.Paths`. In a box the music prefix does not change.
   Also `CORAL_Paths__Data=$RUN` on the process, as the code reads it.
4. **Free port.** Ask the OS for one (`python3` binds port 0), retry if it is 5031.
5. **Start.** In the repo root, with job control on so the server gets its own process group:
   `ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://127.0.0.1:$PORT CORAL_Paths__Data=$RUN
   CORAL_Auth__AllowHttpCookies=true dotnet run --project src/server/Coral.Api --no-launch-profile
   -p:SkipEssentiaBuild=true -p:SkipFrontendBuild=true`, output to `$RUN/api.log`, in the background (nohup).
6. **Wait.** Poll `GET /api/health` until it answers 200, up to 10 minutes (the first build is slow). Stop early with
   the last 40 lines of `api.log` if the process exits.
7. **Sign in.** `POST /api/auth/local`. Fail with the server's error if there is no token.
8. **Print** (plain lines, easy to copy):
   ```
   Coral: http://127.0.0.1:41237
   Token: eyJ...   (lasts an hour; POST /api/auth/local for a new one)
   PID: 12345
   Data: /tmp/coral-scratch.Ab12Cd
   Log: /tmp/coral-scratch.Ab12Cd/api.log
   Web: cd src/clients/Coral.Web && CORAL_API=http://127.0.0.1:41237 bun dev
   Check: bun .kiruna/check-coral-service.ts http://127.0.0.1:41237
   Desktop: KIRUNA_SERVICE_CORAL_URL=http://127.0.0.1:41237 (RealServer.SignIn)
   iOS: src/clients/Coral.iOS/scripts/test-server.sh http://127.0.0.1:41237
   Stop: .kiruna/scratch-api.sh stop 12345
   ```
   `stop` kills the process group (`kill -- -PID`, so `dotnet run`'s child Coral.Api stops too), waits for it, and
   removes the data folder. Bash only, no `setsid` (the Mac has none).

### 3. Docs

- **CLAUDE.md** (kept short):
  - Build & Development: the scratch-server `dotnet run` line becomes `.kiruna/scratch-api.sh` (branch API on the
    test library). The raw line stays only for an empty data folder.
  - "Notes to Claude", the coral service bullet: test your own API changes with `.kiruna/scratch-api.sh`.
  - Notes from tasks:
    - The tests/Content note (first user, `onboarding/register?path=tests/Content`, 6 small albums for Play on
      checks) is narrowed to first-run and empty-library states. Play on checks use the script.
    - The "tests/Content tracks are about 2 s long … download a few tracks … GET /api/stream/tracks/{id}/file" note
      is replaced: the test library already has key, BPM, mood and embeddings. For a fresh analysis run, start the
      script and re-analyse an album on the copy with `POST /api/albums/{id}/analyse`.
- **.kiruna/README.md**:
  - The `coral` section's `dotnet run` snippet for "test your own API changes" becomes the script.
  - A short new section "The test library in the box": what the area mounts and where, why not `/config`, what the
    script does, and the stop command.
  - Remove the note "To give a scratch Coral.Api music in the box: make FLAC albums with ffmpeg (lavfi sine…)".
  - The note about fresh `CORAL_Paths__Data` folders for kiruna-render cookies: the script does this itself.
- I grepped the iOS and desktop READMEs for `stream/tracks`, `download`, `sine` and `tests/Content`: only the iOS
  README's CI fixture (ci-server.sh) mentions tone albums, and that stays for CI. If the build finds more, they go too.

## Files

- `.kiruna/areas.yml`
- `.kiruna/scratch-api.sh` (new, executable)
- `.kiruna/README.md`
- `CLAUDE.md`
- `docs/plans/334-a-script-that-starts-the-branch-s-api-on.md`

No app code changes.

## How I will test it

This run's box was made from main's areas.yml, so it has no `/music` yet. In this box:
1. The failure path: no test data → the clear message and exit 2. (I can't build a stand-in from the `coral`
   service: its files are in its own container.)
2. For the happy path I need real coral-lib in the box. If the follow-up/build run has it (the areas.yml change is
   on the branch), I run there: `.kiruna/scratch-api.sh`, then `bun .kiruna/check-coral-service.ts <url>` (albums
   above 0, recommendations), then `CORAL_API=<url> bun dev` and one kiruna-render of `/albums` with real covers.
   Then `stop`, and check the process and folder are gone.
3. One re-analysis on the copy: note an album's tracks' key, BPM and mood, `POST
   /api/albums/{id}/analyse`, wait until `GET /api/sound-analysis` (SoundAnalysisController) is idle, and check the
   tracks have key, BPM and mood again with a newer analysis time. If no new values come back, I find why before the
   docs give that advice, and either fix the script (for example a missing model or ffmpeg) or the docs say what a
   real analysis run needs.
4. Start it twice: two folders, two ports, a cookie from the first is not valid on the second.
5. `bash -n` and `shellcheck` if it is in the box.

## Open questions

1. **Variable names.** I could not read kiruna's `dataVar(path)` in this box (the kiruna repo is private, the agent
   binary has no copy). The script falls back to the box mount paths, so a box works either way. On the Mac it needs
   the real names. I will read them from the build run's environment (`env | grep KIRUNA`) and use those; if they are
   not there, the Mac uses `CORAL_LIB=...`.
2. **Does the build run get the box data?** kiruna reads areas.yml from the branch or from main. If from main, the
   happy-path check can only run after merge. Then I report the failure path and the dry parts (copy, rewrite, port,
   start, health, sign-in) tested against a copy built from `tests/Content` with the same layout, and say so.
3. **Copy size.** `data/` holds the embedding model and artwork. A full copy on each start costs some seconds and disk.
   I use `cp -a` (and `-c` clone on macOS APFS when it works). If it is too slow, a later task can link the model.
4. **The Mac host run** may not allow `dotnet run` in its sandbox. The script has no Mac-only parts, but I can only
   test it in a box.

## As built

- **Variable names** (from the user: kiruna's `dataVar` is `KIRUNA_DATA_` plus the mount path with every run of
  non-alphanumerics as `_`, trimmed, upper-cased): `KIRUNA_DATA_MUSIC`, `KIRUNA_DATA_CORAL_LIB_CONFIG`,
  `KIRUNA_DATA_CORAL_LIB_DATA`. Each folder comes from its variable, else the box mount path if it exists, else
  `CORAL_LIB/<music|config|data>`.
- **iOS line** (review finding): the printout and `.kiruna/README.md` add
  `iOS: src/clients/Coral.iOS/scripts/test-server.sh <url>` (it takes the URL as its first argument).
- **Happy path on real coral-lib**: this build run had no box data, so the dry parts were tested on a stand-in (below).
  The user runs the happy path after merge.
- **Path rewrite**: the old music prefix is the one `MusicLibraries.LibraryPath` (the script requires exactly one
  library), the old data prefix is config.json's `Paths.Data`. Every TEXT column in coral.db is rewritten: values that
  start with the old prefix, and `"<old>/` inside JSON (Artworks.Paths). This also covers `SkippedFiles.FilePath`.
- **Stop**: `scratch-api.sh stop <pid>` reads the folder from `/tmp/coral-scratch-<pid>.dir`, kills the process group
  and removes the folder. The copy skips `DataProtection-Keys` with `cp -a` then `rm` (no GNU-only tar flags).
- **Tested on a stand-in coral-lib** (3 albums downloaded from the `coral` service with covers, analysed by a scratch
  server registered at another path, laid out as `music/`, `config/`, `data/`), because the box had no coral-lib.
  The stored paths were under `/tmp/build-lib`, deleted before the test, so the rewrite was exercised for both music
  and data. kiruna-render is not in this box, so the check render used playwright-cli.
