# 389 · Coral.iOS: one logger, strict concurrency checking, a linter, and mpv shut down in tests

## Goal

- Every log line in the app goes through `os.Logger` (subsystem `app.coral.ios`), with one category per area.
- The app and its tests build with complete concurrency checking and no warnings, then in Swift 6 language mode.
- A small SwiftLint rule set checks the code rules in CI.
- `MPV` shuts down when its owner goes away, and `Player` removes its lock screen targets and observers. Unit tests
  leave no mpv instance or thread behind.

Nothing looks different and playback, downloads and Play on behave as before.

## What was found (main at ae9276be)

- **Logging.** About 50 `console(...)` calls (debug builds only, `NSLog` inside, `Coral/API/CoralAPI.swift:301`),
  12 `trace(...)` calls (debug only, track-change timing), 4 `NSLog` (`LiveDownloads.swift`,
  `CoralIntents/StopDownloadsIntent.swift`), 1 `print` (`Prefetch.swift:47`). 11 files already make their own
  `Logger` with categories `downloads`, `library`, `nowplaying`, `silence`, `play-on`, `dotgrid`.
  `Downloads.swift:411` from the task text was moved to `Logger` by task 388.
- **Concurrency.** A Debug build with `SWIFT_STRICT_CONCURRENCY=complete` (logs in the task's work folder):
  - App, widgets and intents: **66 warnings** in 22 files. 56 of them are one cause: `CoralAPI.run` is a
    nonisolated `async` function, so the closure the main actor passes to it is "sent" to another isolation. The
    rest: 3 `LiveDownloads` `Activity` values, `RemoteControl`'s static `VolumeTimer`, `StopDownloadsIntent.stop`,
    `Lighting.swift:26` (an actor-isolated default value), `TrackDetails.swift:219`, `Prefetch.swift:40`
    (implicit `self`), `Player.swift:915` (the task group in More like this), `SilentSession.swift:220`. Also 4
    plain warnings (3 unused `change` results in `Playlists.swift`, a `return` in `LibraryPages.swift:1188`).
  - `CoralTests`: 4 warnings. `CoralUITests`: about **2,900**, nearly all one cause: `XCUIElement` is
    main-actor isolated and `CoralUITestCase` is not.
  - Packages: MPVKit is a binary framework with a C module, and swift-openapi-runtime/urlsession support Swift 6.
    Packages build in their own language mode, so they do not block Swift 6 mode for our targets.
- **Unsafe escapes today**: `@unchecked Sendable` 4 (`Tokens`, `MPV`, `DownloadLink`, `DownloadSession`, plus
  `FakeTransport` in a test), `nonisolated(unsafe)` 3 (`Theme.swift:87`, `Images.swift:11`, `Images.swift:251`,
  plus one in `StalledServerUITests`), `MainActor.assumeIsolated` 11 (notification observers on `queue: .main`, a
  main run loop timer, a background task expiry handler).
- **mpv.** The event thread runs `{ [weak self] in self?.loop() }`, but `loop()` never returns, so it holds `self`
  for good. `MPV` has no `deinit`, never calls `mpv_terminate_destroy`, and its thread never ends. `Player` adds 6
  `MPRemoteCommandCenter` targets and 2 `NotificationCenter` observers and never removes them. Seven unit test files
  make a `Player()` (`PlayerQueueTests`, `PlayerNowPlayingTests`, `RadioTests`, `RecommendationsTests`,
  `PlayReportTests`, `RatingsTests`, `PositionThrottleTests`). XCTest keeps every test case object until the run
  ends, so a `player` property set in `setUp` also lives until the end.
- **Linters.** Neither SwiftLint nor swift-format is set up. swift-format ships with Xcode (Apache 2.0) but has no
  custom rules, so it cannot say "no `print`". SwiftLint (MIT) has regex rules and a pinned portable release.

## What changes

### 1. One logger: `Coral/App/Log.swift` (new)

```swift
import os
enum Log {
    static let player = Logger(subsystem: "app.coral.ios", category: "player")
    static let downloads = Logger(subsystem: "app.coral.ios", category: "downloads")
    static let hub = Logger(subsystem: "app.coral.ios", category: "hub")
    static let auth = Logger(subsystem: "app.coral.ios", category: "auth")
    static let network = Logger(subsystem: "app.coral.ios", category: "network")
    static let library = Logger(subsystem: "app.coral.ios", category: "library")
    static let ui = Logger(subsystem: "app.coral.ios", category: "ui")
}
```

- `library` is kept as a seventh category: `LibraryStore` already logs there, and the library, playlists, ratings
  and recommendations are none of the other six.
- The 11 own `Logger`s move to `Log.*`: `nowplaying` and `silence` → `player`, `play-on` → `hub`, `dotgrid` → `ui`.
  The comment in `DotGridUITests.swift` that names `category == "dotgrid"` is updated.
- Every `console`, `trace`, `NSLog` and `print` in `Coral/` and `CoralIntents/` is replaced. `console` and `trace`
  are deleted. Where each goes:
  - mpv, Player, Prefetch, PlayReport, Equalizer → `player`. Downloads, LiveDownloads, the Stop intent →
    `downloads`. PlaybackHub, RemoteControl → `hub`. Sign in, keychain → `auth`. `CoralAPI.appError`, server
    probe, network path → `network`. AppModel's library load, Playlists, Ratings, Recommendations, OfflineLibrary
    → `library`. Settings, album and search pages, Lighting, dot grid → `ui`.
  - `StopDownloadsIntent` is in the `CoralIntents` framework, which does not see the app's files. It makes its own
    `Logger(subsystem: "app.coral.ios", category: "downloads")`.
- Levels: failures `.error`, state changes (hub connected, library loaded, network path) `.info`, chatty lines
  (mpv's own messages, each hub command, prefetch, `trace`'s track-change timing) `.debug`. `.debug` is not kept
  in the log store, so release builds pay almost nothing for it.
- `trace` keeps its "ms since the last reset" number: a small `TrackTiming` (main actor, DEBUG only, in
  `Log.swift`) with `mark(_:reset:)` that writes `Log.player.debug("\(ms) ms \(s)")`.
- Privacy: titles, ids, counts and error text are `privacy: .public`, so they can be read off a device. No line
  interpolates a token, the hub URL (it carries the token) or a stream link; a link is logged only through
  `PlayLog.strip`. The review of the change checks each line for this.
- Log text stays the same. The prefixes go, since the category now says it. The lines that change are also
  reworded to follow the copy rule (no semicolons, no colon before an explanation):
  - `[Downloads] Stop: ending %d Live Activities` → `Stop ends %d Live Activities.`
  - `[Downloads] Stop: ended; %d left active` → `Stop ended. %d still active.`
  - `[Downloads] Live Activity: %@` → `Live Activity update failed. %@`
  - `[Downloads] Stop intent in %@, handler %@` → `Stop intent in %@, handler %@`
  - `[Prefetch] prefetched <id>` → `prefetched <id>`
  - `[Coral] TRACE  12.3 ms <s>` → `12.3 ms <s>`
- **`AuthLog` and `PlayLog` stay.** They keep the last 60 lines in `UserDefaults`, read off a phone with
  `devicectl … copy from`, for a session lost days ago. The unified log keeps `.info` lines for a short time only
  and needs a sysdiagnose from the user. Each `AuthLog.add` / `PlayLog.add` also writes the same line to
  `Log.auth` / `Log.player`, so the live log has them too.

### 2. Strict concurrency, then Swift 6

`project.yml`: `SWIFT_STRICT_CONCURRENCY: complete` first. When Debug and Release build with no warnings,
`SWIFT_VERSION: "6.0"` for all five targets. `SWIFT_STRICT_CONCURRENCY` is then dropped (Swift 6 implies it).

Fixes, by cause:
- **`CoralAPI.run`** (56 warnings): the two `run` overloads that take a non-`@Sendable` closure become
  `nonisolated(nonsending)`, so the closure stays on the caller's actor and is never sent. The generated client's
  own `async` functions are plain `nonisolated`, so the request and the JSON decoding still run off the main
  thread. A unit test checks that a `run` from the main actor decodes off it. `run(timeout:)` already takes a
  `@Sendable` closure and stays.
- **`CoralUITests`**: `CoralUITestCase` becomes `@MainActor`, so every test class on it is too.
  `StalledServerUITests`'s `nonisolated(unsafe) var waiting` becomes a `Mutex`, and so do its held connections, so
  its `SilentServer` is `Sendable` with no `@unchecked`.
- **`LiveDownloads`**: the `Activity` handles are passed as their ids, and the activity is looked up where it is
  used, or the update runs in a `Task` that owns the handle.
- **Statics**: `RemoteControl.real` and `StopDownloadsIntent.stop` become `@MainActor static`.
- **The rest** (Lighting, TrackDetails, Prefetch, More like this task group, SilentSession, the 4 test warnings):
  fixed one by one, without changing what runs where.
- **Unsafe escapes**:
  - `Tokens`: its `NSLock` becomes a `Synchronization.Mutex` (iOS 18), so it is `Sendable` with no `@unchecked`.
  - `MPV`: see 3. Its remaining `@unchecked` has a comment per field.
  - `DownloadLink`, `DownloadSession`, `FakeTransport`: keep `@unchecked` with their comment (they have one).
  - `Images.swift` `NSCache`s: drop `nonisolated(unsafe)` if the SDK marks `NSCache` `Sendable`, else a comment
    ("NSCache is thread-safe").
  - `Theme.swift:87` `searchCount`: reads an `Atomic<Int>`. `playingLight` is nonisolated, so a search can run off
    the main thread, and `@MainActor` would not fit it.
  - The 11 `MainActor.assumeIsolated`: each one gets the comment `// queue: .main (or a main run loop timer /
    UIKit's expiry handler), so this runs on the main thread.` where it lacks one. They stay, because a
    `Task { @MainActor in }` would run the handler later, and an interruption or route change must be handled
    before the next event.
- If a package stops Swift 6 mode (none is expected), the targets stay in Swift 5 mode with complete checking and
  the PR says which package and why.

### 3. MPV shuts down; Player cleans up

`Coral/Player/MPV.swift`:
- The event loop no longer holds `MPV`. It holds a small `Core` (the handle, `expected`, a `stopping`
  `Atomic<Bool>`) and a weak reference to `MPV` for `emit`.
- `MPV.deinit` sets `stopping` and calls `mpv_wakeup(handle)`. The loop sees `stopping` on the wakeup (or
  `MPV_EVENT_SHUTDOWN`), leaves, and calls `mpv_terminate_destroy(handle)` on the event thread itself. libmpv
  forbids destroying a handle while another thread waits on it, so only the thread that waits destroys it.
  After its loop it waits for `stop()` to signal that it made its last call on the handle (`mpv_wakeup`), then
  destroys it.
  The thread then ends.
- `emit` dispatches to the main queue with `[weak owner]`, so no event reaches a `Player` that is gone.
- DEBUG only: `MPV.alive` (an `Atomic<Int>`): +1 in `init`, −1 after `mpv_terminate_destroy`, for the tests.

`Coral/Player/Player.swift`:
- `setupRemoteCommands` keeps the 6 tokens `addTarget` returns. `observeSession` keeps its 2 observer tokens.
- An `isolated deinit` (Swift 6.2, runs on the main actor) removes the targets and the observers. The `MPV` goes
  with the `Player`, so its deinit runs from there.
- Nothing else in the app changes: the app's one `Player` lives as long as the app.

Tests:
- The 7 test files with a `Player()` set `player = nil` in `tearDown`, then wait (polling 10 ms, up to 2 s) until
  `MPV.alive` is back to its value before the test. The host app's own `Player` counts 1, so the check compares
  with the count from `setUp`.
- New `CoralTests/MPVShutdownTests.swift`: make a `Player`, drop it, check that a `weak` reference to it is nil,
  that `MPV.alive` goes back, and that no thread named `mpv-events` is left (`MPV.alive` covers the thread too:
  it is decremented as the thread's last step).

### 4. SwiftLint

- `src/clients/Coral.iOS/.swiftlint.yml`: `only_rules` with three custom regex rules, so no file is reformatted:
  - `no_print`: no `print(`, `debugPrint(`, `NSLog(`, `console(` or `trace(` in `Coral/`, `CoralIntents/`,
    `CoralWidgets/`, `Shared/`. Message: "Use os.Logger (Log.*)".
  - `no_sleep_in_ui_tests`: no `sleep(`, `usleep(`, `Thread.sleep` or `Task.sleep` in `CoralUITests/`.
    Message: "UI tests wait for a condition (waitUntil, appears)".
  - `unsafe_needs_comment`: `@unchecked Sendable`, `nonisolated(unsafe)` or `assumeIsolated` with no `//` on the
    same line or the line above. Message: "Say why this is safe".
  - `Coral/API/Generated` is excluded.
- `scripts/lint.sh`: runs `swiftlint lint --strict` in `src/clients/Coral.iOS`, with `$SWIFTLINT` or the
  `swiftlint` on `PATH`.
- `.github/workflows/ios.yml`: one new step in the `ui-smoke` job, before the build: download SwiftLint's
  `portable_swiftlint.zip` at a pinned version with a SHA-256 check (as XcodeGen is fetched), then
  `scripts/lint.sh`. It takes a few seconds and adds no job. The step runs in every ui-smoke job.
  `scripts/ci-smoke-tests.sh` is not changed: `.swiftlint.yml` and `scripts/lint.sh` fall under its "anything
  else" case, so a lint-only change runs the build and the unit tests and no UI smoke tests.
- Tests may keep `print` for their diagnostics (they show in the test log). See the open questions.
- No formatter: swift-format or SwiftLint's autocorrect would rewrite every file for no gain in this task.

### 5. Docs

- `docs/ios-code-rules.md`: Logging names `Log.*` and its categories. Concurrency says the targets are Swift 6
  mode. A line on `scripts/lint.sh`.
- `src/clients/Coral.iOS/README.md`: how to run the linter.

## Files

- New: `Coral/App/Log.swift`, `CoralTests/MPVShutdownTests.swift`, `.swiftlint.yml`, `scripts/lint.sh`.
- Changed: `project.yml`, `.github/workflows/ios.yml`, `Coral/Player/MPV.swift`,
  `Coral/Player/Player.swift`, `Coral/API/CoralAPI.swift`, every file with a `console`/`trace`/`NSLog`/`print` or a
  concurrency warning (about 30 in `Coral/`, `CoralIntents/`), `CoralUITests/CoralUITestCase.swift` and a few UI
  test files, the 7 unit test files with a `Player()`, `docs/ios-code-rules.md`, `README.md`.
- Not changed: `Coral/API/Generated`, `scripts/ci-smoke-tests.sh`, packages, any view's layout or copy.

## How it is tested

- **Builds**: Debug and Release `build-for-testing` with no warnings from our targets (grep the logs for
  `warning:` in `Coral.iOS/` paths). Each step (complete checking, then Swift 6) is a commit of its own.
- **Linter**: `scripts/lint.sh` passes on the branch. It fails on a scratch file with a `print`, a UI test `sleep`
  and an uncommented `nonisolated(unsafe)` (checked locally, not committed). CI's step runs it.
- **Unit tests**: all of `CoralTests`, including `MPVShutdownTests` and the leak checks in the 7 files.
- **Logging**: `kiruna-simctl spawn … log stream --level debug --predicate 'subsystem == "app.coral.ios"'` while the
  app plays a track, downloads an album and uses Play on: lines show under the new categories, and a grep of the
  stream for the access token and for `?sig`/`expires` finds nothing.
- **Behaviour**: the full UI suite (`-only-testing:CoralUITests`, about 30 min) against the coral service with
  `scripts/test-server.sh`, on main first and then on the branch. The same tests pass on both; any that fail on
  main are listed.
- **Nothing looks different**:
  - Simulator screenshots on main (`kiruna-main-checkout`) and on the branch against `$KIRUNA_SERVICE_CORAL_URL`
    with real music: Home, an album, Now playing, Downloads, Settings, Play on. Compared pixel for pixel (playing
    bars and spinners aside).
  - `ViewShots` (`CoralTests/Shots`) for the views whose files change (Settings, album and artist pages, search,
    playlists, Now playing, rating design), on main and on the branch, compared.
- **Performance**: not a performance change, so no profile. The `.debug` lines that release builds now carry are
  not kept and cost almost nothing.

## What changed while building

- **Swift 6 found one crash the build did not.** Swift 6 checks at run time that a main-actor closure runs on the
  main thread. `Player.updateNowPlaying` made `MPMediaItemArtwork`'s request handler on the main actor, and
  MediaPlayer calls it on its own queue: every unit test that shows a track crashed the app. The artwork is now made
  in a `nonisolated` function. The other closures that a framework calls on its own queue (the hub socket's send
  completions, the network path handler, the continued processing task's expiration handler) are marked
  `@Sendable`. `docs/ios-code-rules.md` has a rule for this.
- `NSCache` is not `Sendable` in the iOS 27 SDK, so the two `Images.swift` caches keep `nonisolated(unsafe)` with a
  comment.
- `Activity` (ActivityKit) is not `Sendable`: `LiveDownloads.swift` imports ActivityKit `@preconcurrency`, with a
  comment.
- `Equalizer` also removes its route observer when it goes. A failed track's 2.5 s skip task holds the `Player`
  weakly, so a `Player` that goes is not kept for 2.5 s.
- mpv's own log messages go through `PlayLog.redact`, which cuts the query string from any link in them.
- `TestHTTP` (in `TestLibrary.swift`) replaces three hand-made blocking requests in the UI tests.
- If mpv's core shuts down on its own, the event thread keeps the handle until the `MPV` goes, so a later command
  never reaches a freed handle.

## Results

- **Builds**: a clean Debug `build-for-testing` and a clean Release `build`, Swift 6 mode: 0 warnings. On main the
  same Debug build with complete checking had 66 app warnings and about 2,900 test warnings.
- **Lint**: `scripts/lint.sh` passes on the branch. On main the same rules find 69 problems. A scratch file with a
  `print`, an `NSLog`, an uncommented `@unchecked Sendable` and a UI test `sleep` fails it (exit 2).
- **Unit tests**: 301 passed, 1 skipped, including `MPVShutdownTests`, `CoralAPITests` and the leak check in the 5
  test files that keep a `Player`.
- **Logging**: a debug `log stream` while the app signed in, played, downloaded an album and browsed the library
  showed lines under `auth`, `downloads`, `hub`, `library`, `player` and `ui`. No access token and no signed link
  (`sig=`, `expires=`) in it.
- **Full UI suite** against the coral service (68 tests):
  - main: 35 passed, 12 failed, 21 skipped.
  - branch: 36 passed, 11 failed, 21 skipped.
  - The same tests fail on both: the 8 `ShotsUITests`/`PageShotsUITests` shots (their sign-in needs a password the
    coral service does not have), `StoredLibraryUITests` (no "Late night" playlist on this server) and the two
    background download tests (main: the notification permission sheet; branch: the album finished before the lock,
    because main's run had left the server's transcodes). `PlaybackUITests/testAutoplay` failed on main and passed
    on the branch.
- **Nothing looks different**: `ViewShots` (84 PNGs) on main twice and on the branch. Every shot that differs
  between main and the branch also differs between two runs of main (spinners, playing bars, the mini player's
  32 px at 1 step of colour). The UI suite's 130 real-music screenshots show the same layouts. Their differences
  come from server state (albums played by the earlier run) and the moment of the shot.

## Open questions

- Test code (`CoralTests`, `CoralUITests`) keeps `print` for its own diagnostics, and the `no_print` rule covers
  only the app's targets. Assumed fine; say if tests should log through `os.Logger` too.
- The seventh category `library`, and `nowplaying`/`silence`/`play-on`/`dotgrid` folded into the six. Assumed fine.
- `AuthLog` and `PlayLog` stay as they are, with each line also in the unified log.
