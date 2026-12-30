# Coral for iOS

Native SwiftUI client for Coral, following the "Quiet Y2K" design.
Audio plays through libmpv ([MPVKit](https://github.com/mpvkit/MPVKit)); lock screen and Control Center
controls go through `MPNowPlayingInfoCenter` / `MPRemoteCommandCenter`.

## Build

```bash
brew install xcodegen
cd src/clients/Coral.iOS
xcodegen generate          # Coral.xcodeproj is generated, not checked in
open Coral.xcodeproj       # pick your iPhone and Run
```

Signing uses `DEVELOPMENT_TEAM` in `project.yml`; Xcode must be signed in to that team (Settings → Accounts).

Every target builds in Swift 6 language mode, so a data race is a build error.

## Lint

```bash
scripts/lint.sh
```

The first run downloads the SwiftLint release that CI's Lint step names (`.github/workflows/ios.yml`), checks its SHA-256
and keeps it in `build/swiftlint`. To use another binary, set `SWIFTLINT`. On Linux you must set it.

`.swiftlint.yml` has three rules from `docs/ios-code-rules.md`: no `print` or `NSLog` in the app, no sleep in UI
tests, and a comment on each `@unchecked Sendable`, `nonisolated(unsafe)` and `assumeIsolated`. CI runs it first.

## Layout

- `Coral/API`: REST client and DTOs. Signs in as a native device and keeps the bearer token in the keychain.
- `Coral/Player`: `MPV.swift` wraps libmpv (audio only, exclusive session so iOS shows Now Playing).
  `Player.swift` owns the queue and keeps mpv's playlist at [current, next] for gapless playback. Its parts are in
  `Player+Engine.swift` (the queue to mpv, mpv's events), `Player+Autoplay.swift`, `Player+LockScreen.swift` and
  `Player+PlayOn.swift`.
- `Coral/App`: the models. `AppModel` holds the session and its parts: `Navigation` (`app.nav`), `AppSettings`
  (`app.settings`), `Reachability` (`app.reachability`) and `Catalog` (`app.catalog`, the albums and artists).
- `Coral/UI`: screens and design tokens (`Theme.swift`), one screen per file. Screens with several files have a
  folder: `NowPlaying`, `Settings`, `Library`, `Playlists`, `Collections`.

## Shoot a view

`CoralTests/Shots/ViewShots.swift` shoots views with fake data in light and dark and saves PNGs. It hosts each view in
its own window on the app's scene. The cases are in `CoralTests/Shots/ShotCases.swift`. Add one there for a new view
or design case. The code is in the test target, so it is not in the app's release build.

```bash
xcodegen generate          # after adding a file
kiruna-xcodebuild --cwd src/clients/Coral.iOS --test-env CORAL_SHOTS=<folder> --test-env CORAL_SHOT=track-details,now-playing \
    -project Coral.xcodeproj -scheme Coral test -only-testing:CoralTests/ViewShots
```

- `CORAL_SHOTS`: the folder for `<name>-light.png` and `<name>-dark.png`. The test skips without it.
- `CORAL_SHOT`: the case names, separated by commas. Without it, every case is shot.

Outside kiruna, use `xcodebuild` with `TEST_RUNNER_CORAL_SHOTS` and `TEST_RUNNER_CORAL_SHOT`, and a simulator
`-destination`.

## Version

Settings › About shows the version, the build number, the commit and the commit's date: "1.2.19 (805) · 3b2913b ·
21 Dec 2026". The build step "Coral build info" (`scripts/build-info.sh`) works them out from the repo's `VERSION` and
git (`scripts/version.sh`, see `docs/versioning.md`) and writes them into the built app's Info.plist; `CORAL_COMMIT` and
`CORAL_COMMIT_DATE` override git. `MARKETING_VERSION` and `CURRENT_PROJECT_VERSION` in `project.yml` are placeholders:
`scripts/testflight.sh` sets the same version and build number for TestFlight.

## TestFlight

```bash
scripts/testflight.sh              # archive and upload
scripts/testflight.sh --no-upload  # archive and export build/testflight/export/Coral.ipa only
```

Upload from main: the build number is main's first-parent commit count, and App Store Connect takes each number once.
It signs in with the Apple ID in Xcode (Settings → Accounts), or with an App Store Connect API key (`ASC_KEY_PATH`,
`ASC_KEY_ID`, `ASC_ISSUER_ID`).

With a key, each build also gets release notes ("What to Test" in TestFlight): the titles of the pull requests that
changed the app since the last build, and the list directly under "Changelog" in their descriptions, under Features and Bug fixes, without the `internal` ones
(`docs/pr-titles.md`). They say "the app" where a title says "iOS". To change a build's notes, run `scripts/testflight-notes.py set <build> <file>`.

The owner's Mac runs it after each iOS merge, from a Kiruna post-merge hook that is not
in this repo. With a key, nothing is uploaded when only tests, scripts or docs changed: `scripts/app-paths.txt` lists
what is built into the app. The version's last number and the notes use the same list, and so does the hook.

## API client

`Coral/API/Generated` is generated from the server's spec (`src/server/Coral.Api/openapi.json`) by
[swift-openapi-generator](https://github.com/apple/swift-openapi-generator), pinned in `openapi/Package.swift`.
Never edit it by hand: change the spec or the config, then regenerate.

```bash
cd src/clients/Coral.iOS
scripts/generate-client.sh                          # from the repo's openapi.json
SPEC=/path/to/openapi.json scripts/generate-client.sh   # from another spec, e.g. a backend branch
```

Only the operations listed under `filter.operations` in `openapi/openapi-generator-config.yaml` are generated: add
an endpoint's operationId there when the app needs it. SwiftPM's build folder and clones go to
`$TMPDIR/coral-openapi-<hash>`, outside the repo, so the script also runs in kiruna's sandbox. `OPENAPI_BUILD`
sets another folder.

## UI tests

`CoralUITests/` has one class per feature (`SignInUITests`, `SessionUITests`, `LibraryUITests`, `PlaybackUITests`, `QueueUITests`,
`MoreLikeThisUITests`, `UpNextUITests`, `DownloadsUITests`, `PlaylistsUITests`, `OfflineUITests`, `PlayOnUITests`, `SettingsUITests`,
and the screenshot runs `ShotsUITests` and `PageShotsUITests`). They share `CoralUITestCase` (the launch and sign-in) and
`UITestWaiting.swift` (the waits). The tests never sleep. `settle()` waits until no cover loads (the app's `UITestProbe`, on with
`CORAL_UITEST=1`) and the screen is still. Run one class with `-only-testing:CoralUITests/<Class>`. How to write
a test: `docs/ios-ui-tests.md`.

The simulator can't play sound when the Mac's output is unavailable (e.g. lid closed), so `CORAL_TEST_MPV_AO=null`
swaps mpv's output for a silent real-time one. There are two test servers. Pick by what you check.

### The test server with real music

Use it for screenshots, and to check how a change looks and behaves. kiruna starts it for iOS tasks on the Mac
(`$KIRUNA_SERVICE_CORAL_URL`, see `.kiruna/README.md`). It has no password: `POST /api/auth/local` signs in.
`scripts/test-server.sh` does that and prints the lines to copy:

```bash
scripts/test-server.sh                 # or: scripts/test-server.sh http://127.0.0.1:<port>
```

- Run the app signed in: the printed `kiruna-simctl --env CORAL_DEBUG_SERVER=… --env CORAL_DEBUG_TOKEN=… launch …`
  line (after installing a Debug build).
- Run the UI tests: add the printed `--test-env` options to `kiruna-xcodebuild test-without-building …`.

The token lasts one hour. Run the script again for a new one. Without a password, `signIn()` starts the app with the
token. The library differs per machine, so the tests take their album from it (`CoralUITests/TestLibrary.swift`)
unless `CORAL_TEST_ALBUM` names one. Tests that need exact content skip and say which variable they need:
`CORAL_TEST_MISSING_ALBUM` and `CORAL_TEST_MISSING_TRACK` (a track whose file is missing), `CORAL_TEST_RADIO_NONE`
(a track with no radio), `CORAL_TEST_DISCOGRAPHY_ARTIST`, `CORAL_TEST_PASSWORD`.

Outside kiruna, `xcodebuild` takes the same variables with a `TEST_RUNNER_` prefix:

```bash
TEST_RUNNER_CORAL_TEST_SERVER=http://127.0.0.1:<port> TEST_RUNNER_CORAL_TEST_DEBUG_TOKEN=... \
TEST_RUNNER_CORAL_TEST_MPV_AO=null TEST_RUNNER_CORAL_TEST_SHOTS=/tmp/shots \
xcodebuild -project Coral.xcodeproj -scheme Coral -destination 'platform=iOS Simulator,name=iPhone 18 Pro' test
```

### CI's server: `scripts/ci-server.sh`

Use it only to reproduce what CI's smoke tests do. `.github/workflows/ios.yml` runs it.
`scripts/ci-server.sh <work dir> <port> <password>` starts a server with generated tone albums (`CI Fixture Album` is
the test album), a test user with that password, a scanned library and finished sound analysis, so track radio works.
The radio tests' `CORAL_TEST_RADIO_TRACK` and `CORAL_TEST_RADIO_NONE` are in `<work dir>/fixture.env`. The first
start downloads the embedding model from cdn.nectarine.sh. Run the smoke tests with `CORAL_TEST_ALBUM=CI Fixture
Album`, the password and a token, as the workflow does.

## Play on and the lock screen

While another device plays (Play on), Coral plays silence on the phone (`Player/SilentSession.swift`) so iOS keeps it
the Now Playing app and keeps it running. The lock screen, Control Center, Dynamic Island, headphones and CarPlay then
show that device's track and send it commands. To try it on the simulator, play on another device signed in as the
same user (the web app on the test server, or a script on the playback hub), open Coral, and lock the simulator from a
UI test with `XCUIDevice.shared.perform(NSSelectorFromString("pressLockButton"))`. The simulator does not draw the
transport buttons, but they are springboard buttons ("Pause", "Next Track") that a UI test can tap. Battery and
background behaviour need a real iPhone.

## Notes from tasks

- CORAL_TEST_THEME for the iOS UI tests must be capitalised ("Light" or "Dark", the ThemeChoice raw values); "light" silently falls back to dark. A SwiftUI system Menu ignores .opacity on an item's label: only .disabled dims an item, and a disabled item takes no tap.
- To shoot a SwiftUI design on the iOS simulator, add a DEBUG launch argument that shows the preview view as the window's root (see `-design-track-details` in CoralApp.swift), then run `kiruna-simctl launch --terminate-running-process <sim> app.coral.ios <arg>`, wait about 3 s (python3 -c "import time; time.sleep(3)"), and run `kiruna-simctl io <sim> screenshot <file>`. A shot taken at once catches the launch fade and looks washed out. `kiruna-simctl io recordVideo` is not allowed, so show motion as still frames.
- The app's log lines (`Log.*`, subsystem `app.coral.ios`) from an iOS UI test run are not in kiruna-xcodebuild's log or the xcresult, and the simulator shuts down after the run. Boot it again with `kiruna-simctl boot $KIRUNA_SIMULATOR`, then read them with `kiruna-simctl spawn $KIRUNA_SIMULATOR log show --last 15m --style compact --predicate 'subsystem == "app.coral.ios"'`. Add `AND category == "hub"` (or player, downloads, auth, network, library, ui) for one area. `.info` and `.debug` lines are not kept: for those, run `kiruna-simctl spawn $KIRUNA_SIMULATOR log stream --level debug --predicate 'subsystem == "app.coral.ios"'` in the background during the run.
- iOS mpv with repeat one (loop-file inf) sends no file or playlist event when it loops: time-pos just drops from the end back to near 0. Coral.iOS spots a loop from that drop (PlayReport.loopedBack), and this was checked with real mpv on the simulator.
- To shoot the iOS simulator's lock screen from a UI test, call XCUIDevice.shared.perform(NSSelectorFromString("pressLockButton")) (twice: the first press can leave the old clock up) and take XCUIScreen.main.screenshot(). The simulator draws no Now Playing transport buttons and no Control Center media module, even for local playback, but the buttons exist for taps as springboard buttons "Pause" (id UIA.MediaControls.NowPlaying.CenterButton). Long-pressing the Dynamic Island at normalized (0.5, 0.035) on the home screen expands Now Playing.
- The iOS simulator is more lenient than an iPhone about Now Playing: it shows Coral's nowPlayingInfo with no playing audio session (only a mixable .ambient one) and keeps the app running in the background. Lock screen behaviour that depends on the audio session or on suspension must be checked on a device.
- Several CoralUITests (testPlayNextUndo, testMoreLikeThisTapPlaysInPlace) find Up next rows with the predicate "label BEGINSWITH '2, '", but QueueRow's label is the title alone, so those checks don't test what they say. Now playing's Up next rows have the accessibility id "upnext-row"; use it to find them.
- In Coral.iOS UI tests, XCTest's waitForExistence and predicate expectations make their first check only after about a second, even when the element is already there. Use the helpers in CoralUITests/CoralUITestCase.swift (appears(within:), disappears(within:), waitUntil, settle) which check every 0.1 s.
- kiruna-xcodebuild test shuts the task simulator down at the end, so a `kiruna-simctl spawn … log stream` started before it dies. Run `kiruna-simctl boot <sim>` first, then start the log stream in the background, then the tests: the simulator then stays up and the stream keeps reading.
- A Release build of Coral.iOS that still takes the debug sign-in (CORAL_DEBUG_SERVER/TOKEN) and `-autoplay-album`: `kiruna-xcodebuild … -configuration Release SWIFT_ACTIVE_COMPILATION_CONDITIONS=DEBUG build`, then install `Release-iphonesimulator/Coral.app` with kiruna-simctl. It keeps -O, so it serves for performance numbers.
- CI's iOS simulator (ui-smoke) has no sound device: AVAudioEngine's output format has sample rate 0 there, and connecting a node with it raises an Objective-C exception that crashes the test host. Code or tests that start an AVAudioEngine must check the output format first; the Mac's local simulator has an output, so this only shows in CI.
- To force a mid-track stall in Coral.iOS, point CORAL_DEBUG_SERVER at a local TCP proxy to the coral service (stream links are rebased onto the configured server, so audio goes through it). Throttle it just above the track's bitrate, then hold all bytes for about 15 s. mpv's 20 s network-timeout ends the track if the hold is longer.
