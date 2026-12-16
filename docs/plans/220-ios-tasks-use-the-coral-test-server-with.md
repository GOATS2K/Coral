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
- **Tests of the sign-in screen itself.** `testStaleTokenRefreshes` skips without a password (the debug session has no
  refresh token). `testWrongPasswordShowsError` types a wrong password, so it runs on any server. The typed sign-in
  in `testShotsLibraryPages` becomes `signIn()`.
- **Two kinds of test, never mixed.** A test either takes its content from the library pick or needs exact
  content. A test that needs exact content never uses the pick: it has its own variables and skips without them.
  So a picked track is never treated as, say, a missing-file track.

- **Pick from the library.** A small helper (`TestLibrary`) asks the server, with the token, for
  `GET /api/albums/all` and `GET /api/albums/{id}`, and picks the first album (by name) with at least three tracks
  (some tests open the third track's menu) and one artist other than Various Artists, preferring plain names, which
  type reliably. The pick is that album, its artist and its track titles in order. With no token but a password
  (ci-server.sh by hand), the helper signs in with `POST /api/auth/login`. `CORAL_TEST_ALBUM` still wins when set (CI sets it).
  `CORAL_TEST_ARTIST` keeps one meaning: the picked album's artist, used only where today it already is the album's
  artist. With neither a variable nor an album with three tracks, the test skips.

  | Test | Today | With the pick |
  | --- | --- | --- |
  | The album tests that call `signIn()` (`testPlayNextUndo`, `testPlayingContextPause`, `testMoreLikeThis*`, `testNextChangesTrackInPlace`, `testGoToAlbum*`, `testPreviousFromAutoplayGoesToQueue`, `testAlbumGenreFirst`, `testPlaylistSwipeAndQueueBar`, `testRemoveDownload`, `testOfflineLibrary`, `testDownloadedOnlyFilter`, `testPlaylistFlow`, `testFavouriteIsShared`, `testShuffleThenAutoplay`, `testAutoplay`, `testDownloadAlbum`) | `CORAL_TEST_ALBUM ?? "Still Lets Me Down"` or `"A Little While Longer"` | the album |
  | `testHideFromRecommendations`, `testShotsAlbumHero` | `"Discovery"`, or `CORAL_TEST_ALBUM` required | the album |
  | `testShotsNowPlaying`, `testShotsHomeScrolled`, `testShotsLibraryPages` | `"Midnight Marauders"`, `"A Little While Longer"`, `"Lenzman"`; queue rows by fixed title (`"8 Million Stories"`, `"Steve Biko"`) | the album, its artist, its 2nd and 3rd track titles: the queue shots move the 3rd above the 2nd, then remove the 3rd (a shot whose row is missing is left out, as today) |
  | `testScreenshotBugs` | `CORAL_TEST_ARTIST ?? "Technimatic"`, `CORAL_TEST_ALBUM ?? "Still Lets Me Down"` | the album and its artist |
  | `testBrowsePlayAndControl`, `testLockScreenControls` | `"Midnight Marauders by A Tribe Called Quest"`, next track `"Steve Biko (Stir It Up)"` | the album and its artist; next is its 2nd track title |
  | `testAutoplay` | last track `"For Your Sampling Pleasure"`, first recommendation `"Youths of Today"` | the album's last track; the playing More like this row (`CORAL_TEST_REC` still names one) |
  | `testShotsSearch` | query `"Tribe"` | the first word of the album's artist |
  | `testTrackRadioOffline` | `CORAL_TEST_RADIO_TRACK` required | when unset, the first of the album's tracks whose `GET /api/tracks/{id}/radio` has more than the seed |

- **Exact content: own variables, no pick, skip without them.**

  | Test | Needs | Variables |
  | --- | --- | --- |
  | `testShotsCantPlay` | a track whose file is missing | `CORAL_TEST_MISSING_ALBUM` and `CORAL_TEST_MISSING_TRACK` (renamed from `CORAL_TEST_ALBUM` and `CORAL_TEST_TRACK`, which only this test reads as a track) |
  | `testDiscographyAllTypes` | an artist with every release type | `CORAL_TEST_DISCOGRAPHY_ARTIST` (renamed from `CORAL_TEST_ARTIST`). Default "Coral Test Artist" when the library has that artist, else skip |
  | `testArtistReleaseCount` | the scratch library's artists and counts (built into the test) | none. Runs only when the library has "Coral Test Artist", else skips |
  | `testTrackRadio` | a track with no radio | `CORAL_TEST_RADIO_TRACK` may come from the pick. `CORAL_TEST_RADIO_NONE` never does. The real library has embeddings for every track, so it skips there |
  | `testPlayOn`, `testShotsGlassSurfaces`, `testNowPlayingAddToPlaylist` | the fake Play on device or `CORAL_TEST_DEBUG_ALBUM` | unchanged: they skip without them, as today |

  No CI smoke test reads a renamed variable (CI sets `CORAL_TEST_ALBUM`, the radio pair, the password and the token),
  so CI does not change.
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
- — → skip "No album with three tracks in this library."
- — → skip "No album named <name> in this library."
- — → skip "<album> has fewer than two tracks."
- — → skip "<album> has no tracks."
- — → log "TestLibrary: playing <album> by <artist>, <n> tracks"
- — → skip "No track with a radio on this album. Set CORAL_TEST_RADIO_TRACK."
- — → skip "Needs CORAL_TEST_RADIO_NONE. Every track in this library has a radio."
- — → skip "Needs Coral Test Artist from the scratch library. Set CORAL_TEST_DISCOGRAPHY_ARTIST for another artist."
- — → skip "Needs Coral Test Artist from the scratch library."
- — → skip "Needs CORAL_TEST_MISSING_ALBUM and CORAL_TEST_MISSING_TRACK, a track whose file is missing."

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
   - `testLockScreenControls` (album and next track from the library);
   - `testWrongPasswordShowsError` (runs), `testShotsCantPlay`, `testStaleTokenRefreshes` (skip with their reason);
   - `testDiscographyAllTypes`, `testArtistReleaseCount` (skip: `tests/Content` has no Coral Test Artist);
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
