# 501. Downloads that stop when Coral leaves the screen, and two tests that fail on main

## In the app now

Checked on the simulator against the coral service (main 39ae584d).

| | Autoplay | Download with Coral closed |
|---|---|---|
| The app | Works | **Broken** when no music has played since Coral opened |
| The test | **Broken**: it uses an Autoplay switch that other tests turned off | **Broken** too: it misses the card on the Lock Screen |
| The test service | Fine | Makes it worse: a fast or repeated download ends before the screen locks |

**Autoplay.** I played the last track of All Eyez On Me and pressed Next. Similar music went on ("You're Nobody" by The
Notorious B.I.G.) and its row was highlighted. Kodak Dreams did the same.

**Download.** I opened Coral, started Safa Radio (13 tracks, AAC 320), went Home, and had the system close Coral about
4 s after the start. File downloads were slowed to 4 MB/s, so the whole album takes about 16 s. Each run started fresh.

| | Files handed to iOS | 40 s after Coral closed |
|---|---|---|
| The app now, no music played | 0 | 2 of 13 tracks. The Island stays at 17%. The rest starts only when Coral opens |
| The same, with a trial fix | 13 | All 13 on the phone, the Island is gone, the album shows as downloaded |

## Why

### The download (the app)

- mpv reports `pause = false` when it starts. `Player.handle(.pause)` copies it, so `player.paused` is false with no
  track. A probe unit test shows it: a new `Player` with `current == nil` has `paused == false`.
- `DownloadsAwake.keptRunning` reads that as "music plays and keeps Coral running". So it does not ask iOS for a
  continued processing task, and does not call `DownloadLink.handOver()` when Coral leaves the screen.
- The files stay in Coral's own session, which stops when iOS suspends or closes Coral.
- `keptRunning` came with de9c807c (2026-12-21).
- From the code, an iPhone does the same. I could not check that: the simulator has no continued processing tasks, and
  it keeps Coral running long after Home, so closing Coral stands in for the suspension.

### `testAutoplay` (the test)

- "Next didn't move on from the last track". More like this had loaded 90 tracks in the run that passed and in the run
  that failed, on the same album.
- The unit tests run inside the app. Some set `player.autoplay = false` (`PlayerNowPlayingTests`, `PlayReportTests`,
  `PositionThrottleTests`), and `Player` saves it in the app's `UserDefaults`. `-uitest-reset` does not clear it.
- The scheme runs the UI tests first, so the next run on that simulator fails. Reproduced: pass, then
  `PlayerNowPlayingTests`, then fail.

### `testAlbumFinishesAfterCoralIsClosed` (the test, on top of the app bug)

It fails with "no download card on the Lock Screen", before it closes Coral:
- iOS asks "Allow Live Activities from Coral?" on the card. The test looks for Allow for 2 s, but the card comes later.
  Until then the card stays at 0 / 14.
- It looks for the bar's colour. At 0 / 14 the bar is empty.
- With a fast album, or one the server has already converted, the download ends before the lock.

## What changes

1. **The app**, `Coral/Player/Player+Engine.swift`: `.pause` from mpv is ignored while there is no track
   (`current == nil`).
   That alone would break the first play after opening Coral. Today `paused` is already false then, only because of the
   wrong event. `load` sets `paused` late: after the audio session is active and the stream link has come. Until then
   people would see Play with no loading ring, VoiceOver would not say "Loading", and `RemoteControl.stateChanged`
   would not see that this iPhone started playing, so another device's older state could cancel the play.
   So `load` also sets `paused = !play` **at its start**, with the index, position and buffering, while
   `holdNowPlaying` is on (still one lock screen write). The later line stays: an mpv event can come in between.
   A take-over that starts paused (`play: false`) stays paused. A play after the end of the queue also shows the
   loading ring at once now.
2. **The app**, `Coral/Player/DownloadsAwake.swift`: `keptRunning` is also false when a track failed before any sound
   came (an error while it waits). When the link can't be loaded, `paused` stays false with no sound, and nothing keeps Coral running. The downloads are
   then handed to iOS too. A track that only loads still counts as playing, so a track change never moves them.
3. **`testAutoplay`**: `-uitest-reset` also clears the saved Autoplay switch, before `Player` reads it
   (`CoralApp.init`, inside `#if DEBUG`). Every UI test then starts with Autoplay on, as a new install does.
   With Autoplay always on, `testPreviousFromAutoplayGoesToQueue` fails on a short album, on main too: after one swipe
   Next lies under the header, and the tap hits the header. It now goes up with the header's "Back to the top".
4. **The two background download tests** (`testAlbumFinishesAfterCoralIsClosed`, `testAlbumFinishesInTheBackground`):
   - They move to a class of their own, `BackgroundDownloadsUITests`, because Coral starts with another server address.
   - A small server in the UI test runner (`HeldDownloads`, Network.framework) stands between Coral and the test server.
     It lets a third of the album's files through and holds the others until the test lets them go. Everything else
     passes. So the time no longer depends on the album, its quality or the server's saved conversions. (The plan first
     said a set speed. Holding is exact for any album size.)
   - The test waits for Allow or the coloured bar, whichever comes first, and taps Allow when it is there.
   - All of today's checks stay: the card shows, it goes without Coral, the album is listed as downloaded. Two are
     tighter. The files left are held again before Coral opens, so files fetched after opening can't count. The card
     must go within 90 s: after 2 minutes an old card turns grey, which looked like "gone".

No copy and no design change.

## With #488 (PR #364)

This task does not wait for it. The work starts from main, and main is merged in here when #364 lands. It changes
`Downloads`, `DownloadLink`, `Player.signedOut` and `CoralApp`, so the changes here stay small: a line or
two each in `Player+Engine.swift`, `DownloadsAwake.swift` and `CoralApp.swift`, and nothing in `Downloads.swift`,
`DownloadLink.swift` or `Player.swift`. After the merge I run its `SignOutTests` and `SignOutUITests` with the tests
below, and check that a signed-out player (no track) stays paused.

## Files

- `src/clients/Coral.iOS/Coral/Player/Player+Engine.swift`
- `src/clients/Coral.iOS/Coral/Player/DownloadsAwake.swift`
- `src/clients/Coral.iOS/Coral/App/CoralApp.swift`
- `src/clients/Coral.iOS/CoralTests/PlayerPausedTests.swift` (new), `DownloadLinkTests.swift` (a new test)
- `src/clients/Coral.iOS/CoralUITests/DownloadsUITests.swift` (the two tests move out)
- `src/clients/Coral.iOS/CoralUITests/BackgroundDownloadsUITests.swift` (new), `HeldDownloads.swift` (new)
- `docs/ios-ui-tests.md`: `HeldDownloads`; `CLAUDE.md`: the note about these tests

## Tests

- New unit test: a player with no track stays paused after mpv's first events. It fails on main.
- New unit test: the first play of a new player, after mpv's first events and with its link still loading, has
  `paused == false` and `buffering == true`, and the lock screen info says playing. It fails with only the first half
  of change 1.
- New unit test: during that wait, an older state from another device (`RemoteControl.stateChanged`) does not stop the
  play or put this iPhone in remote mode.
- New unit tests: a load with `play: false` stays paused, and the rule for `keptRunning` (playing, loading, paused, no
  track, an error, Play on's silence).
- `testAlbumFinishesAfterCoralIsClosed` with the new test code: run without the app fix (must fail at the card that
  never goes) and with it (must pass). Three passes in a row, one on an album the server has already converted.
- `testAlbumFinishesInTheBackground`: three passes.
- `testAutoplay`: three passes, each after `PlayerNowPlayingTests` has turned the switch off.
- `PlayerNowPlayingTests`, `PlayReportTests`, `PlaySeedTests`, `DownloadLinkTests`, `DownloadSessionTests`, and the
  remote control tests, since they read `paused`.
- `testPreviousFromAutoplayGoesToQueue`, `testShuffleThenAutoplay`, `testDownloadAlbum`, and what
  `scripts/ci-smoke-tests.sh` picks.
- By hand: open Coral and play an album with the server slowed (the link held for 8 s): Pause and the
  loading ring show at once, on the mini player and Now playing. Then the same with the server stopped.
- By hand: download with music playing, then with music paused, and leave Coral.

## The pull request

Not internal: people notice the download bug. Title: "Fixed downloads on iOS stopping when you left Coral without
having played music". The description says:
- Which of the three it was: the app (and the test) for the download, only the test for Autoplay. The test service was
  not at fault.
- The choice below about files that Coral asks for twice.
- That nobody has tried it on a real iPhone yet.

## Decided: files that Coral asks for twice

When iOS starts Coral for finished files, Coral asks again for the ones whose events have not arrived yet, then cancels
those requests as the events come (5 of 13 in the run above, within about 20 ms). The code for this is older than this
task.

**Choice: it stays as it is here.** The album is complete and right, and at most a little data is fetched twice. A fix
changes how `Downloads` picks up its files after a launch. #488 has just changed that part, so it needs a task and
tests of its own.

## Open questions

- None that stop the work.
- A check on a real iPhone would confirm the fix: open Coral, play nothing, download a large album, lock the phone.
