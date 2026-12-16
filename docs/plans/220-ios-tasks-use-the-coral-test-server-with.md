# 220: iOS tasks use the Coral test server with real music

## Goal

iOS tasks on the Mac get the `coral` scratch server (real music, covers, embeddings) that server, web and desktop
tasks already have. With kiruna #219 a host run starts it in Docker on the Mac and gives the run
`$KIRUNA_SERVICE_CORAL_URL` (`http://127.0.0.1:<published port>`). The agent runs the app and the UI tests against it
in a few steps. CI keeps `scripts/ci-server.sh` with its generated tones.

## What changes

### 1. `.kiruna/areas.yml`

- The `ios` area gets `services: { coral: *coral }`, as server, web and desktop have it. kiruna adds the `coral-lib`
  need, and the Mac has coral-lib.
- The header comment names the ios area too and says that on a host run the URL is `http://127.0.0.1:<port>`.
  The service's env stays as it is: a request to `127.0.0.1` names the server by IP, so `/api/auth/local` allows it
  without `TrustedHostNames`. The container sees the request from Docker's gateway, a private address, so it counts
  as the local network.

### 2. `src/clients/Coral.iOS/scripts/test-server.sh` (new)

The steps every iOS task would repeat, in one script:

```
scripts/test-server.sh [url]        # url defaults to $KIRUNA_SERVICE_CORAL_URL
```

1. Checks `GET /api/health`.
2. Signs in with `POST /api/auth/local`, device `{ name: "iOS tests", type: "Native", os: "iOS" }`.
3. Counts the albums (`GET /api/albums/all`) and fails when there are none.
4. Prints the lines to copy, with the server and the token filled in:
   - run the app signed in: `kiruna-simctl --env CORAL_DEBUG_SERVER=… --env CORAL_DEBUG_TOKEN=… launch $KIRUNA_SIMULATOR <bundle id>`
   - the UI tests: `--test-env CORAL_TEST_SERVER=… --test-env CORAL_TEST_DEBUG_TOKEN=… --test-env CORAL_TEST_TOKEN=… --test-env CORAL_TEST_MPV_AO=null`

It prints and does not run them: kiruna-simctl and kiruna-xcodebuild leave the sandbox only when called alone, never
from inside a script. The access token lasts an hour. The script says so, and a task runs it again for a new token.
It uses curl and python3, like ci-server.sh, so it needs no Bun and runs in CI too.

### 3. UI tests (`CoralUITests/CoralUITests.swift`)

The test server has no password, and its library differs per machine.

- **Sign-in.** `signIn()` keeps typing the password when `CORAL_TEST_PASSWORD` is set (CI, ci-server.sh). When it
  is not set and `CORAL_TEST_DEBUG_TOKEN` is, it starts the app in the debug session (`CORAL_DEBUG_SERVER` and
  `CORAL_DEBUG_TOKEN`, the path the radio and shot tests already use) and waits for the hub. So the ~30 tests that
  call `signIn()` run against the test server. `testLockScreenControls` reads `CORAL_TEST_DEBUG_TOKEN` when
  `CORAL_TEST_TOKEN` is unset.
- **Tests of the sign-in screen itself** (`testWrongPasswordShowsError`, `testStaleTokenRefreshes`, the typed sign-in
  in `testShotsLibraryPages`) skip without a password.
- **Album from the library.** A small helper (`TestLibrary`) asks the server, with the token, for
  `GET /api/albums/all` and `GET /api/albums/{id}`, and picks the first album with at least two tracks, its artist
  and a track. `env["CORAL_TEST_ALBUM"] ?? "Still Lets Me Down"` (and "Discovery", "Midnight Marauders",
  "A Little While Longer") becomes `try album()`: `CORAL_TEST_ALBUM` when set (CI sets it), else the pick. The same
  goes for `CORAL_TEST_ARTIST` and `CORAL_TEST_TRACK`. With neither, the test skips with a reason.
- **Radio.** With no `CORAL_TEST_RADIO_TRACK`, the helper finds a track whose `GET /api/tracks/{id}/radio` has more
  than the seed. `testTrackRadio` also needs a track with no radio (`CORAL_TEST_RADIO_NONE`). The real library has
  embeddings for every track, so it skips there with a reason. `testTrackRadioOffline` needs only the seed and runs.
- **Tests that need exact content** skip unless their variables are set: `testDiscographyAllTypes` and
  `testArtistReleaseCount` (the tone artist and its 8 releases), `testShotsCantPlay` (a track whose file is missing),
  `testLockScreenControls` (a fixed album and next track: it moves to the picked album and the picked album's second
  track).
- CI sets every variable it sets today, so the smoke tests run the same.

### 4. Docs

- **`src/clients/Coral.iOS/README.md`**, "UI tests": two ways.
  - The test server with real music (`$KIRUNA_SERVICE_CORAL_URL`, `scripts/test-server.sh`): screenshots, and
    checking how a change looks and behaves. With the kiruna-xcodebuild `--test-env` line and the
    kiruna-simctl launch line.
  - `scripts/ci-server.sh`: only to reproduce what CI's smoke tests do.
  - Removed: the paragraph on a throwaway API by hand (`dotnet run` with `CORAL_Paths__Data`, the `HOME` note). The
    test server replaces it, and CLAUDE.md already covers a scratch Coral.Api. The ci-server.sh paragraph keeps the
    `fixture.env` and model download lines: CI still needs them.
- **`.kiruna/README.md`**: the section heading and text name the ios area. A new "iOS (host runs)" item: the service
  runs in Docker on the Mac, at `127.0.0.1:<port>`, the script, the two launch lines, and when to use ci-server.sh.
- **`CLAUDE.md`**: the "kiruna agents … scratch Coral" note names iOS tasks too: on the Mac at
  `$KIRUNA_SERVICE_CORAL_URL`, `scripts/test-server.sh`, ci-server.sh only to reproduce CI.
- **Workaround notes.** CLAUDE.md has no note about ci-server.sh on the Mac. The README's `HOME` note goes with its
  paragraph. The `CORAL_TEST_THEME` note stays (it is about the tests).

### Copy

No screen text changes. New script and test lines (logs):

- — → "No server. Pass its URL or set KIRUNA_SERVICE_CORAL_URL."
- — → "Coral is not healthy at <url>."
- — → "Sign-in failed: <status> <error>."
- — → "The library has no albums."
- — → "Signed in to <url>. <n> albums."
- — → "Run the app signed in:"
- — → "Run the UI tests with:"
- — → "The token lasts one hour. Run this script again for a new one."
- — → skip "Needs CORAL_TEST_PASSWORD. The test server has no password."
- — → skip "Needs a server and a token: CORAL_TEST_SERVER and CORAL_TEST_DEBUG_TOKEN."
- — → skip "No album with two tracks in this library."
- — → skip "Needs CORAL_TEST_RADIO_NONE. Every track in this library has a radio."
- — → skip "Needs CORAL_TEST_ARTIST with its release count. This library differs per machine."
- — → skip "Needs CORAL_TEST_TRACK, a track whose file is missing."

## Files

- `.kiruna/areas.yml`
- `src/clients/Coral.iOS/scripts/test-server.sh` (new)
- `src/clients/Coral.iOS/CoralUITests/CoralUITests.swift`
- `src/clients/Coral.iOS/README.md`, `.kiruna/README.md`, `CLAUDE.md`

## How to test

`$KIRUNA_SERVICE_CORAL_URL` is not set in this run (main's areas.yml has no ios service yet). Docker is not reachable
from this run's sandbox (`permission denied` on `/var/run/docker.sock`), so the image cannot be started by hand.
In its place:

1. A scratch Coral.Api from this branch on a free port with its own data folder, the first user registered and
   `tests/Content` (6 small albums) registered. `/api/auth/local` works there on `127.0.0.1` as on the service.
2. `scripts/test-server.sh http://127.0.0.1:<port>` prints both lines. Run the app with the kiruna-simctl line and
   take a screenshot: Home signed in.
3. `kiruna-xcodebuild build-for-testing`, then with the printed `--test-env` lines and no `CORAL_TEST_ALBUM`:
   - `testPlayNextUndo`, `testGoToAlbumFromSearch`, `testShotsAlbumHero` (album from the library, debug-session sign-in);
   - `testWrongPasswordShowsError`, `testDiscographyAllTypes` (skip with their reason);
   - `testTrackRadio` (skips: these albums have no embeddings).
4. The CI path stays the same: `kiruna-ci` on the branch, the smoke tests pass with ci-server.sh.
5. Stop the scratch server by PID.

What this run cannot check: the real service on the Mac (Docker, the published port, real music, radio). The first
iOS task after the merge should check that `$KIRUNA_SERVICE_CORAL_URL` is set, `bun .kiruna/check-coral-service.ts`
passes, `scripts/test-server.sh` signs in, the simulator reaches the URL, and `testTrackRadioOffline` and a few
album tests pass with real music.

## Open questions

- None that block. Assumed: the tests pick the album themselves (env vars still win), and the script only signs in
  and prints the lines.
