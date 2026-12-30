# kiruna in Coral

`areas.yml` says which areas kiruna runs Coral's tasks in, their image and setup script, and their services.

## The `coral` scratch server (server, web, desktop and ios areas)

Every run in the server, web and desktop areas gets its own Coral server with real music, next to the box on the run's
network: `http://coral:5000`, also in the box as `$KIRUNA_SERVICE_CORAL_URL`. It is thrown away when the run ends.
An ios run is on the Mac (a host run). There kiruna starts the same server in Docker on the Mac, and
`$KIRUNA_SERVICE_CORAL_URL` is `http://127.0.0.1:<port>`.

- **Image**: `ghcr.io/goats2k/coral:latest`, main's server built from the repo's `Dockerfile` by
  `.github/workflows/server-image.yml`. The image is public, like `coral-agent`, so `docker pull` works on any
  machine without a login. kiruna can't build images, so it runs main's code. For screenshots and checks of the
  branch's own API changes, use `.kiruna/scratch-api.sh` (below).
- **Data**: the machine's `coral-lib` test data (`testData:` in its machine.yml; these areas only run on machines
  that have it). It differs per machine (one machine's was made by hand from real albums; others copy it or build their
  own from samples of their music), but the layout is the same: `music/` (real FLAC) is mounted read-only at
  `/music`, where the library was registered; `config/` (config.json) and `data/` (coral.db with one user,
  `kiruna`, embeddings for every track, the embedding model, artwork) are copied for each run, so a run may change
  them.
- **Sign in without a password**: from the box, `POST /api/auth/local`. The run network is private, so it counts as
  the local network, and `CORAL_Auth__TrustedHostNames__0=coral` lets the `coral` host name sign in. No password is in
  the repo.
- **Sign-in cookie over plain http**: the image runs as Production, where plain http sign-in only works for browsers on
  the local network. `CORAL_Auth__AllowHttpCookies=true` allows it from any address. Real deployments leave it off.

  ```bash
  TOKEN=$(curl -s -X POST "$KIRUNA_SERVICE_CORAL_URL/api/auth/local" -H 'Content-Type: application/json' \
    -d '{"device":{"name":"agent","type":"Native","os":"Linux"}}' | bun -e 'console.info(JSON.parse(await Bun.stdin.text()).accessToken)')
  curl -s -H "Authorization: Bearer $TOKEN" "$KIRUNA_SERVICE_CORAL_URL/api/albums/all"
  ```

- **Web**: `bun dev` in src/clients/Coral.Web proxies to `$KIRUNA_SERVICE_CORAL_URL` when `CORAL_API` isn't set. In a
  box (`KIRUNA=1`) the proxy sends the API's own origin, so the page signs in by itself, and kiruna-render shows real
  albums and covers.
- **Browser tests**: the image has Playwright's headless shell and Firefox, `playwright-cli`, and PulseAudio for a silent
  sound device (Firefox plays no audio at the right speed without one). `CORAL_E2E=coral bun run e2e` in
  src/clients/Coral.Web runs Coral.Web's browser tests against this server. See CLAUDE.md, "Browser tests".
- **Desktop**: the app has no screen in the box, so the headless view tests in `tests/clients/Coral.Desktop.Tests`
  draw it. `RealServer.SignIn()` signs in to `$KIRUNA_SERVICE_CORAL_URL` with `POST /api/auth/local` and returns a
  `CoralApi`. Pass it to `ViewShell.Create(await RealServer.SignIn(), name: "...")`. `RealServerViewTests` is the
  example: it draws Home and the first album and saves `real-home.png` and `real-album.png` to `CORAL_VIEW_OUT`.
  Copy it for the screens a task changes, and send the PNGs with `add_screenshot`:

  ```bash
  CORAL_VIEW_OUT=/job/shots dotnet test tests/clients/Coral.Desktop.Tests --filter RealServerViewTests
  ```

  Without the variable these tests return at once, so CI and a plain `dotnet test` need no server. To try them
  elsewhere, set `KIRUNA_SERVICE_CORAL_URL` to your own scratch server.
- **iOS (host runs)**: the simulator reaches `$KIRUNA_SERVICE_CORAL_URL` on 127.0.0.1. The URL is an IP address, so
  `POST /api/auth/local` needs no trusted host name. `src/clients/Coral.iOS/scripts/test-server.sh` signs in and
  prints two lines: a `kiruna-simctl … launch` line that opens the app signed in, and the `--test-env` options for
  `kiruna-xcodebuild` (`CORAL_TEST_SERVER`, `CORAL_TEST_DEBUG_TOKEN`). Copy them and run each command alone. The UI
  tests take their album from the library. See "UI tests" in `src/clients/Coral.iOS/README.md`.
  - Use the test server for screenshots, and to check how a change looks and behaves.
  - Use `scripts/ci-server.sh` (tone albums) only to reproduce what CI's smoke tests do. CI keeps using it.
- **Fake data or the real server**: use fake data (`Make.Api()` in the desktop tests) for unit tests and for exact
  states that are hard to reach, like errors, empty pages and offline. Use the real server for screenshots and to
  check how a change looks and behaves with real covers, long titles, big albums and real recommendations.
- **Check it**: `bun .kiruna/check-coral-service.ts` (health, sign-in, the album count, which must be above 0,
  recommendations for an album). `bun .kiruna/check-coral-service.ts <url> <n>` requires exactly n albums.

### By hand, on a machine with the test data

```bash
LIB=/path/to/kiruna-testdata/coral          # the machine's testData folder for coral-lib
RUN=$(mktemp -d) && cp -a "$LIB/config" "$LIB/data" "$RUN/"
docker pull ghcr.io/goats2k/coral:latest
docker run --rm -d --name coral-scratch -p 127.0.0.1:5098:5000 \
  -v "$LIB/music:/music:ro" -v "$RUN/config:/config" -v "$RUN/data:/data" \
  -e CORAL_Auth__TrustedHostNames__0=coral -e CORAL_Auth__AllowHttpCookies=true ghcr.io/goats2k/coral:latest
bun .kiruna/check-coral-service.ts http://127.0.0.1:5098
docker rm -f coral-scratch && rm -rf "$RUN"
```

Use any free port, never 5031 (the real server).

### Keeping the image current

`docker run` only pulls an image that isn't on the machine yet, and kiruna services have no pull policy. After main
changes the server, run `docker pull ghcr.io/goats2k/coral:latest` on the machine.

### Keeping the analysis current

The test data stores every track's analysis (embedding, key, BPM, mood, valence and energy), so a run never computes
it. When main adds a new kind of analysis, fill it in on each machine's test data:

```bash
bash .kiruna/analyse-test-data.sh /path/to/kiruna-testdata/coral [port]
```

It starts main's server on a copy of `data/`, analyses every album again, waits until it is idle, then swaps the copy
in and keeps the old one as `data.bak-<time>`. About 5 minutes for 300 tracks. Tracks shorter than 1 minute or longer
than 15 are never analysed.

## The branch's API on the test library: `.kiruna/scratch-api.sh`

The server, web, desktop and ios areas also give the box itself `coral-lib` (`data:` in `areas.yml`): `music/`
read-only at `/music` (where the library was registered), `config/` at `/coral-lib/config` and `data/` at
`/coral-lib/data`. Config and data go under `/coral-lib`. In a box (`/.dockerenv`), a `/config` folder makes Coral
ignore `CORAL_Paths__Data`. On the Mac kiruna gives the real folders in `KIRUNA_DATA_MUSIC`, `KIRUNA_DATA_CORAL_LIB_CONFIG`
and `KIRUNA_DATA_CORAL_LIB_DATA`. Without those or the box paths, `CORAL_LIB=<folder>` (with `music/`, `config/`,
`data/`) is used, for a run by hand.

Use it for every screenshot or check of the branch's API changes. The QA preview (`.kiruna/preview-web.sh`, below)
starts it too.


```bash
.kiruna/scratch-api.sh                   # prints Coral: <url>, Token:, PID:, the bun dev and check lines, Stop:
cd src/clients/Coral.Web && CORAL_API=<url> bun dev
bun .kiruna/check-coral-service.ts <url>
src/clients/Coral.iOS/scripts/test-server.sh <url>   # iOS: the app and UI tests on the branch's API
.kiruna/scratch-api.sh stop <pid>        # stops the server and removes its folder
```

Each start copies `config.json` and `data/` into a new folder under `/tmp`, so a run may change them. The copy gets a
new JWT secret and no `DataProtection-Keys`, so sign-ins and kiruna-render cookies from an earlier start are not
valid. coral.db keeps full paths (music files, artwork), and Coral scans on start, so the script rewrites them for the
copy. It runs `dotnet run --no-launch-profile -p:SkipFrontendBuild=true` in Development on
a free port (never 5031), waits on `/api/health` and signs in with `POST /api/auth/local`. The first start builds, so
it takes a few minutes. Without the test data it stops with "No test library" and exit 2.

The library already has key, BPM, mood and embeddings. For a fresh analysis run, `POST /api/albums/{id}/analyse` on
the copy and wait until `GET /api/sound-analysis` says `analysing: false`. Analysis runs in the server, so the skipped
Essentia build does not matter. `tests/Content` stays for unit and e2e tests, CI, and first-run or empty-library
states.

## QA: preview and installs

A task stops at Ready for QA only when its area has a `preview:` or a `deploy:` (kiruna #396). The user tries the
change there before the PR.

- **web and server: a preview.** `.kiruna/preview-web.sh` runs the branch's Coral.Web and Coral.Api on `$PORT` until
  it is stopped. It runs `setup-web.sh`, builds Coral.Web, starts the API with `scratch-api.sh` (a fresh copy of
  coral-lib on its own port) and serves the build with `vite preview`, which proxies `/api` and `/hubs` to the API.
  With `KIRUNA=1` the proxy sends the API's own origin, so the page signs in without a password by any host name.
  `CORAL_PREVIEW=1` lets Vite answer any host name. kiruna waits for `/api/health` on `$PORT`, which answers when both
  are up. SIGTERM or Ctrl-C stops both and removes the data copy. Server tasks get the same preview, since API
  changes are tried through the web client.

  ```bash
  PORT=5180 .kiruna/preview-web.sh   # then open http://<this machine>:5180, Ctrl-C stops it
  ```

  The first start builds Coral.Api and Coral.Web (a few minutes in a box).
- **ios: Install on iPhone.** `deploy: ios`. On satellite, machine.yml maps it to
  `/Users/jpg/.kiruna/hooks/coral-ios-device.sh` (`check`, `install <checkout>`), the same script as the post-merge
  hook. The operator sets it up.
- **desktop: try a branch on the PC.** `deploy: desktop` with `qa: false`, so tasks go to the PR after review and
  nothing waits. The install button on the task page (kiruna #428) builds the task's reviewed commit of Coral.Desktop
  for win-x64 on a Windows PC and opens it. Its window title says `Coral (try <task>)`.
  - The worker runs in WSL. kiruna clones the commit there and calls `.kiruna/try-desktop.sh check`, then
    `install <clone>`. The shim calls Windows PowerShell 5.1 (`powershell.exe`) through interop and runs the clone's
    own `.kiruna/try-desktop.ps1`. The clone's path goes over as `wslpath -w` (`\\wsl.localhost\<distro>\...`), the
    task, commit and commit date through `WSLENV`.
  - Everything is in `%LOCALAPPDATA%\Coral Try`: `src\` (a local copy of the clone; bin and obj stay between installs),
    `builds\<task>-<sha7>\`, `data\` (`CORAL_DESKTOP_DATA`: sign-in, preferences, logs, downloads, its own
    single-instance lock), `data\server\` (`CORAL_Paths__Data`) and `install.log` (the last install's full log).
  - A try build started by hand (a pinned taskbar icon, its exe) has no variables. It picks the same `Coral Try\data`
    and `data\server` folders by itself (`AppData.Override`, `TryCopy.KeepServerDataApart`).
  - The script starts the app with `Start-Process` and no `-Redirect` option. With one, the app inherits the script's
    output handles, and kiruna waits through WSL interop until the app closes.
  - It runs beside the user's own Coral.Desktop. A new install closes only the last try copy (a `Coral.Desktop.exe`
    started from `Coral Try\builds\`) and removes the older builds. It never stops or changes the user's Coral, its
    data, or the server on port 5031. The sign-in stays in `data\`, so the user signs in once.
  - One-time setup on the PC: the .NET 11 SDK on Windows, and `libmpv-2.dll` with its `licenses\` folder in
    `%LOCALAPPDATA%\Coral Try\libmpv\win-x64\` (the `libmpv-win-x64` artifact of `libmpv.yml` on main). `check`
    says what is missing. A branch that changes `src/tools/libmpv-build` still gets that library.
    The artifact also has `programs\` with ffmpeg and ffprobe. Without it, the try copy uses ffmpeg from PATH.
  - The machine.yml line, in the same shape as the ios one:

    ```yaml
    deploy: { desktop: <a Coral checkout in WSL>/.kiruna/try-desktop.sh }
    ```

  - Tests (no Windows needed): `pwsh -NoProfile -File .kiruna/try-desktop.test.ps1` and
    `bash .kiruna/try-desktop.test.sh`.
  - **Built-in server (task 419).** A try copy must never open the user's real library or server data. The script
    starts it with `CORAL_Paths__Data=%LOCALAPPDATA%\Coral Try\data\server`, and a try build started by hand sets it
    itself, so the built-in server must keep honouring that variable. It must not use port 5031 or `%LOCALAPPDATA%\Coral`. The publish already passes
    `-p:SkipFrontendBuild=true -p:SkipSwaggerGen=true` for the Coral.Api build steps.

## What a box has besides .NET

- **Coral.Web's packages**: the server, web and desktop setups install them. The desktop setup goes on without them when
  the package registry is away, and prints the command to run later.
- **A C compiler**: gcc, make, nasm and pkgconf, for Coral's ffmpeg and ffprobe
  (`src/tools/libmpv-build/README.md`, "Trying a change in a kiruna box").

## Tests in a box with little memory

A box can have 3 GB of memory. A command that uses more is stopped with exit code 137.

- **Web browser tests**: `bun run e2e` runs 2 workers when `KIRUNA` is set (`playwright.config.ts`). CI and a
  developer machine keep Playwright's default. Pass `--workers=1` if a run still stops with 137.
- **.NET tests**: build first with one MSBuild node, stop the build servers, then test without a build. Do one test
  project at a time.

  ```bash
  dotnet build tests/lib/Coral.Api.Tests -m:1 -p:SkipFrontendBuild=true
  dotnet build-server shutdown
  dotnet test tests/lib/Coral.Api.Tests --no-build
  ```

  Measured in a box for Coral.Api.Tests: a plain `dotnet test` used about 0.9 GB at its peak, these steps about 0.5 GB.
  Avoid a plain `dotnet test` or `dotnet build` of the whole solution in a box.

## Notes from tasks

- kiruna-render's browser keeps cookies between renders. When you compare signed-in states, start each server with `.kiruna/scratch-api.sh` (a fresh folder each time). If you reuse a data folder, an old cookie can still be valid and make a broken run look signed in.
