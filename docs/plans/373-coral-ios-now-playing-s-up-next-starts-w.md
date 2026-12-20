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
- Repeat All: Up next shows what plays next. It lists the tracks after the playing one, then the queue from track 1
  up to the one before the playing track (as `Player.nextIndex` wraps). Numbers stay queue positions, so 13 is
  followed by 1.
- Repeat One: the rows are the same as with repeat off (Next still goes to them).
- Empty state: when nothing follows the playing track, the Up next header and See all stay, and one line shows under
  it in the secondary colour, styled like the More like this empty line. Repeat off: "This is the last track."
  Repeat One (or Repeat All with one track in the queue): "This track repeats."
- The "Playing from <title> radio ›" row stays under the header.
- `docs/design/ios/README.md`, Now playing: the Up next line says it lists the tracks after the playing one, and
  names the empty line.

## Copy

- — → "This is the last track."
- — → "This track repeats."
- README: "Up next (header with "See all") lists the next tracks with their queue positions. The playing track shows
  the bars." → "Up next (header with "See all") lists the tracks after the playing one with their queue positions.
  With Repeat All it goes on from track 1. Nothing after the playing track: "This is the last track.", or with
  repeat on "This track repeats.""

## Files

- `src/clients/Coral.iOS/Coral/UI/NowPlayingView.swift`: `upNext`, and the design board `UpNextDesign`
  (DEBUG, tracks from the test library; already on this branch).
- `src/clients/Coral.iOS/CoralTests/Shots/ShotCases.swift`: shot cases `up-next-before`, `up-next-after`,
  `up-next-last`, `up-next-repeat-all`, `up-next-repeat-one` (on this branch).
- `docs/design/ios/README.md`: the Up next line.
- `src/clients/Coral.iOS/CoralUITests/CoralUITests.swift`: only if a test looks for a played or playing row in
  Up next.

## Tests

- `PlayerQueueTests` already covers `upNextStart` (in order, shuffled, autoplay, the last track). Add tests for the
  Repeat All rows (track 12 of 13: 13, then 1 to 11) and for the last track with Repeat All and Repeat One.
- UI test: play an album from track 1, open Now playing, check the first Up next row is track 2 and track 1 is not
  in Up next. Skip to the last track and check "This is the last track." shows.
- Run the existing UI tests that touch Up next (`testMoreLikeThisTapPlaysInPlace`, the radio and undo tests).
- Shots of the real Now playing with the coral test server after the build.

## Board

The board (`UpNextDesign`) draws the Up next section with the real `QueueRow`, header and More like this header.
The tracks are a real album from the coral test library (Burial, Untrue, 13 tracks: titles and lengths as the
server returns them). Up next rows have no covers, so the board shows none. States:

- Before: today's whole queue, track 4 playing.
- After: track 4 playing, the list starts at 5.
- Last track, repeat off: "This is the last track."
- Repeat All, track 12 playing: 13, then 1 to 11.
- Repeat One on the last track: "This track repeats."

## Open questions

None. The user chose queue positions for the numbers.
