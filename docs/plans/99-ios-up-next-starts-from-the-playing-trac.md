# 99. iOS: Up next starts from the playing track in playlists

## Goal
QA: "Up next is broken in playlists, the app shows the beginning of the playlist when the user is playing from
the middle." Start track 10 of 30, open Now playing: Up next starts at the playing track (10, then 11, 12, …).
The user: scrolling up in Up next shows the tracks played before it (1–9, greyed as now).

## What the code does today (read, not guessed)
- `PlaylistViews.swift` `start(_:at:shuffled:)` passes the tapped row's index into `p.orderedTracks`; the rows
  use the same `position` order, so index 9 is track 10. Albums (`LibraryPages.swift` `start(at:)`) do the same.
- `Player.play(_:at:)` keeps the whole list in `queue` and sets `index = start` (shuffle off), or puts the
  chosen track first and shuffles the rest (`index = 0`, shuffle on). The hub path (`RemoteControl.swift`
  `.PlayTracks`) keeps `startIndex` too. So `index` is right (9).
- The cause: Player has no notion of where Up next starts. `NowPlayingView.upNext` builds its own list from
  `player.queue` (played rows greyed, then the playing row, then the rest, as the R78 board draws it) and is laid
  out inline in the page's one scroll view, so the rows under the controls are always 1–4 and nothing brings the
  playing row into view.

## What changes
1. `Player.swift` (the source): one definition both lists and the tests use.
   - `var queueRows: [(offset: Int, element: QueueItem)]`: the user's items (no autoplayed ones) with their queue
     index. Today `NowPlayingView` and `QueueView` each build this by hand (`mine`).
   - `var upNextStart: Int?`: the row in `queueRows` where Up next starts, i.e. the playing item's row (nil when
     nothing of the user's plays, e.g. an autoplayed track: then the start is the first row after the last played
     one). The rows after it are what plays next, like desktop's `Player.UpNext`.
   Shuffle needs no change: `play` and `shuffleUpcoming` put the playing track first and shuffle only what follows;
   turning shuffle off restores the order after the playing one.
2. `NowPlayingView.swift`: Up next keeps R78's rows (played greyed, playing, rest; numbers are queue positions per
   the R88 rule) but becomes its own scroll area inside the panel, opened at `upNextStart` with the playing row
   at the top. Scrolling the area up shows the played rows; down shows the rest. At rest it looks like the R78
   board (the "Up next" header, then rows from the playing one). Details:
   - Height: up to 8 rows; a shorter queue is just its rows (no inner scrolling, nothing hidden).
   - It re-anchors when the queue is replaced (new Play) or Now playing opens, not on every track change (so it
     doesn't jump while the user is scrolling it); on a track change it follows the playing row only if the
     previous playing row was at the top.
   - More like this, its "Find similar" jump (`scrollToSimilar`) and the compact header stay in the page scroll.
   - Tap, swipe to remove and VoiceOver work as now.
3. `QueueView.swift` (See all): uses `player.queueRows`; no behaviour change.
4. Unit tests: the project has only a UI test target. Add `CoralTests` (`bundle.unit-test`, host app Coral) to
   `project.yml` and the `Coral` scheme's test targets, with `CoralTests/PlayerQueueTests.swift`.

No board change: the rows are R78's. What's new is behaviour (Up next scrolls on its own and opens at the
playing row), which the user asked for. design-guardian checks the screen.

## Files
- `src/clients/Coral.iOS/Coral/Player/Player.swift`
- `src/clients/Coral.iOS/Coral/UI/NowPlayingView.swift`
- `src/clients/Coral.iOS/Coral/UI/QueueView.swift`
- `src/clients/Coral.iOS/project.yml` (new `CoralTests` target)
- `src/clients/Coral.iOS/CoralTests/PlayerQueueTests.swift` (new)
- `.github/workflows/ios.yml` (run `CoralTests` in the test step)

## Tests
`PlayerQueueTests` (`@MainActor`, a real `Player`; with no signed-in app `streamURL` returns nil, so nothing
loads in mpv), 30 fake tracks:
- Playlist (`context: .playlist`), shuffle off, start at 9: `index == 9`; the Up next start row is queue index 9
  (track 10); the row after it is queue index 10 (track 11); the rows before it are 0–8 (the played ones).
- Playlist, shuffle on, start at 9: the start row is track 10; the rows after it hold the other 29 tracks once
  each, never track 10. Turning shuffle off: the rows after the start are tracks 11…30 in order.
- Album (`context: .album`), same two cases, same results (one code path, checked anyway).
- Autoplayed items are left out of `queueRows`; nothing playing gives `upNextStart == nil`.

Run with the project's own scripts:
1. `bash .kiruna/setup-ios.sh` (runs `xcodegen generate` in `src/clients/Coral.iOS`).
2. In `src/clients/Coral.iOS`: `kiruna-xcodebuild test -project Coral.xcodeproj -scheme Coral
   -only-testing:CoralTests CODE_SIGN_STYLE=Manual CODE_SIGN_IDENTITY=- DEVELOPMENT_TEAM=
   PROVISIONING_PROFILE_SPECIFIER=` (the signing flags as in `.github/workflows/ios.yml`).
   No `-destination` and no `scripts/ci-simulator.sh` here: on this Mac `kiruna-xcodebuild` sets the destination
   to this task's own simulator, and creating simulators with `xcrun simctl` directly isn't allowed.
   CI keeps using `ci-simulator.sh` and `-destination id=$SIM`; the workflow's test step gets
   `-only-testing:CoralTests` added so the unit tests run there too.

Up next on screen: checked in the simulator (playlist started at track 10: Now playing shows Up next from track
10; scrolling Up next up shows 1–9 greyed; down shows 11 on), screenshots to design-guardian. UI tests need a
server and aren't run here.

## Open questions
1. A scroll area inside a scrolling page: a drag that starts on Up next scrolls Up next, not the page, until Up
   next reaches its end. To reach More like this the user drags outside Up next or scrolls Up next to its end.
   That's the cost of keeping the art and controls on open and the played rows above. Default: build it as
   above (the user's request, no new visuals). If it feels wrong in the simulator, I stop and ask before
   changing anything else.
2. Desktop's Up next shows only the tracks after the playing one; this keeps iOS's played rows above it, as the
   user asked. So the two still differ in what's above the playing track. Default: as the user asked.
