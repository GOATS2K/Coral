# 384 Coral.iOS: playback position reaches the main thread a few times a second, and the lock screen follows buffering

## Goal

Coral plays for hours in the background, so playback must be cheap and the lock screen must stay right.

1. mpv's `time-pos` goes to the main queue for every change (`MPV.swift`, `emit`), in the foreground and the
   background. `Player.handle(.timePos)` only throttles it after it is on the main thread.
2. `MiniPlayer.body` reads `player.position` in `progress(failed:)`, so the whole tab bar accessory (cover, titles,
   buttons) is evaluated again 4 times a second on every tab.
3. `updateNowPlaying` sets the rate to 0 while `buffering`, but nothing calls it when buffering ends (`.buffering`,
   `.fileLoaded`), when `paused` is set right after `loadfile`, or when `waiting` ends. After a stall or a slow load
   the lock screen and Control Center can stand still or drift. Each call also builds a new `MPMediaItemArtwork`.

Nothing may look different. No copy changes.

## What changes

### 1. Throttle `time-pos` on the mpv event thread

- New pure type `PositionThrottle` (`Coral/Player/PositionThrottle.swift`), a value the mpv event thread owns
  alone (no lock, no shared state):
  - `mutating func position(_ t: Double) -> Double?`: the value to send, or nil to hold it back. It sends when the
    value is at least 0.25 s from the last one sent, or goes backwards, or is the first after a reset.
  - **Waiting:** after a reset it sends every value until one is more than 0.05 s past both the first value after
    the reset and the start `Player` waits from (`waitingFrom`: the seek target or the load start). This is the
    same rule as `Player` (`t > waitingFrom + 0.05`), so the first real movement after a load or seek reaches
    `Player` at once, also when mpv's first value is below the target (an earlier keyframe). Then the 0.25 s rule
    applies.
  - `mutating func reset(from start: Double?, newFile: Bool)`: on `MPV_EVENT_START_FILE` (`newFile`: a start left
    from the file before goes), and on `MPV_EVENT_FILE_LOADED`, `MPV_EVENT_SEEK` and `MPV_EVENT_PLAYBACK_RESTART`
    (a start given earlier in the same wait stays). These come from mpv on the event thread.
  - One wait sends at most 100 values (`waitLimit`, about 6 s of mpv's reports). A start the position never passes
    (a seek to the end, a loop back to 0 under Repeat One) then can't keep sending every value to the main thread.
  - **The start:** `Player` gives it to `MPV` before each `loadfile` and `seek` command (`mpv.expect(from:)`). `MPV`
    keeps it in one `Synchronization.Atomic<UInt64>` (the Double's bits), written by `Player` before the command and
    read by the event thread at the reset. No lock. The reset takes the start and clears it, so an old seek target
    never holds the throttle open.
  - `mutating func flush() -> Double?`: the last value held back, if any. `MPV.loop` sends it before a `pause`
    change and before `paused-for-cache` turns on, so the position is exact where playback stands still (the lock
    screen elapsed time after a pause or a stall).
  - A `nil` time-pos (no file) is sent as 0, as today, and resets the throttle.
- `MPV.loop` runs each `time-pos` through the throttle before `emit`. Other events are unchanged.
- `Player.handle(.timePos)` keeps its `abs(t - position) >= 0.25` check only while `waiting`, so a late value
  from the track before or a keyframe just before a seek target leaves the seek bar where it is, as today.
  Otherwise it sets `position = t`, so a flushed value lands exactly. `heard(t)` gets 0.25 s steps, which
  `ListenedClock` already handles (`maxStep` is 5 s; the tests feed 0.25 s steps).
- `MPV.loop` also resets the throttle when mpv reports a resume (`pause` false), so the first movement after a
  resume goes out at once. This reset takes no start: only the load, seek and restart events take Player's start,
  since a resume can come before the `START_FILE` of the load it belongs to.
- Applies in the foreground too. The seek bar already moved in 0.25 s steps, so nothing looks different.

### 2. Mini player's progress line in its own view

- Move `MiniPlayer` out of `NowPlayingView.swift` (1,400 lines) into `Coral/UI/MiniPlayer.swift`, with its
  progress line as a private `MiniProgress` view (`failed: Bool`) that reads `player.position`, `duration` and
  `buffering`. Same layout, colours, sweep, and accessibility label and value ("Track progress", "N percent").
- `MiniPlayer.body` then reads only `current`, `error`, `canSkipError`, `buffering`, `paused` and the Play on
  device, so it runs on track, pause, buffering and error changes only.
- Add `#Preview`s and `ShotCases` cases for the mini player with fake data: playing, paused, loading, can't play
  (`MiniPlayerDesign`, in a tab bar with the app's tabs). `ChromeTint` (CoralApp.swift) loses `private` so the
  design board tints its tab bar as the app does.

### 3. Lock screen info follows every state change

- `NowPlayingInfo.make` gets `waiting`: the rate is 0 while paused, buffering or waiting (the audio has not
  started yet), 1 otherwise. Elapsed is `position`.
- `Player` calls `updateNowPlaying()` when `index`, `paused`, `buffering` or `waiting` changes (in `didSet`, not
  while `mirroring`; `mirror` already calls it once at the end). This covers buffering ending, `.fileLoaded`,
  `paused` set after `loadfile`, and `waiting` ending with the first real position.
- `updateNowPlaying()` keeps the last info it wrote and skips the write when the info and the cover are the same.
  The `.pause` handler no longer writes on its own (the `paused` `didSet` does), so a repeated mpv pause event
  writes nothing.
- A track change (`load`, and mpv moving on to the appended track) holds the writes while it sets the index,
  position, buffering and waiting, and writes once when they are all set. Without it the lock screen got a short
  "rate 1" for the new track before "rate 0".
- A `.debug` log line (`app.coral.ios`, category `nowplaying`) for each write: elapsed, rate, playing.
- The `MPMediaItemArtwork` is built only when the cover image changes (kept with the image it was made from).
- A `#if DEBUG` read-only `publishedNowPlaying` (the last info written) for the unit tests.

Not in scope: the interruption handler (`observeSession`).

## Files

- `Coral/Player/PositionThrottle.swift` (new)
- `Coral/Player/MPV.swift`
- `Coral/Player/Player.swift`
- `Coral/Player/NowPlayingInfo.swift`
- `Coral/UI/MiniPlayer.swift` (new, moved from `Coral/UI/NowPlayingView.swift`)
- `Coral/UI/NowPlayingView.swift` (the move)
- `Coral/App/CoralApp.swift` (`ChromeTint` not private)
- `CoralTests/PositionThrottleTests.swift` (new), `CoralTests/PlayerNowPlayingTests.swift` (new),
  `CoralTests/Shots/ShotCases.swift`
- `Coral.xcodeproj` (after `xcodegen generate`)
- This plan, with the results.

## How I test it

- **Unit tests, throttle** (fake event values, no mpv): steady 60 Hz values send one per 0.25 s; a backward value
  sends at once; after `reset(from:)` the values are sent until one moves 0.05 s past the first value and the
  start, then the 0.25 s rule; the first value after a seek to 30 s is 29.8 (an earlier keyframe): 29.82, 29.9,
  30.0 and 30.04 are all sent, and 30.06 ends the wait at once; a reset with no start uses the first value;
  `flush()` gives the held value once and nil after; a value right after a seek reset is sent.
- **Unit tests, lock screen** (`Player` with `handleForTesting`): after a load, buffering on then off gives a
  written info with rate 1 and elapsed = position; `pause(true)` writes rate 0; `waiting` ends with the first
  real `timePos` and the info gets rate 1 at that position; the same state twice writes once; the artwork object
  stays the same across writes for one cover.
- Existing CoralTests (PlayReport, NowPlayingInfo, PlayerQueue, Radio) still pass.
- **Main-thread numbers, before and after.** On `kiruna-main-checkout` and this branch, the same uncommitted
  counter patch (never committed): one count for each `.timePos` that `Player.handle` gets and one for each
  `MiniPlayer.body` run, logged with `os.Logger` every 10 s. Build `-configuration Release ENABLE_TESTABILITY=YES
  SWIFT_ACTIVE_COMPILATION_CONDITIONS=DEBUG` (as #379, so the app can sign in with a token). Play an album from
  the coral service, 30 s in the foreground on Home, then 30 s in the background (another app opened). Read the
  counts with `kiruna-simctl spawn … log show`. Target: about 4 position updates a second on the branch, and
  `MiniPlayer.body` only on track, pause and buffering changes. I will also try `sample` on the app process; if
  the sandbox blocks it (gap host-sandbox-blocks-sample), the counters are the numbers.
- **Stall.** A small TCP proxy in the work folder between the app and the coral service, with a slow rate so mpv's
  cache stays small, that stops sending for 10 s mid-track. After the stall, compare the lock screen's elapsed time
  and rate (a `.debug` log line in `updateNowPlaying`, plus a Control Center or lock screen screenshot if the
  simulator shows it) with the app's seek bar. Before (main) and after.
- **Screenshots** against `$KIRUNA_SERVICE_CORAL_URL` (`scripts/test-server.sh`), real music, main and branch, light
  and dark: Home with the mini player playing, paused and loading, and Now Playing. Plus the new mini player
  `#Preview` states.
- UI tests: `PlaybackUITests` and `StalledServerUITests`, plus what `scripts/ci-smoke-tests.sh` picks.

## Open questions

- The task's stall check names `StalledServerUITests`, but that test stalls the whole server (no audio plays). I
  assume a stall mid-track through a proxy is what is meant, checked by hand, with the unit tests as the lasting
  check. No new UI test.
- `Player` and the throttle now share the wait's start. A unit test on `Player` feeds the same values through the
  throttle and `handleForTesting`, and checks that `waiting` ends on the first value 0.05 s past `waitingFrom`.
- I assume the 0.25 s is a step in the track's position (as the main-thread check today), not wall time. At normal
  speed they are the same.

## Results

- **Unit tests:** all 258 CoralTests pass (one skipped, as on main), with the new `PositionThrottleTests` (9) and
  `PlayerNowPlayingTests` (9).
- **Main thread, before and after.** Release build (`-configuration Release ENABLE_TESTABILITY=YES
  SWIFT_ACTIVE_COMPILATION_CONDITIONS=DEBUG`, as #379), All Eyez On Me from the coral service, mpv's null output,
  about 40 s on Home and 40 s in the background. An uncommitted counter logged every 10 s:

  | per second | main | this branch |
  |---|---|---|
  | positions reaching the main thread, foreground | 17.7 | 3.5 |
  | positions reaching the main thread, background | 17.7 | 3.5 |
  | `MiniPlayer.body` runs while playing (foreground) | 3.6 | 0 |
  | `MiniPlayer.body` runs in the background | 3.5 | 0 |

  mpv reports about every 57 ms, so 0.25 s of position comes in steps of about 0.28 s: 3.5 a second.
  `sample` was not run (gap host-sandbox-blocks-sample): the sandbox cannot see the simulator's app process.
- **Stall.** A local TCP proxy (45 KB/s, a 285 kbps MP3) held all bytes for 15 s, 20 s into the track; mpv
  stalled for about 9.5 s. Then the app was read, the simulator locked, and the lock screen's "Track position"
  read:

  | | app before lock | lock screen | app after unlock |
  |---|---|---|---|
  | main | 0:34 | 0:47 | 0:40 |
  | this branch | 0:34 | 0:37 | 0:40 |

  On main the lock screen ran on through the stall and was ahead by the stall's length. On this branch the log
  shows `elapsed 26.49 rate 0` when the stall began and `elapsed 26.49 rate 1` when it ended.
- **Nothing looks different.** The mini player shot cases on main (the same design code copied in, never
  committed) and on this branch are the same pixel for pixel in light and dark (playing, paused, can't play;
  loading differs only in the spinner's angle). Simulator shots against the coral service, main and branch, light
  and dark: Home with the mini player and Now Playing look the same.
- **UI tests** against the coral service: `PlaybackUITests` (5 pass, `testTrackRadio` skipped: no track without a
  radio here), `StalledServerUITests`, `SignInUITests` (2), `DownloadsUITests` (2) and
  `PlaylistsUITests/testPlaylistFlow` pass. `SessionUITests/testStaleTokenRefreshes` skips (no password).
  `PlaybackUITests/testAutoplay` fails ("Next didn't move on from the last track") on main too, with this library.

