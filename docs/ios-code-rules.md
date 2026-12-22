# Coral iOS code rules

Rules for new and changed code in `src/clients/Coral.iOS`. The look of the app has its own rules in
`docs/design/ios/README.md`. Some older code breaks these rules and is being fixed by tasks. Do not copy it.

The app must stay cheap to run: it plays for hours in the background, on a library of about 30,000 tracks.

## Views

- `body` does constant work. No sorting, filtering, grouping or searching of a library list in `body`, and no file
  or folder access. Compute the list once when its input changes (in the model) and let `body` read it.
- A value that changes often (playback position, download progress) is read by a small view of its own, so only
  that view redraws. Rows get plain values such as `playing: Bool`.
- A value that changes many times a second reaches the main actor a few times a second at most. Throttle it where
  it is produced, off the main thread.
- Long lists use `LazyVStack`, `LazyVGrid` or `List`, with each item's own id.
- An animation that runs all the time stops when its view is covered or off screen. Draw once and let Core
  Animation move it; do not redraw a `Canvas` every frame.
- Colours come from `Theme` and `Accent`. A dynamic `UIColor` provider only picks between colours that are already
  computed.
- Text uses text styles so it follows Dynamic Type. Every control has an accessibility label.

## State

- Shared state lives in `@MainActor @Observable` models in `Coral/App` or `Coral/Player`. Views keep only their own
  UI state in `@State`.
- A new domain gets its own model. Do not add more to `AppModel` or `Player`.
- Models and their types do not live in `Coral/UI` files.

## Concurrency

- Nothing slow on the main thread: file reads and writes, encoding or decoding a store, image decoding, folder
  scans, `AVAudioSession.setActive`.
- Use Swift concurrency. A view starts work with `.task`, so it is cancelled with the view. Work that must outlive
  a view belongs to a model, which keeps the `Task` and can cancel it.
- After an `await`, check that the result is still wanted (cancellation, or the generation counter) before you
  write state.
- Every target builds in Swift 6 language mode. Do not add `@unchecked Sendable`, `nonisolated(unsafe)` or
  `MainActor.assumeIsolated` without a comment that says why it is safe, on its line or the line above
  (`scripts/lint.sh` checks it).
- A closure that a framework calls on its own queue (a completion handler, `MPMediaItemArtwork`'s request handler)
  must not be made on the main actor: Swift 6 stops the app when a main-actor closure runs off the main thread.
  Mark it `@Sendable` or make it in a `nonisolated` function.

## Storage

- App data goes in the app's SQLite database (task 382 adds it). Do not add JSON files or `UserDefaults` blobs.
- `UserDefaults` is for small settings only. Tokens go in the keychain.
- A change writes the rows it touches, off the main thread. Never rewrite a whole store for one change.
- A store change keeps what is on the user's phone: import the old data once, with a test.

## Network

- Every API call goes through `CoralAPI.run` and the generated client. Never edit `Coral/API/Generated`; change the
  spec or the config and run `scripts/generate-client.sh`.
- Other transfers use a session from `NetworkLimits`, so they have time limits.
- A transfer the user expects to finish with the app closed (a download) uses a background `URLSession`.
- Errors the user needs to know about are shown, as an `APIError`. Use `try?` only when a failure really changes
  nothing, and log it.

## Audio

- `Player` owns mpv, the audio session and the lock screen info. Other code goes through it.
- Every change to the track, pause, buffering or position updates the lock screen info.
- Coral keeps running in the background while it plays. Timers, polling and updates that only serve the screen stop
  when the app is not on screen.

## Logging

- Log with `Log.*` (`Coral/App/Log.swift`): `os.Logger` with subsystem `app.coral.ios` and one category per area
  (player, downloads, hub, auth, network, library, ui). Do not add `print` or `NSLog` (`scripts/lint.sh` checks it).
- Mark the values a log line needs off a device `privacy: .public`.
- Never log a token or a signed link (`PlayLog.strip` removes the signature).

## Tests

- Logic lives in plain types that unit tests can drive with fake data and no server.
- UI tests follow `docs/ios-ui-tests.md`: they never sleep, tap only what can be tapped (`tapWhenReady`,
  `tap(_:opens:)`), and start signed in through a token unless sign-in is what they test.
- UI tests are one file and class per feature, on `CoralUITestCase` (the launch and the shared helpers). A new
  feature's UI tests go in a file of their own.
- Test hooks (launch arguments, environment variables) are inside `#if DEBUG`.
- A performance change gives main-thread numbers before and after (`sample` or Time Profiler on the simulator,
  Release build).
- While building, run only the UI test classes the change touches, plus what `scripts/ci-smoke-tests.sh` picks.
  Run the full UI suite once, before the PR, only when the change touches the shared test helpers or app-wide
  state, or the task asks for it.

## Designs and files

- Show a design with a `#Preview` with fake data and a case in `CoralTests/Shots/ShotCases.swift`. Do not add new
  `-design-…` launch arguments.
- One screen per file. Split a file before it passes about 500 lines.
- Run `xcodegen generate` after adding a file.
- Before adding or updating a package: check its licence, and that a Release build works.

## Notes from tasks

- In Coral.iOS UI tests, appears(within:) returns as soon as an element exists (0.1 s polling), which can be while a sheet is still sliding in; a tap then lands at hit point {-1, -1} and is lost. Call settle() before tapping a button on a sheet that just opened (see confirmDownloadIfAsked in CoralUITestCase.swift).
- A background URLSession (iOS downloads) ignores timeoutIntervalForRequest: a request held 25 s passed a 10 s limit with no retry, so Coral's Downloads keeps the 90 s idle limit itself. It does keep httpMaximumConnectionsPerHost and starts tasks in about the order they were made.
- Coral.iOS Wash and dot grid shots are only pixel-stable with a fixed dot grid phase: wrap the view in `.environment(\.dotGridPhase, 0)` (see WashDesign.Board). ViewShots cases with playing bars or loading spinners (up-next-*, lighting-hidden-tab light) differ between two runs of the same build.
- For a Release-build Coral.iOS perf run with the DEBUG hooks, pass `-configuration Release SWIFT_ACTIVE_COMPILATION_CONDITIONS=DEBUG ENABLE_TESTABILITY=YES` to kiruna-xcodebuild test; without ENABLE_TESTABILITY the CoralTests target's @testable import fails the build.
- In Coral.iOS, `.debug` os.Logger lines from the app are not kept in the simulator's log store, so `log show` misses them. Run `kiruna-simctl spawn <sim> log stream --level debug --predicate 'subsystem == "app.coral.ios"'` in the background while the test runs. kiruna-simctl spawn only allows `log stream` and `log show`, so `log config` can't turn on persistence.
- Coral.xcodeproj is not tracked in git: after adding or removing a file under Coral.iOS (also a temporary test file), run `xcodegen generate`, or the next build fails with "Build input file cannot be found".
