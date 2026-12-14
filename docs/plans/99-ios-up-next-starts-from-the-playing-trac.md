# 99. iOS: Up next starts from the playing track in playlists

## Goal
QA: "Up next is broken in playlists, the app shows the beginning of the playlist when the user is playing from
the middle." Start track 10 of 30 (index 9), open Now playing: Up next starts after the playing track, at
index 10 (track 11, 12, …). The user: scrolling up in Up next shows the playing track and the ones played before it.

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
   - `var upNextStart: Int?`: the row in `queueRows` where Up next starts: the first of the user's items after the
     playing one (queue index 10 when index 9 plays). From there on it is desktop's `Player.UpNext`
     (`_queue.Skip(i + 1).Where(!Auto)`). nil when nothing plays or nothing follows. The playing row and the played
     rows stay in `queueRows` above it.
   Shuffle needs no change: `play` and `shuffleUpcoming` put the playing track first and shuffle only what follows;
   turning shuffle off restores the order after the playing one.
2. `NowPlayingView.swift`, only after a board is approved (see "Board first"). The user's reference for how Up
   next behaves: Phonograph Plus's card player
   (https://raw.githubusercontent.com/chr56/Phonograph_Plus/refs/heads/dev/fastlane/metadata/android/en-US/images/phoneScreenshots/CardPlayer.jpg),
   a behaviour reference only; the look stays Coral's (R78 rows, Theme tokens). What it does there and here:
   - Up next is its own scroll area under the controls that runs to the bottom of the screen. It's one list:
     the played rows (greyed), the playing row, then what plays next.
   - It opens with the playing row near the top and the row before it peeking in above (cut off at the top
     edge), so the `upNextStart` row (track 11) is the second full row and the history is visibly "up there".
     Scrolling up shows the played tracks; down shows the rest.
   - Numbers: not the reference's -1, 0, 1, 2. They stay queue positions (R88 rule): 9, 10, 11, 12, …
     The reference's pinned now-playing row above "Up next" is not taken over: Coral already shows the playing
     track's title above the controls.
   - Follows playback: on a track change, if the user hasn't scrolled Up next away from where it was put (the
     previous playing row in that spot), it moves so the new playing row is in that spot and the new
     `upNextStart` row is right under it. If the user has scrolled away, it stays put. A new queue (Play) or
     opening Now playing always puts it back.
   - More like this follows the queue rows inside the same list (today's one continuous list), so the user
     scrolls on into it; "Find similar" (`scrollToSimilar`) scrolls this list to it. The page itself still
     scrolls by dragging on the art or controls (compact header as today).
   - Tap, swipe to remove and VoiceOver work as now. A queue that fits shows all of it, nothing scrolls.
3. `QueueView.swift` (See all): uses `player.queueRows`; no behaviour change.
4. Unit tests: the project has only a UI test target. Add `CoralTests` (`bundle.unit-test`, host app Coral) to
   `project.yml` and the `Coral` scheme's test targets, with `CoralTests/PlayerQueueTests.swift`.

## Board first
Up next as its own scroll area (to the bottom of the screen, opened part-way down) is a new UI state with no board, so per
CLAUDE.md ("no board, no UI") and the task ("if a UI change is needed, stop and ask") it isn't built on spec:
- design-guardian asks the iOS design agent for boards, with the user's reference screenshot as the behaviour
  brief (link above): Now playing at rest, track 10 of 30 playing, Up next showing a cut-off row 9, the playing
  row 10, then 11, 12, …; the same scrolled up to 1–9; numbers as queue positions, not -1/0/1.
- The user approves the board. Only then is change 2 built, to that board, and design-guardian checks it.
- Built now, without waiting: change 1 (Player), change 3 (QueueView uses `queueRows`), the unit tests. Until the board is approved Now playing's Up next looks and behaves as today; the report says so.

## Files
- `src/clients/Coral.iOS/Coral/Player/Player.swift`
- `src/clients/Coral.iOS/Coral/UI/NowPlayingView.swift`
- `src/clients/Coral.iOS/Coral/UI/QueueView.swift`
- `src/clients/Coral.iOS/project.yml` (new `CoralTests` target)
- `src/clients/Coral.iOS/CoralTests/PlayerQueueTests.swift` (new)
- `.kiruna/setup-ios.sh`: setup failed on the host runner because xcodegen writes through macOS's temp folder,
  which the setup sandbox blocks. A failed generate there no longer fails setup; the old project is removed
  first, so builds fail loudly until the agent reruns the script in its session (where it works).
- (CI: running `CoralTests` in `.github/workflows/ios.yml` is a separate small task; this one leaves workflows alone.)

## Tests
`PlayerQueueTests` (`@MainActor`, a real `Player`; with no signed-in app `streamURL` returns nil, so nothing
loads in mpv), 30 fake tracks:
- Playlist (`context: .playlist`), shuffle off, start at 9: `index == 9`; the Up next start row is queue
  index 10 (track 11); the rows from it are 10–29; the rows before it are 0–9 (played ones and the playing one).
- Playlist, shuffle on, start at 9: the playing item is track 10; the rows from the start hold the other 29
  tracks once each, never track 10. Turning shuffle off: the rows from the start are tracks 11…30 in order.
- Album (`context: .album`), same two cases, same results (one code path, checked anyway).
- Autoplayed items are left out of `queueRows`; nothing playing, or the last track playing, gives
  `upNextStart == nil`.

Run with the project's own scripts:
1. `bash .kiruna/setup-ios.sh` (runs `xcodegen generate` in `src/clients/Coral.iOS`).
2. In `src/clients/Coral.iOS`: `kiruna-xcodebuild test -project Coral.xcodeproj -scheme Coral
   -only-testing:CoralTests CODE_SIGN_STYLE=Manual CODE_SIGN_IDENTITY=- DEVELOPMENT_TEAM=
   PROVISIONING_PROFILE_SPECIFIER=` (the signing flags as in `.github/workflows/ios.yml`).
   No `-destination` and no `scripts/ci-simulator.sh` here: on this Mac `kiruna-xcodebuild` sets the destination
   to this task's own simulator, and creating simulators with `xcrun simctl` directly isn't allowed.
   The tests run locally only for now; adding them to CI (`.github/workflows/ios.yml`) is a separate small task
   (the user approves workflow changes).

Up next on screen (once the board is approved): checked in the simulator (playlist started at track 10: Up next
opens with 9 peeking, 10 playing, 11 next; scrolling it up shows 1–9 greyed; skipping moves it to 11 playing,
12 next), screenshots to design-guardian. UI tests need a
server and aren't run here.

## Open questions
1. A scroll area inside a scrolling page: a drag that starts on Up next scrolls Up next, not the page. With
   More like this inside the list the user doesn't need the page to reach it, and the art and controls still
   scroll the page. The board should confirm this; the user approves the board before the view is built.
2. Desktop parity. Desktop's Up next (`Player.UpNext`, `NowPlayingViewModel.UpNext`) shows only the tracks after
   the playing one. After this task iOS shows the played history above the playing row (the user's choice,
   twice). On #98 the user asked for the iOS and desktop players to behave the same, so they shouldn't stay
   apart. This task changes iOS only (its area; desktop needs a web/desktop board under `docs/design/web` first).
   Default: list it as follow-up work: "Desktop: Up next keeps the played tracks above the playing one and opens
   at the playing row, like iOS #99", for a new task after the iOS board is approved, so both follow the same
   design. The user can instead ask for it to be added to this task.

## Follow-up and other tasks
- New task (desktop, after the iOS board is approved): desktop's Now playing Up next gets the same behaviour
  (played rows above, opens at the playing row, numbers as queue positions), with its own web/desktop board.
- Task #98: its plan says desktop "already behaves the way #99 will make iOS behave" (only the tracks after the
  playing one). That no longer holds: iOS keeps the played tracks above. The report for this task says so for
  #98, and the user may want #98's plan updated.
