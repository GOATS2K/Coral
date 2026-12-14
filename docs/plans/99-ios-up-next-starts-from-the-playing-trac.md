# 99. iOS: Up next starts from the playing track in playlists

## Goal
QA: "Up next is broken in playlists, the app shows the beginning of the playlist when the user is playing from
the middle." Start track 10 of 30, open Now playing: Up next should show where you are (10, then 11, 12, …),
not track 1.

## What the code does today (read, not guessed)
- `PlaylistViews.swift` `start(_:at:shuffled:)` passes the tapped row's index into `p.orderedTracks`; the rows
  use the same `position` order, so index 9 is track 10. Albums (`LibraryPages.swift` `start(at:)`) do the same.
- `Player.play(_:at:)` keeps the whole list in `queue` and sets `index = start` (shuffle off), or puts the
  chosen track first and shuffles the rest (`index = 0`, shuffle on). The hub path (`RemoteControl.swift`
  `.PlayTracks`, web `engine.playTracks`) keeps `startIndex` too. So the player state is right: index 9.
- `NowPlayingView.upNext` lists the whole queue from item 0: played tracks greyed, then the playing one, then the
  rest. That is the approved R78 board (`docs/design/review/37-r78-track-change.png`: played row 1 above the
  playing row 2). With 30 tracks and track 10 playing, the rows under the controls are 1–4 and the playing row
  is far below. That is what QA saw. `QueueView` (See all) does the same and opens at the mosaic.

So there is no wrong index in Player or Playlists; the list simply starts at item 0 and nothing brings the
playing row into view.

## Decision (overseer, while the user sleeps; the user may change it)
Keep the R78 board (full list, played rows above). Open Up next scrolled so the playing row is at the top, played
rows reachable by scrolling up. Same on See all (Queue page).

## What changes
1. `Player.swift` (the source): one place that says where Up next starts, so both views and the test use it:
   - `var upNext: [(offset: Int, element: QueueItem)]`: the user's items (no autoplay) with their queue index,
     the list both views already build by hand (`mine`).
   - `var upNextAnchor: UUID?`: the id of the playing item when it is one of the user's items (else nil).
   - `var upcoming: [Int]`: queue indices after the playing one, non-auto (what plays next; used by the test).
   `NowPlayingView.upNext` and `QueueView.mine` switch to `player.upNext` (same rows, no look change).
2. `QueueView.swift`: on appear, scroll the list to `player.upNextAnchor` at the top (`ScrollViewReader`
   `scrollTo(id, anchor: .top)`). With the mosaic scrolled away the compact bar (R64QueueScrolled, a designed
   state) shows. Nothing happens when the playing row is the first one.
3. `NowPlayingView.swift`: uses `player.upNext`. Whether it also scrolls is open question 1; by default it does
   not (it opens on the art, as the boards show).
4. Unit tests: the project has only a UI test target. Add `CoralTests` (`bundle.unit-test`, host app Coral) to
   `project.yml` and the `Coral` scheme's test targets, with `CoralTests/PlayerQueueTests.swift`.

## Files
- `src/clients/Coral.iOS/Coral/Player/Player.swift`
- `src/clients/Coral.iOS/Coral/UI/QueueView.swift`
- `src/clients/Coral.iOS/Coral/UI/NowPlayingView.swift` (use `player.upNext`; scroll only if question 1 says so)
- `src/clients/Coral.iOS/project.yml` (new `CoralTests` target)
- `src/clients/Coral.iOS/CoralTests/PlayerQueueTests.swift` (new)

## Tests
`PlayerQueueTests` (`@MainActor`, a real `Player`; with no signed-in app `streamURL` returns nil, so nothing
loads in mpv), 30 fake tracks:
- Playlist, shuffle off, start at 9: `index == 9`, `queue[9]` is track 10, `upcoming.first == 10` (track 11),
  `upcoming == Array(10..<30)`, `upNextAnchor == queue[9].id`.
- Playlist, shuffle on, start at 9: the playing item is track 10, `upcoming` holds the other 29 tracks once each
  and never track 10; turning shuffle off puts the original order back and `upcoming.first` is track 11 again.
- Album (`context: .album`), same two cases: same results (one code path, checked anyway).
- Autoplayed items are left out of `upNext` and `upcoming`.

Run with the project's own steps: `xcodegen generate` in `src/clients/Coral.iOS`, then
`kiruna-xcodebuild test -project Coral.xcodeproj -scheme Coral -only-testing:CoralTests`. UI tests need a server
and are not run for this task. The Queue page scroll is checked by hand in the simulator with a screenshot.
design-guardian reviews the Queue page change.

## Open questions
1. Now playing's Up next is inside the page's one scroll view, under the art and controls. Putting the playing
   row at the top there means opening Now playing with the art scrolled away, which is not what the Now playing
   boards show. Options: (a) only the Queue page scrolls to the playing row, Now playing unchanged (default in
   this plan); (b) Now playing also opens scrolled to the playing row (art hidden on open, needs a board);
   (c) Up next on Now playing shows only the row before the playing one and what follows (needs a board).
   Without (b) or (c) Now playing still shows track 1 first under the controls.
2. Shuffle on starts the chosen track at queue index 0, so there the playing row is already first. No change.
