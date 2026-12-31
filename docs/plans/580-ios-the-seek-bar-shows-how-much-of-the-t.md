# 580: the seek bar on iOS shows how much of the track has loaded

## Goal

A quiet fill on the seek bar in Now playing shows which part of the track has loaded, so a listener on mobile data sees
what plays without a wait.

## In the app now

Now playing ran on the simulator against the coral service, through a proxy that held it to 150 KB/s. "Don’t You Know by
Now" (FLAC, 847 kbps, 2:51) played. The bar showed the position and nothing else at 0:02, at 0:08 and after a drag to
1:25. mpv had loaded 20 seconds after 9 seconds of play, and under 2 seconds ahead of the music after the drag. The bar
looked the same both times.

## Design

Order, from the back: track, loaded part, glow, played part, knob. The loaded part is 6pt high with round ends and has
the same gaps as the track in a mix.

| | Dark | Light |
| --- | --- | --- |
| track (as today) | white .16 | ink .14 |
| loaded part, over the track | the accent at .50 | the accent at .50 |
| played part (as today) | the accent | the accent |

- The user chose this look. It takes the cover's colour, like the played part.
- Fully loaded and downloaded: a full fill. The bar stays still when loading ends, and one rule covers every track.
- The part grows over 500 ms (linear). Reduce Motion: no animation. Another track, or a part that begins somewhere else,
  shows at once: the end never slides back.
- After a drag ahead the loaded part begins under the played part. Its start shows while the knob is dragged back.
- No new copy and nothing new for VoiceOver.

## What changes

Built on the merged pull request of task 578 (#547).

1. **mpv**: observe `demuxer-cache-state` (a node) in `MPV.swift`. Its `seekable-ranges` are the parts that are loaded,
   each with a start and an end in seconds. `demuxer-cache-time` gives only an end, and mpv's manual calls it a guess.
   The player takes the range that holds the position. After the drag mpv gave 85.45 to 87.03 and, for the start,
   0 to 21.73. With `eof-cached` the last range ends at the track's end, so the fill reaches it.
2. **Throttle**: mpv sends this property about 4 times a second while it loads. A small `LoadedThrottle` on the event
   thread, beside `PositionThrottle`, sends a new end at most once in 0.5 s, a new start or a full load at once, and
   nothing when the range is the same. Only `LoadedFill` reads the value, so the rest of the seek bar does not redraw.
   **Off screen** (the phone is locked, or Coral is in the background): nothing is sent. `Player` calls
   `mpv_unobserve_property` on `didEnterBackground` and observes again on `willEnterForeground`, beside its other
   observers. mpv sends the current value once when a property is observed (`client.h`), so the fill is right when the
   app comes back, also after a track change in the background. The throttle starts afresh with each file. mpv's
   ranges are also read again when a file has loaded, and older ones are left out: they can be the
   last track's. `load` observes only when Coral is not in the background, so a track started there waits
   for `willEnterForeground`.
3. **Player**: `loadedPart` is set from the event. After a seek the old part stays until a range holds the new position.
   It is cleared on a new track, on the end of a track, on `halt`, on sign-out and
   when another device plays (`mirror`).
   mpv can send the next track's ranges before it says which track plays, so the old ranges go when the old file ends
   (`endFile`) and `playlistPos` uses what came after that.
   **A file on the phone** (a download, or a track loaded ahead by `Prefetch`): the part is the whole track, 0 to
   `duration`, and mpv's ranges are not used. mpv reads at most 64 MiB ahead in local files too, so a long mix would
   look half loaded. `Player.playing` holds the stream mpv plays, so `playing.url.isFileURL` tells. The part is set where
   `playing` is set (a load, and the next track without a gap) and again when mpv sends the `duration`.
4. **Streams that begin in the middle (578)**: the part is moved by `TrackStream.start`, as 578 does for the position.
5. **docs/design/ios/README.md**: the accent at .50 for the loaded part under The cover colours, and the fill under Now
   playing.

mpv keeps at most 64 MiB ahead (`demuxer-max-bytes`, as today). In a long FLAC mix that streams, the fill stops about 9 minutes ahead
and moves on with the music.

## Files

- `Coral/Player/MPV.swift`, `Coral/Player/LoadedThrottle.swift` (new), `Coral/Player/Player.swift`,
  `Player+Engine.swift`, `Player+PlayOn.swift`, `Player+LockScreen.swift`
- `Coral/UI/NowPlaying/NowPlayingParts.swift`
- `Coral/UI/NowPlaying/SeekBarDesign.swift` (previews), `CoralTests/Shots/ShotCases.swift`
- `docs/design/ios/README.md`

## Test

- A unit test in `CoralTests`: the loaded part follows mpv through growing, a drag ahead, a new track and Play on
  another device, and a file on the phone is full from the start. Fake events, no server.
  A second one looks at the drawn frames: the fill never runs back after a track change or a jump back.
  `GrowingStreamTests` also checks the part a real mpv reports after a jump ahead.
- The player tests that use the changed code: `PositionThrottleTests`, `PlayerQueueTests`, `PlayerPausedTests`,
  `PlayerNowPlayingTests`, `PauseWhileLoadingTests`. `PlaybackUITests` on the simulator. CI runs the rest.
- By hand, with no sound (`MPV_AO=null`): a FLAC and a converted track through the slow proxy, with a drag ahead and
  back, a downloaded mix over 64 MiB (full from the start), a track loaded ahead, the next track without a gap, and a mix
  that streams. Compare the fill with mpv's own values.
- With the app in the background while a track loads: a debug log shows no loaded-part events, then one at once when
  the app comes back, with mpv's current range. The same after the next track started in the background.
- Main-thread samples before and after, while a track loads.

## Open questions

None.

## Size

About 165 lines of app code (without previews).

## Next tasks

- The same fill in Coral.Web and Coral.Desktop, with the colours above.
