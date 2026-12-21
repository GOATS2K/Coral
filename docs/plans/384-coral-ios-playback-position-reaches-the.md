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
  - `mutating func reset(from start: Double?)`: on `MPV_EVENT_START_FILE`, `MPV_EVENT_FILE_LOADED`,
    `MPV_EVENT_SEEK` and `MPV_EVENT_PLAYBACK_RESTART`. These come from mpv on the event thread.
  - **The start:** `Player` gives it to `MPV` before each `loadfile` and `seek` command (`mpv.expect(from:)`). `MPV`
    keeps it in one `Synchronization.Atomic<UInt64>` (the Double's bits), written by `Player` before the command and
    read by the event thread at the reset. No lock. The reset takes the start and clears it, so an old seek target
    never holds the throttle open.
  - `mutating func flush() -> Double?`: the last value held back, if any. `MPV.loop` sends it before a `pause`
    change and before `paused-for-cache` turns on, so the position is exact where playback stands still (the lock
    screen elapsed time after a pause or a stall).
  - A `nil` time-pos (no file) is sent as 0, as today, and resets the throttle.
- `MPV.loop` runs each `time-pos` through the throttle before `emit`. Other events are unchanged.
- `Player.handle(.timePos)` drops its own `abs(t - position) >= 0.25` check and sets `position = t`. `heard(t)`
  gets 0.25 s steps, which `PlayClock` already handles (`maxStep` is 5 s; the tests feed 0.25 s steps).
- Applies in the foreground too. The seek bar already moved in 0.25 s steps, so nothing looks different.

### 2. Mini player's progress line in its own view

- Move `MiniPlayer` out of `NowPlayingView.swift` (1,400 lines) into `Coral/UI/MiniPlayer.swift`, with its
  progress line as a private `MiniProgress` view (`failed: Bool`) that reads `player.position`, `duration` and
  `buffering`. Same layout, colours, sweep, and accessibility label and value ("Track progress", "N percent").
- `MiniPlayer.body` then reads only `current`, `error`, `canSkipError`, `buffering`, `paused` and the Play on
  device, so it runs on track, pause, buffering and error changes only.
- Add `#Preview`s and `ShotCases` cases for the mini player with fake data: playing, paused, loading, can't play.

### 3. Lock screen info follows every state change

- `NowPlayingInfo.make` gets `waiting`: the rate is 0 while paused, buffering or waiting (the audio has not
  started yet), 1 otherwise. Elapsed is `position`.
- `Player` calls `updateNowPlaying()` when `index`, `paused`, `buffering` or `waiting` changes (in `didSet`, not
  while `mirroring`; `mirror` already calls it once at the end). This covers buffering ending, `.fileLoaded`,
  `paused` set after `loadfile`, and `waiting` ending with the first real position.
- `updateNowPlaying()` keeps the last info it wrote and skips the write when the info and the cover are the same.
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
- `CoralTests/PositionThrottleTests.swift` (new), `CoralTests/NowPlayingInfoTests.swift`,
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
