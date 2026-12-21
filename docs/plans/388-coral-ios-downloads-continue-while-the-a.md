# 388 · Coral.iOS: downloads continue while the app is in the background

## Goal

An album download started in the app finishes with Coral in the background and the screen locked. The files are
listed at the next launch, nothing is downloaded twice, and Stop in the Live Activity still works from the
background. While Coral is suspended, the Live Activity says its numbers are old.

Today the files come through `NetworkLimits.downloads`, a default `URLSession` (`Coral/API/CoralAPI.swift`), one
file at a time from the runner in `Downloads` (`Coral/Player/Downloads.swift`). Once iOS suspends Coral (no music
playing) the transfer stops. The Live Activity is fed by a 1 s loop in the app (`Coral/Player/LiveDownloads.swift`)
with `staleDate: nil`, so it keeps showing the last speed and time left as if live.

## What changes

### 1. A background session: `DownloadSession` (new, `Coral/Player/DownloadSession.swift`)

- One `URLSession` made with `URLSessionConfiguration.background(withIdentifier: "app.coral.ios.downloads")`:
  - `sessionSendsLaunchEvents = true`, `isDiscretionary = false`.
  - `timeoutIntervalForRequest = 90`: today's idle limit, kept for the server holding a request while it
    transcodes.
  - `timeoutIntervalForResource = 24 h`: the signed links last 24 h (`SignedUrlService`), so a task never outlives
    its link.
  - `httpMaximumConnectionsPerHost = 2` (see "How many at once").
- Each task's `taskDescription` holds `item id`, `track id` and `container`. The delegate can then place a file
  with no app state, also after a relaunch.
- The delegate (`URLSessionDownloadDelegate`) runs on the session's own serial queue, off the main thread:
  - `didFinishDownloadingTo`: on HTTP 200 it moves the file to `Downloads/<track>.<container>` and reads its size
    before it returns (iOS deletes the temporary file after). On any other status it deletes the temporary file
    and keeps only the code. The move is a static function, so unit tests can drive it.
  - `didWriteData`: bytes for the progress, through the existing `DownloadProgressThrottle`.
  - `didCompleteWithError`: the error (cancelled, network, timeout).
  - `urlSessionDidFinishEvents(forBackgroundURLSession:)`: "all events delivered".
- The delegate puts each event on an `AsyncStream` (buffered). `Downloads` reads it on the main actor. Events that
  come before `Downloads` exists (a background relaunch) wait in the stream. There are no locks: the stream has one
  reader.
- Behind a small protocol (`DownloadTransport`: list tasks, start, cancel, events), so tests use a fake session.

### 2. App delegate (new, `Coral/App/AppDelegate.swift`)

- `@UIApplicationDelegateAdaptor` in `CoralApp`. `application(_:handleEventsForBackgroundURLSession:completionHandler:)`
  keeps the completion handler and makes sure the session exists (same identifier).
- `Downloads` calls the handler on the main actor after the "all events delivered" event, once the rows of those
  files are written (`store.flush()`) and the Live Activity is updated. So iOS suspends Coral only after the files
  are recorded.

### 3. `Downloads` drives the session (`Coral/Player/Downloads.swift`)

- **Enqueue ahead.** iOS starts a task created while the app is in the background only when it chooses
  (discretionary: often on power and Wi-Fi). So while the app is active the runner creates a task for every missing
  file of the queue at once, oldest item first, up to 200 tasks. More are added as tasks finish. An artist with more
  than 200 files can wait in the background; it finishes when the app opens.
- **Picked up after a relaunch.** At launch, `ready()` waits for the store load **and** `getAllTasks`. Tasks that
  still run are mapped to their tracks (`inFlight`), and the runner skips them. A file that landed while Coral was
  closed comes as an event at launch and is recorded as one `download_file` row (task 382's `landed`). The launch
  folder check of task 382 also adds a file that is on disk without its row.
- **One quality per item:** unchanged. The item's job gives each entry its container and link.
- **Expired links (403, 404, 410):** as today, the item is planned again (`createJob`) and its new links replace the
  old ones. In the background, `createJob` runs in the wake time iOS gives; new tasks may then wait (discretionary).
- **Other HTTP codes:** the track is marked Failed, as today.
- An error answer counts only from the track's current task (started here or picked up at launch). When the links
  expire, both running tasks get a 403: the first plans the item again and replaces the other, whose late 403 (or
  any answer from a replaced task) changes nothing. A file from any task is kept; when a replaced task brings it,
  the track's current task is cancelled, so the file is not fetched twice.
- **Network errors:** the item goes to `failed` ("Waiting for the server"), as today, and `resume()` tries again when
  the app comes back.
- **The 90 s idle limit:** `timeoutIntervalForRequest = 90` on the session. If the background session retries in
  place of failing, the app also cancels a task with no byte for 90 s while it runs (see Open questions).
- **Stop and Cancel:** `stopQueue`, `remove`, `removeAll` and `cancelTransfer` cancel the item's tasks in the session
  (by track id from `taskDescription`). Stop in the Live Activity runs in the app in the background, as today. It
  waits for `ready()`, so the session's tasks are known.
- **Waiting for Wi-Fi:** each request sets `allowsExpensiveNetworkAccess` and `allowsConstrainedNetworkAccess` to
  the "Download on mobile data" setting. On mobile data the tasks wait in iOS and the app shows "Waiting for Wi-Fi"
  from its own check (`app.onMobile && !app.downloadOnMobile`), as today. While it waits, no task counts as downloading
  (`downloadingTracks` is empty), so the rows, the pill and the track marks look as today. When the setting changes, the tasks that
  have not finished are cancelled and created again with the new value.
- **Progress:** `downloadingTrack: String?` becomes `downloadingTracks`: the session's 2 oldest tasks (the ones it
  runs) and any task that gets bytes. The other queued tasks wait in the session and show no ring. `transfer` keeps
  the bytes per track in flight and one speed. `progress(i)` adds only its own tracks' bytes, and `isActive(i)` is "a track of i is in
  flight". The views read the same values, so nothing looks different.
- `NetworkLimits.downloads` is removed (nothing else uses it). `Downloads.download(_:to:…)` and `ObservationBox` go.
- `console` moves to `os.Logger` (`app.coral.ios`, category `downloads`) for the new code, as the code rules ask.

### How many at once: 2

- Today one transfer runs at a time. With a background session the app cannot start the next file when one ends
  (it may be suspended), so the files are queued ahead and the session runs some of them at once.
- `httpMaximumConnectionsPerHost = 2`:
  - The server transcodes a job's tracks in order, with as many workers as it has CPU threads. A request held for a
    track deep in that queue sends nothing and hits the 90 s idle limit. With 2 at once, both requests are for the
    next tracks, which are being transcoded or are ready.
  - While one request waits on a transcode, the other keeps the link busy, so an album is not slower than today.
  - The oldest item's tracks finish first, so the Live Activity's item and count move as today.
- Checked on the simulator first (a local test server, 7 tasks): the background session keeps the limit (never more
  than 2 requests at once) and starts the tasks in about the order they were made (the first two swapped). So the
  whole queue is handed over at once, as planned.

### 4. Live Activity: stale date and stale look (`LiveDownloads.swift`, `Shared/DownloadActivity.swift`, `CoralWidgets`)

- Each update sends `staleDate = now + 2 min` and the new `updated` time in the state.
- While the app runs (open, or playing music), the 1 s loop sends a change as today, and sends the same state again
  once a minute, so the activity never goes stale while Coral runs.
- While Coral is suspended there is no loop. The activity is updated **when the session wakes the app**: a file that
  finished, a failure or "all events delivered". iOS wakes Coral at most about once per finished file, and less often
  over time (iOS limits how often it wakes an app). With files of under 2 minutes the card mostly stays live; past 2
  minutes with no wake it turns stale.
- A wake sends the state even when the numbers are the same, so the stale date moves on. It does not wait for the
  1 s loop, which may still be asleep from the suspension: the events' completion handler is called after this update.
- A stale activity (past its stale date) is updated like a live one, and kept at a relaunch. Only an ended one is
  replaced.
- When the queue empties in the background, the activity ends, as today.
- At a launch, an activity from an earlier run is kept and updated when downloads go on (a relaunch for the session).
  It is ended only when the queue is empty: the first load wakes the 1 s loop, which ends it when nothing is queued.
  Today every earlier activity is ended at launch. A DEBUG demo (`-uitest-live-demo`, `-waiting`, `-stale`) stays as
  set and is not ended by that wake.
- **What the user sees when stale** (the design, below): the speed and time left go. The stats line reads "Updated
  14:32" and the right side the count "5 / 8". The bar and the Island ring turn grey. The Island ring keeps its down
  arrow (the pause glyph stays for waiting). The compact Island's percent turns dim.

## Design (new UI: the stale state)

Built on this branch and shown for approval:

- `ContentState.updated: Date?`, and `stats(stale:)`, `trailing(stale:)`, `spoken(stale:)`, `spokenShort(stale:)`
  (`Shared/DownloadActivity.swift`). `DownloadRing` gets `stale`.
- The widget passes `context.isStale` to the card, the expanded Island and the ring (`CoralWidgets.swift`).
- `#Preview("Downloading and stale")` in `CoralWidgets.swift`, with fake data.
- `-uitest-live-stale` (DEBUG) and `CORAL_TEST_LIVE_STALE=1` for `DownloadsUITests.testLiveActivityShots`: the demo
  activity sent 3 minutes ago, stale 4 s after it starts. Screenshots of the Lock Screen and both Islands are on the
  task.
- **Expanded Island, cover row (the user's change):** the cover, the title and artist line, and Stop are one row
  in the center region, so the titles sit centred on the cover. Before, the cover and Stop were in the leading and
  trailing regions and the titles in the center region, about 9pt below the cover's middle. Stop keeps its 36pt
  circle at the same place, with a 44pt target. The Island is a few points taller. This applies to every state
  (downloading, waiting, stale). `testLiveActivityStopInBackground` still passes.
- **Shot cases** (`CoralTests/Shots/ShotCases.swift`, as `docs/ios-code-rules.md` asks): the widget's views are
  compiled only into the CoralWidgets extension, and CoralTests runs inside the app, so today it can't draw them.
  The build moves `DownloadCard` (card, titles, stats, cover) and the expanded Island's cover row (a new
  `DownloadCard.IslandRow`: cover, titles, Stop) from `CoralWidgets.swift` to `Shared/DownloadActivity.swift`, which
  the app and the extension both compile. The `Button(intent:)` for Stop needs `CoralIntents`, which the app already
  links. Nothing about the look changes. Then four cases, on the Live Activity's dark tint:
  - `live-card` and `live-card-stale`: the Lock Screen card, downloading and stale.
  - `live-island-row` and `live-island-row-stale`: the expanded Island's cover row with its stats line, on black.
  The Island's outline, its region layout and the compact and minimal Islands are drawn only by SpringBoard, so
  those stay in `DownloadsUITests.testLiveActivityShots` (live, waiting, stale). The `#Preview` moves to Shared with
  the views.
- The Lock Screen card already centres its titles on the cover and is unchanged. Its downloading and waiting looks
  match before and after.

Copy (before → after):
- Stats line when stale: — → "Updated 14:32" (the phone's time format)
- Right side when stale: — → "5 / 8"
- VoiceOver, lock card and expanded Island: — → "Coral download of <title>, updated 14:32, 5 of 8 tracks downloaded"
- VoiceOver, compact and minimal Island: — → "Coral download, updated 14:32, 62 percent"

No other screen changes. The Downloads page, the pill and the rows look as today.

## Files

- `Coral/Player/DownloadSession.swift` (new): the background session, its delegate, the transport protocol.
- `Coral/App/AppDelegate.swift` (new): `handleEventsForBackgroundURLSession`.
- `Coral/App/CoralApp.swift`: the delegate adaptor; the stale demo flag (done).
- `Coral/Player/Downloads.swift`: the downloads' state and actions (under 500 lines, as the code rules ask).
- `Coral/Player/DownloadRunner.swift` (new, an extension of `Downloads`): the runner on the session, relaunch
  pick-up, cancel, the idle limit, event handling, replanning, progress per track.
- `Coral/Player/DownloadIndex.swift` (new, an extension of `Downloads`): what's on the phone and each download's
  counts (`LocalIndex`, `Summary`, `Counts`, `Progress`), moved out unchanged.
- `Coral/Player/LiveDownloads.swift`: stale date, `updated`, the resend each minute, keep an earlier activity.
- `Coral/API/CoralAPI.swift`: remove `NetworkLimits.downloads`.
- `Shared/DownloadActivity.swift`, `CoralWidgets/CoralWidgets.swift`: the stale look (done). `DownloadCard`, the
  Island row and their `#Preview`s move to `Shared/DownloadCard.swift` for the shot cases.
- `docs/design/ios/README.md`: the stale state and the expanded Island's centred cover row.
- `CoralTests/Shots/ShotCases.swift`: `live-card`, `live-card-stale`, `live-island-row`, `live-island-row-stale`.
- `Coral/UI/DownloadProgressViews.swift`: only if the design helpers need the new `Transfer` shape (no look change).
- `CoralTests/DownloadSessionTests.swift` (new), `CoralTests/DownloadStoreTests.swift`.
- `CoralUITests/DownloadsUITests.swift`: the stale shot (done), the background download test.
- `project.yml`: no change expected (no new background mode: a background `URLSession` needs none). Run
  `xcodegen generate` for the new files.

## Tests

Unit tests (CoralTests, with a fake `DownloadTransport` and a temporary folder and database):
- A relaunch with tasks still running: the runner starts none of them again.
- A file that finished while Coral was closed (an event before the load ends): one `download_file` row, the
  file in place, listed once loaded.
- "All events delivered" calls the completion handler after the rows are written.
- A 403 plans the item again and starts the new links; a 500 marks the track Failed.
- Stop and Cancel cancel the item's tasks only.
- The file move: 200 moves and sizes, other codes leave no file.
- Progress with 2 tracks in flight in 2 items: each item gets only its own bytes.
- Changing "Download on mobile data" makes the open tasks again with the new flags.
- A task with no byte for 90 s (fake clock) is cancelled and its item goes to `failed`; a task with bytes is kept.
- The Live Activity state: `staleDate` is 2 min after `updated`; the same state is sent again after a minute.

UI tests and checks against `$KIRUNA_SERVICE_CORAL_URL` (`scripts/test-server.sh`, real music):
- `DownloadsUITests.testAlbumFinishesInTheBackground`: start an album download, Home, lock the screen; the card's
  coral bar shows, then goes when the last file lands; Coral opens with the album on the phone.
- `DownloadsUITests.testAlbumFinishesAfterCoralIsClosed`: the same, then XCTest closes Coral; iOS relaunches it for
  the session, which ends the card; the next launch lists the album. Each file was fetched once (the app's log:
  "started N downloads" and "saved").
- Both take `CORAL_TEST_ALBUM` and `CORAL_TEST_QUALITY=aac` (a lossless album the server has not transcoded yet).
- `testLiveActivityStopInBackground` and `testLiveActivityShots` (live, waiting, stale) still pass.
- The smoke tests `scripts/ci-smoke-tests.sh` picks (`testDownloadAlbum`, `testDownloadedOnlyFilter`).
- Before and after simulator screenshots of the Downloads page and the pill during a real download, to show nothing
  looks different. The `downloads-page` and `download-progress*` shot cases before and after.
- A manual check on the simulator: `kiruna-simctl` terminate after enqueueing, so iOS relaunches Coral for the
  session (`handleEventsForBackgroundURLSession`), and the files are listed after the next launch.

## What the build found

- **The connection limit and order** hold in a background session (see "How many at once").
- **The 90 s idle limit:** a background session does not apply `timeoutIntervalForRequest`. A request the test server
  held for 25 s passed a 10 s limit, with no retry. So the default from the plan is built: while Coral runs, a 5 s
  check cancels the tasks when no byte came for 90 s, and their items wait ("Waiting for the server") until
  `resume()`. The check is for the whole session, since queued tasks have no bytes either: a held request next to one
  that downloads is caught only when the other one ends. The count starts again when Coral comes back from a suspension
  (the 5 s sleep took over 15 s: the session ran without Coral) and while the app waits for Wi-Fi (iOS holds the
  tasks on mobile data with "Download on mobile data" off), so neither cancels healthy transfers. While Coral is suspended, iOS's limit applies (24 h).
- **The simulator keeps Coral awake after Home.** With the screen locked, Coral ran 45 s and more in the background
  (CFNetwork, Live Activity and background-task assertions), so a UI test cannot wait for the suspension. The
  closed-app test covers a download with Coral not running.
- **Relaunch, checked with the coral service:** an album download (AAC, so the server transcodes) started, the Lock
  Screen showed the card, then XCTest closed Coral. iOS launched Coral again in the background for the session. That
  process recorded the 3 files that were left and ended the Live Activity. The next launch started nothing and
  listed the album.
- **iOS can send a finished file's event again** to the next process when the one before was closed while it handled
  it. The file is not downloaded again (no request): recording it again changes nothing (`INSERT OR REPLACE`, and
  `bytesOnDisk` adds only the difference). A file on disk without its row is added by the store's launch check.
- **The coral service keeps its transcodes.** An album downloaded in AAC once comes back in seconds, before the screen
  locks. The background UI tests need an album the server has not transcoded yet.

## Open questions

- Answered: the background session keeps `httpMaximumConnectionsPerHost` and about the order of tasks.
- Answered: a background session does not fail a held request (checked with a local server that holds it). So,
  as planned: the app keeps the 90 s limit itself while it
  runs. Each task in flight records when its last byte came (from `didWriteData`, or the start). The 1 s loop
  cancels a task with no byte for 90 s and handles it as a network error today: the item goes to `failed`
  ("Waiting for the server") and `resume()` tries again later. While Coral is suspended no app code runs, so there
  the limit is iOS's (a retry, up to the 24 h resource limit). At the next wake or launch the app checks the tasks
  again and cancels any past 90 s. The PR says this limit in the background. A unit test covers the cancel with a
  fake clock and the fake session.
- The simulator cannot show the effect of iOS's limit on how often it wakes an app. The "Updated" state is checked
  with the demo; the wake updates with a terminated app on the simulator.
- A user who force-quits Coral from the app switcher cancels its background tasks (iOS does this). They start again
  at the next launch, from the start of each file. This is iOS behaviour and is not changed here.
