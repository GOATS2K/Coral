# 373: Coral.iOS: Now playing's Up next starts with the track after the one playing

## Goal

In Now playing, Up next lists only the tracks after the playing one. The next track is the first row. Played tracks
and the playing track stay on the Queue page (See all), which does not change.

## What changes

- `NowPlayingView.upNext` lists the user's queue rows from `player.upNextStart` on (already in `Player`, with tests
  in `PlayerQueueTests`). Autoplayed items stay out, as today.
- Numbers stay the queue position (it matches the design rules and the Queue page). With track
  4 playing, the first row is 5.
- Rows no longer need the played or playing state in Now playing. `QueueRow` keeps them for its track-change fade:
  when the playing track moves on, the row that starts playing leaves Up next.
- Swipe to remove and tap to jump stay as they are.
- Repeat All and Repeat One: the rows are the same as with repeat off, only the tracks after the playing one. Up
  next does not go back to track 1 (the user's answer).
- Empty state: when nothing follows the playing track, the Up next header and See all stay. With repeat off, one line
  shows under the header in the secondary colour, styled like the More like this empty line: "This is the last
  track." With Repeat All or Repeat One on, the line is hidden and Up next is empty under the header (the user's
  answer).
- The "Playing from <title> radio ›" row stays under the header.
- `docs/design/ios/README.md`, Now playing: the Up next line says it lists the tracks after the playing one, and
  names the empty line.

## Copy

- — → "This is the last track."
- README: "Up next (header with "See all") lists the next tracks with their queue positions. The playing track shows
  the bars." → "Up next (header with "See all") lists the tracks after the playing one with their queue positions.
  Nothing after the playing track and repeat off: "This is the last track." With repeat on, Up next is empty.""

## Files

- `src/clients/Coral.iOS/Coral/UI/NowPlayingView.swift`: `upNext`, and the design board `UpNextDesign`
  (DEBUG, tracks from the test library; already on this branch).
- `src/clients/Coral.iOS/CoralTests/Shots/ShotCases.swift`: shot cases `up-next-before`, `up-next-after`,
  `up-next-last`, `up-next-repeat-all`, `up-next-repeat-one` (on this branch).
- `docs/design/ios/README.md`: the Up next line.
- `src/clients/Coral.iOS/Coral/Player/Player.swift`: `isLastTrack` (the last-track line's rule, unit tested).
- `src/clients/Coral.iOS/CoralUITests/UpNextUITests.swift`: the new UI test (CORAL_UPNEXT_ALBUM, an album id).
- `src/clients/Coral.iOS/CoralUITests/CoralUITests.swift`: `testNextChangesTrackInPlace` looked for the playing
  track's row in Up next; it now looks for an Up next row (`upnext-row`) or the last-track line.

## Tests

- `PlayerQueueTests` already covers `upNextStart` (in order, shuffled, autoplay, the last track). Add a test that
  Repeat All on track 12 of 13 gives only track 13.
- UI test: play an album from track 1, open Now playing, check the first Up next row is track 2 and track 1 is not
  in Up next. Skip to the last track and check "This is the last track." shows. Turn on Repeat All and check the line is
  gone and Up next has no rows; the same with Repeat One.
- Run the existing UI tests that touch Up next (`testMoreLikeThisTapPlaysInPlace`, the radio and undo tests).
- Shots of the real Now playing with the coral test server after the build.

## Board

The board (`UpNextDesign`) draws the Up next section with the real `QueueRow`, header and More like this header.
The tracks are a real album from the coral test library (Burial, Untrue, 13 tracks: titles and lengths as the
server returns them). Up next rows have no covers, so the board shows none. States:

- Before: today's whole queue, track 4 playing.
- After: track 4 playing, the list starts at 5.
- Last track, repeat off: "This is the last track."
- Repeat All, track 12 playing: only 13. The Autoplay switch is dimmed, as while repeat is on.
- Repeat One on the last track: Up next is empty under the header, no line.

## Open questions

None.

Numbering was asked and answered in the first plan run. docs/design/ios/README.md says Up next shows queue
positions, so the task said to ask. The question went to the user through ask_questions: "The iOS design rules say
Up next shows each track's queue position. With track 4 playing, which numbers should Up next show?" with the
options "5, 6, 7…" (queue positions) and "1, 2, 3…" (count from the next track). The user picked "5, 6, 7…".
