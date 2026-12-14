# 99. iOS: Up next starts from the playing track in playlists

## Goal
QA: "Up next is broken in playlists, the app shows the beginning of the playlist when the user is playing from
the middle." Start track 10 of 30, open Now playing: Up next should list the tracks after the playing one
(11, 12, …), as desktop does, so the iOS and desktop players behave the same (the user's request on #98).

## What the code does today (read, not guessed)
- `PlaylistViews.swift` `start(_:at:shuffled:)` passes the tapped row's index into `p.orderedTracks`; the rows
  use the same `position` order, so index 9 is track 10. Albums (`LibraryPages.swift` `start(at:)`) do the same.
- `Player.play(_:at:)` keeps the whole list in `queue` and sets `index = start` (shuffle off), or puts the
  chosen track first and shuffles the rest (`index = 0`, shuffle on). The hub path (`RemoteControl.swift`
  `.PlayTracks`) keeps `startIndex` too. So `index` is right (9).
- The cause: iOS's Player has no notion of Up next. `NowPlayingView.upNext` builds its own list from
  `player.queue` starting at item 0 (played rows greyed, then the playing row, then the rest), so with track 10
  playing the rows under the controls are 1–4.
- Desktop defines it in the player: `Player.UpNext => _queue.Skip(i + 1).Where(q => !q.Auto)`
  (`src/clients/Coral.Desktop/Playback/Player.cs:192`), and its Now playing lists only that.

## What changes
1. `Player.swift` (the source): add Up next, matching desktop:
   `var upNext: [(offset: Int, element: QueueItem)]` = the items after `index` that aren't autoplayed, with their
   queue index (empty when nothing plays). Shuffle needs no change: `play` and `shuffleUpcoming` already put the
   playing track first and shuffle only what follows, so Up next is the shuffled rest; turning shuffle off
   restores the order after the playing one.
2. `NowPlayingView.swift`: Up next shows `player.upNext` instead of the whole queue. Rows look the same; the
   played and playing rows are no longer in this list. Numbers stay queue positions (R88 rule), counted over the
   user's items, so the first row is 11. Tap jumps to that item, swipe removes it, as now.
3. `QueueView.swift` (See all, the Queue page): still the whole queue, played tracks included, as desktop's
   Queue page is. New (the user's request): it opens scrolled so the playing track is the first row, and
   scrolling up shows the tracks played before it, then the mosaic. Done with `ScrollViewReader`
   `scrollTo(player.current?.id, anchor: .top)` on appear, after the rows exist. With the mosaic scrolled away the
   compact bar shows (R64QueueScrolled, a designed state), so no new UI. When the first track is playing nothing
   moves. Rows keep their current look.
   Assumed: "the queue" is this Queue page. Now playing's Up next stays the tracks after the playing one (desktop
   parity); its played tracks are one tap away via See all.
4. Unit tests: the project has only a UI test target. Add `CoralTests` (`bundle.unit-test`, host app Coral) to
   `project.yml` and the `Coral` scheme's test targets, with `CoralTests/PlayerQueueTests.swift`.

This changes Now playing's look against the approved R78 board (it draws a played row above the playing one).
That needs the user's approval and a board update before it's built; see open question 1. The task says to
stop and ask if a UI change is needed: this plan is that question.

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
- Playlist (`context: .playlist`), shuffle off, start at 9: `index == 9`, `upNext.first?.offset == 10`
  (track 11), `upNext.map(\.offset) == Array(10..<30)`.
- Playlist, shuffle on, start at 9: the playing item is track 10; `upNext` holds the other 29 tracks once each,
  never track 10. Turning shuffle off: `upNext` is tracks 11…30 in order.
- Album (`context: .album`), same two cases, same results (one code path, checked anyway).
- Autoplayed items are left out of `upNext`; nothing playing gives an empty `upNext`.

Run with the project's own scripts:
1. `bash .kiruna/setup-ios.sh` (runs `xcodegen generate` in `src/clients/Coral.iOS`).
2. In `src/clients/Coral.iOS`: `kiruna-xcodebuild test -project Coral.xcodeproj -scheme Coral
   -only-testing:CoralTests CODE_SIGN_STYLE=Manual CODE_SIGN_IDENTITY=- DEVELOPMENT_TEAM=
   PROVISIONING_PROFILE_SPECIFIER=` (the signing flags as in `.github/workflows/ios.yml`).
   No `-destination` and no `scripts/ci-simulator.sh` here: on this Mac `kiruna-xcodebuild` sets the destination
   to this task's own simulator, and creating simulators with `xcrun simctl` directly isn't allowed.
   CI keeps using `ci-simulator.sh` and `-destination id=$SIM`; the workflow's test step gets
   `-only-testing:CoralTests` added so the unit tests run there too.
Queue page scroll: checked in the simulator (playlist started at track 10, See all opens on track 10, scroll
up shows 1–9, then the mosaic), with screenshots for design-guardian. UI tests need a server and aren't run here. If the view change is approved, a simulator screenshot of
Now playing mid-playlist is checked by design-guardian.

## Open questions
1. Approve the Now playing change against R78 (Up next = only the tracks after the playing one, as desktop)?
   If yes, the R78/Now playing boards are updated to match (via the iOS design agent) before the view changes.
   Default if there's no answer: build the `Player.upNext` source fix and the CoralTests unit tests (and the CI
   line) only, and leave `NowPlayingView` and the boards alone until the user approves. Up next then still shows
   the whole queue; the report says so. The Queue page scroll (change 3) is the user's own request and is built
   either way.
2. When nothing follows the playing track, Up next has no rows. Desktop shows an empty line (`UpNextEmpty`);
   iOS has no board for it. Default: keep the "Up next" header with no rows and no new copy until a board exists.
