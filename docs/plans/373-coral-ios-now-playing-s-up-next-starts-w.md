# 373: Coral.iOS: Now playing's Up next starts with the track after the one playing

## Goal

In Now playing, Up next lists only the tracks after the playing one. The next track is the first row. Played tracks
and the playing track stay on the Queue page (See all), which does not change.

## What changes

- `NowPlayingView.upNext` lists the user's queue rows from `player.upNextStart` on (already in `Player`, with tests
  in `PlayerQueueTests`). Autoplayed items stay out, as today.
- Numbers stay the queue position (the user chose this; it matches the design rules and the Queue page). With track
  4 playing, the first row is 5.
- Rows no longer need the played or playing state in Now playing. `QueueRow` keeps them for its track-change fade:
  when the playing track moves on, the row that starts playing leaves Up next.
- Swipe to remove and tap to jump stay as they are.
- Empty state: when nothing follows the playing track, the Up next header and See all stay, and one line shows under
  it in the secondary colour, styled like the More like this empty line.
- The "Playing from <title> radio ›" row stays under the header.
- `docs/design/ios/README.md`, Now playing: the Up next line says it lists the tracks after the playing one, and
  names the empty line.

## Copy

- — → "This is the last track."
- README: "Up next (header with "See all") lists the next tracks with their queue positions. The playing track shows
  the bars." → "Up next (header with "See all") lists the tracks after the playing one with their queue positions.
  After the last track: "This is the last track.""

## Files

- `src/clients/Coral.iOS/Coral/UI/NowPlayingView.swift`: `upNext`, and the design board `UpNextDesign`
  (DEBUG, fake data; already on this branch).
- `src/clients/Coral.iOS/CoralTests/Shots/ShotCases.swift`: shot cases `up-next-before`, `up-next-after`,
  `up-next-last` (on this branch).
- `docs/design/ios/README.md`: the Up next line.
- `src/clients/Coral.iOS/CoralUITests/CoralUITests.swift`: only if a test looks for a played or playing row in
  Up next.

## Tests

- `PlayerQueueTests` already covers `upNextStart` (in order, shuffled, autoplay, the last track). Add a case for
  the last track with Repeat All if the answer below changes the rule.
- UI test: play an album from track 1, open Now playing, check the first Up next row is track 2 and track 1 is not
  in Up next. Skip to the last track and check "This is the last track." shows.
- Run the existing UI tests that touch Up next (`testMoreLikeThisTapPlaysInPlace`, the radio and undo tests).
- Shots of the real Now playing with the coral test server after the build.

## Board

The board (`UpNextDesign`) draws the Up next section with the real `QueueRow`, header and More like this header,
fake data: ten tracks, track 4 playing. "Before" is today's whole queue. "After" starts at 5. "Last track" plays
track 10 and shows the empty line. The coral test service was down when the board was drawn, so it uses fake titles.

## Open questions

- Repeat All on the last track: the queue starts over, so "This is the last track." is not right. Plan: with Repeat
  All or Repeat One on, the empty line does not show (the list is empty under the header).
