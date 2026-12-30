# Writing iOS UI tests

Rules for `src/clients/Coral.iOS/CoralUITests`. Every rule below comes from a CI failure or a slow run. CI runs
on one Mac, so a flaky or slow test holds up every pull request in the queue.

## Start

- Put each feature in its own file and class, on `CoralUITestCase`.
- A test starts signed in through a token (`setUp`, `TestLibrary.sessionToken`). Call `signIn()` to wait for the
  hub. Typing a password costs about 10 s and brings up iOS's "Save Password?" sheet. That sheet runs outside the
  app, so a test can't dismiss it, and nothing can be tapped while it's up.
- Only a class that tests signing in overrides `startsOnSignIn` to `true`.
- A class that needs the user's name on screen or a refresh token starts in a password session made through the API:
  `override func prepareLaunch() { startInPasswordSession() }`. Nothing is typed.
- Get a token from `TestLibrary.sessionToken`, never from `CORAL_TEST_DEBUG_TOKEN` directly. All tests share one
  session, so the server sees one device. With two, a test that starts soon after another test's music was cut off shows
  the "went offline" card, which covers buttons, and the other device's mini player.
- Don't relaunch the app to get a session or a fresh state: `setUp` already launched it reset and signed in. A
  relaunch costs about 6 s. Relaunch only for what the test checks, such as a cold start. For a class whose tests
  all start a special way (offline, a password session), override `prepareLaunch()`: it changes the launch before
  `setUp` launches the app.
- Get test data from `TestLibrary`, or from the CI library in `scripts/ci-server.sh`. A test that needs content the
  library may not have calls `TestLibrary.requireAlbums` and skips.

## Wait

- Never sleep. Never wait a fixed time. Wait for the element or the condition you need next: `appears(within:)`,
  `disappears(within:)` and `waitUntil` (`UITestWaiting.swift`).
- `appears` means the element exists, not that it can be tapped. An element can exist while it slides in, sits off
  screen, or lies under a sheet.
- Before a screenshot, call `settle()`. Nothing else needs it.
- A timeout is a limit, not a pause: a passing test never reaches it. Make it generous (10–20 s). CI's runner can be
  2× slower than your Mac.
- Never wait for something that may not come, such as `if x.appears(within: 2) { … }` for a button that shows only
  offline. Every run that doesn't need it pays the whole timeout (`openTrackMenu` paid 2 s per call). Wait for
  whichever of the two outcomes comes first: `waitForEither(a, b, timeout:)`.

- In UI tests a notice (the toast, the queue notice, the Play on banner) stays until it is tapped or the next one comes
  (`CORAL_UITEST_NOTICES=stay`, set by `CoralUITestCase`), so a slow Mac can't miss it. Wait for it with `appears`, never
  for it to go by itself. Close it with `closeNotice` before a step it could cover, or before you check for another
  notice with the same text.
- A test that needs a download to be still running starts Coral through `HeldDownloads`: it holds the files until the test
  lets them go (`BackgroundDownloadsUITests`). Never count on a slow album: the server keeps its transcodes, and a
  small album is done in a second.

## Tap

- Never call `.tap()` on an element you only waited for with `appears`. Use one of these:
  - `tapWhenReady(element, "what")`: waits until the element can be tapped (exists and `isHittable`), dismisses
    the swipe typing tip, then taps once.
  - `tap(element, opens: target, "what")` or `tap(element, until: { … }, "what")`: for a tap that opens something
    (a page, a sheet, a menu). It taps again if nothing came after 3 s.
  - `tapButton("label")`: the first matching button that can be tapped (tab bar items, buttons that exist twice).
- Retry a tap (`tap(_:until:)`) only when a second tap is harmless. Never retry a toggle (Play, Like, Downloaded
  only) or an action (Delete, Add, Download, Save). If the first tap is only slow, a second one repeats or undoes
  it. Use `tapWhenReady`, then wait for the result.
- Tap by identifier or exact label, never by coordinate. The only exceptions are system UI without
  accessibility, such as a list row's swipe action. Say why in a comment.

## Check

- Say what failed in every assertion: `XCTAssertTrue(x.appears(within: 10), "no quality sheet after the download circle")`.
  The message is often all that CI shows.
- When an element never comes, the helpers save a screenshot and print the accessibility tree. Do the same in
  your own loops (`shot(...)`, `print(app.debugDescription)`), or a CI failure can't be read.
- Check the outcome on screen, not an internal value. Use the server's API only for what the screen can't show,
  such as a saved rating.

## Keep it fast

- Each step costs about 1 s on CI: a query, a tap, and XCUITest's wait for the app to go idle. Use fewer steps, not
  shorter waits.
- Every `exists`, `isHittable` and `allElementsBoundByIndex` element is its own query (0.05–0.2 s). To read many
  elements, take one snapshot: `buttonLabels()` reads a menu's labels in one query, where
  `allElementsBoundByIndex.map(\.label)` took 29.
- Look for interruptions (the swipe typing tip) only when the element you want isn't ready. The helpers do this.
  Looking before every tap cost 2.5 s per test.
- Don't repeat setup that another test already covers through the UI. Get the state from the API or a launch
  argument (`#if DEBUG` in the app).
- UIKit animations are off in UI tests (`CORAL_UITEST_ANIMATIONS=off`). Set `CORAL_TEST_ANIMATIONS=1` to watch a
  run with them on.
- A new smoke test (`SMOKE_TESTS` in `.github/workflows/ios.yml`) runs on every pull request. Add one only for a
  flow that, if it broke, would block using the app. Keep it under a minute on your Mac.

## Profile a slow test

The test log has a timestamp on every XCUITest step (`t = 12.34s Tap …`). Put the test's part of the log in order and
look for:
- long gaps between two top-level steps: a fixed wait, or a loop of queries;
- runs of the same `Checking existence of …` line: a wait that polls for something that doesn't come;
- `Launch` or `Terminate` more than once: a relaunch;
- `Find the … (Element at index N)` many times: `allElementsBoundByIndex`.

Count queries, taps and launches as well as seconds: they don't depend on how busy the Mac is.

## Before the pull request

- Run the classes you changed against the CI library (`scripts/ci-server.sh`, port 5047 or another free one, never
  5031 or 5036), on a fresh simulator from `scripts/ci-simulator.sh`. Run each new or changed test three times. One
  pass doesn't show that a test isn't flaky.
- If you change `CoralUITestCase.swift`, `UITestWaiting.swift` or `TestLibrary.swift`, run the whole UI suite once.
- Local runs share the Mac with the CI VM and slow it down. Keep them few.
- Push once, when it all passes. Each push starts a CI run of about 13 minutes, plus the wait in the queue.

## Notes from tasks

- In Coral.iOS UI tests against the coral service (no password), a class with `startsOnSignIn` true (SignInUITests) fails at sign-in. The screenshot classes start signed in through CORAL_TEST_DEBUG_TOKEN there. A sort-menu option's button label is best matched with `label CONTAINS`, and the Artists sort button is not hittable after a rail jump scrolls the header away.
- Coral.iOS defaults to the Dark theme (AppModel.theme), whatever the simulator's appearance. For light screenshots in a UI test, launch with `-theme Light` (DotGridUITests and NavigationPerfUITests read CORAL_TEST_THEME). `kiruna-simctl ui ... appearance light` alone does nothing to the app.
- To reproduce iOS CI's smoke tests on the Mac, build Coral.Api to a scratch folder (dotnet build src/server/Coral.Api -p:SkipFrontendBuild=true -p:SkipSwaggerGen=true -o <work>/api) and run CORAL_API_DLL=<work>/api/Coral.Api.dll scripts/ci-server.sh <work>/ci-srv <task port> <password> with cdn.nectarine.sh allowed (the analysis model download). Then sign in with POST /api/auth/login (user tester) and pass the token as CORAL_TEST_DEBUG_TOKEN with CORAL_TEST_RADIO_TRACK=First Tone and CORAL_TEST_RADIO_NONE=Short Tone. It takes about a minute to be ready.
