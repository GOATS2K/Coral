# 375: Coral.iOS, throttle download progress

## Goal

While a download runs, progress reaches the main actor a few times a second at most (4 a second), plus once when
a file finishes. The main thread stays mostly idle during a large playlist download. Measured before and after on
the simulator with the same playlist, Release build.

## What happens now

- `Downloads.download(_:to:onStart:onBytes:)` (`Coral/Player/Downloads.swift:418`) observes the task's
  `countOfBytesReceived` with KVO and calls `onBytes` for every network chunk.
- `fetch` (`Downloads.swift:357`) turns each call into a new `Task { @MainActor in … }` that writes
  `written[track]` and then `speed`. That is up to two observed changes per chunk, hundreds a second on Wi-Fi.
- Every view that reads them redraws on each change: `DownloadPill` (the header of every library tab, through
  `HubView`), `DownloadCircle` on album, artist and playlist pages, `TrackDownloadMark` rows, and the Downloads
  page's downloading rows. `DownloadPill.body` alone took ~2 s of main-thread time in 30 s on main.
- `LiveDownloads` already polls once a second and rounds the speed, so it needs no change.

## What changes

1. **A throttle where the bytes come in, off the main thread.** A new plain type `DownloadProgressThrottle` in
   `Coral/Player/DownloadProgress.swift`. The KVO callback feeds it each byte count. It passes a value on only
   when 0.25 s have gone by since the last one it passed (and the count changed). It also works out the speed
   there (bytes since the start of the file / seconds, once past 0.5 s, as now). The clock is passed in, so unit
   tests drive it with fake times. Its state sits in a `Mutex` (Synchronization, iOS 18+; the app targets 26.1):
   KVO can call from URLSession's queues, and the code there is synchronous, so no lock is held across an `await`.
2. **One observed value per tick.** `written: [String: Int64]` and `speed: Double` become one
   `private(set) var transfer: Transfer?` (`track`, `bytes`, `speed`). One tick is one write and one invalidation,
   where it was two. `fetch` sets it to `Transfer(track, 0, 0)` at the start (the server can hold the request
   while it transcodes) and to `nil` when the file lands, fails or is cancelled. A file landing still bumps
   `onDisk` once, so the finished state shows at once.
3. **One main-actor hop per tick.** `onBytes` gets the throttled value and `fetch` hops to the main actor with
   it. Ticks that arrive after the file was stopped are dropped, as now (check the track still matches).
4. **Readers follow the rename.** `progress(_:)`, `DownloadPill`, `DownloadCircle` (through `progress`),
   `TrackDownloadMark`, the Downloads page rows and `LiveDownloads.state()` read `transfer` in place of
   `written` / `speed`. What they draw stays the same.
5. **Previews.** A `#Preview` for `DownloadPill` and the Downloads page's downloading row, with fake data:
   downloading at a speed, waiting for the server (0 bytes, no speed), and the last track of an item. Same cases
   in `CoralTests/Shots/ShotCases.swift`. For that, `Downloads` gets a `#if DEBUG` way to set `items` and
   `transfer` from fake data (no files, no server).

No copy changes: every line on screen stays as it is.

## Files

- `Coral/Player/Downloads.swift`: `transfer`, `fetch`, `download(_:to:…)`, `progress(_:)`, a DEBUG fake-state hook.
- `Coral/Player/DownloadProgress.swift` (new): `Transfer`, `DownloadProgressThrottle`. Then `xcodegen generate`.
- `Coral/Player/LiveDownloads.swift`: reads `transfer`.
- `Coral/UI/DownloadsView.swift`: readers of `written` / `speed`; `#Preview`s.
- `CoralTests/DownloadProgressTests.swift` (new), `CoralTests/Shots/ShotCases.swift`.

## How I test it

- **Unit tests** (`DownloadProgressTests`, fake clock): the first count passes; counts within 0.25 s are dropped;
  the next one after 0.25 s passes; 1,000 chunks over 2 s give at most 9 values; speed is 0 before 0.5 s and
  bytes/seconds after. Run with the existing CoralTests scheme.
- **Main-thread numbers, before and after.** Release build on this task's simulator, signed in to the coral
  service with `scripts/test-server.sh`. On the service, make one playlist of the same tracks for both runs
  (large files, quality Original), so the download lasts well over 30 s. Before: `kiruna-main-checkout`, build
  and run main. After: this branch. In both, start the playlist download, then `sample <pid> 30` on the app.
  Report: share of main-thread samples outside the run loop wait (busy %), samples in `DownloadPill.body`, and
  main-actor progress updates per second. That rate is counted in the Release build itself: each main-actor
  progress write emits an `os_signpost` event (`OSSignposter`, subsystem `app.coral.ios`, category `downloads`),
  which costs next to nothing when no one records it and stays in the app. I read the rate with
  `xctrace record --template Logging` or from the signpost count over the same 30 s; if the trace can't reach
  the app, I count the signposts with `log show`. Main has no signpost, so for the before number I add the same
  signpost to main's two writes (`written`, `speed`) in the `kiruna-main-checkout` copy only, never committed. Any
  log line in the new code uses `os.Logger`, never `NSLog`, `print` or `console`.
- **Screenshots:** the previews / shot cases, light and dark; and the simulator against the coral service with
  real music: a library tab with the pill, the playlist page's circle, and Settings › Downloads while it runs.
- Existing CoralTests and the download UI smoke test (`testDownloadAlbum`) still pass.

## Open questions

- `sample` from this task's sandbox may not see the simulator's app process (the app is started by
  `kiruna-simctl`, outside the sandbox). If it can't, I'll try `xctrace` the same way; if both fail, I'll report
  the update rate from a Release-build `os.Logger` line (one line every 10 s with the count of progress writes,
  read with `log show` on the simulator), and say that `sample` was blocked.
- 0.25 s (4 a second) is my pick for "a few times a second". The ring and speed still look live at that rate.
- The code rules also ask for a background `URLSession` for downloads and `os.Logger` in place of `NSLog`. Both
  are left for their own tasks; this one only changes how often progress reaches the screen.
