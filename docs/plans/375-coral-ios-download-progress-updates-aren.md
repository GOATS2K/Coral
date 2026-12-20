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
2. **Two observed values: the track once per file, the bytes per tick.** `written: [String: Int64]` and
   `speed: Double` are replaced by:
   - `private(set) var downloadingTrack: String?`: the track downloading now. `fetch` sets it at the start (the
     server can hold the request while it transcodes) and clears it when the file lands, fails or is cancelled.
     It changes once per file.
   - `private(set) var transfer: Transfer?` (`bytes`, `speed`): written once per tick, in one step. Only the
     views below read it.
   A file landing still bumps `onDisk` once, so the finished state shows at once.
3. **One main-actor hop per tick.** `onBytes` gets the throttled value and `fetch` hops to the main actor with
   it. Ticks that arrive after the file was stopped are dropped, as now (check `downloadingTrack` still matches).
4. **Only three views read bytes and speed.** `DownloadPill`, `DownloadCircle` and the progress text of the
   Downloads page (its ring, the "n / m downloaded • speed" line, the time left and the bar) read `transfer`.
   Everything else reads values that change at most once per file:
   - `progress(_:)` keeps the byte fraction, for those three views. A new `counts(_:)` gives done, total,
     preparing and failed without bytes. `complete`, `downloading`, `done`, `queue`, the album menu
     (`LibraryPages.swift:206`) and the playlist list (`PlaylistViews.swift:115`) use it, so they no longer
     redraw per tick.
   - The Downloads page's downloading row gets plain values (title, status line, `active: Bool`). Its ring, text
     and bar move into a small view of their own, `DownloadingProgress`, so only that view redraws per tick.
   - Track rows get a plain `downloading: Bool`: the list reads `downloadingTrack` and passes
     `downloadingTrack == track.id` to `TrackDownloadMark` (`CollectionPages.swift:72`,
     `PlaylistViews.swift:565`, `LibraryPages.swift:340`).
   - `LiveDownloads.state()` reads `downloadingTrack` and `transfer` from its own once-a-second loop, as now.
   What they draw stays the same.
5. **Previews.** A `#Preview` for `DownloadPill` and the Downloads page's downloading row, with fake data:
   downloading at a speed, waiting for the server (0 bytes, no speed), and the last track of an item. Same cases
   in `CoralTests/Shots/ShotCases.swift`. For that, `Downloads` gets a `#if DEBUG` way to set `items`,
   `downloadingTrack` and `transfer` from fake data (no files, no server).

No copy changes: every line on screen stays as it is.

## Files

- `Coral/Player/Downloads.swift`: `downloadingTrack`, `transfer`, `fetch`, `download(_:to:…)`, `progress(_:)`,
  `counts(_:)`, a DEBUG fake-state hook.
- `Coral/Player/DownloadProgress.swift` (new): `Transfer`, `DownloadProgressThrottle`. Then `xcodegen generate`.
- `Coral/Player/LiveDownloads.swift`: reads `downloadingTrack` and `transfer`.
- `Coral/UI/DownloadsView.swift`: `DownloadPill`, `DownloadCircle`, `TrackDownloadMark(downloading:)`, the
  downloading row and the new `DownloadingProgress`; `#Preview`s.
- `Coral/UI/LibraryPages.swift`, `Coral/UI/PlaylistViews.swift`, `Coral/UI/CollectionPages.swift`: `counts(_:)` and
  the plain `downloading` value for track rows.
- `CoralTests/DownloadProgressTests.swift` (new), `CoralTests/Shots/ShotCases.swift`.

## How I test it

- **Unit tests** (`DownloadProgressTests`, fake clock): the first count passes; counts within 0.25 s are dropped;
  the next one after 0.25 s passes; 1,000 chunks over 2 s give at most 9 values; speed is 0 before 0.5 s and
  bytes/seconds after; `counts(_:)` gives the same done, total, preparing and failed as `progress(_:)`. Run with the existing CoralTests scheme.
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
