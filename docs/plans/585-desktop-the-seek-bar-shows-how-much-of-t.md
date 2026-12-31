# 585: the seek bar on the desktop shows how much of the track has loaded

## Goal

A quiet fill on the player bar's seek bar shows which part of the track has loaded, as iOS does since #551 (task 580).

## In the app now

The desktop app ran against the coral service through a proxy that held each connection to 400 KB/s. "1000 Souls" (3:51)
played. The bar showed the position and nothing else at 0:07, right after a click at 2:55, and 5 seconds later. It looked
the same with much or little loaded.

mpv itself was read next to it, through the same proxy, with a file (Original) and a converted stream (HLS):

- `demuxer-cache-state` comes about 4 times a second while a track loads.
- After 6 seconds it had 0 to 55.9. After a jump to 85 it had two ranges: 84.98 to 85.7, growing, and 0 to 55.9.
- At a track change the order was: end of file, start of file, `playlist-pos`, the new ranges, file loaded. In the file's
  case the first ranges came before "file loaded", in the stream's case after it.
- Asked for as a string, mpv gives the property as JSON. So C# reads it with System.Text.Json, with no `unsafe`.

## Design

Approved in task 580. Order, from the back: track, loaded part, played part. The desktop bar has no glow and no knob, and
gets none. The loaded part is 4 tall, r2, the accent (`Now.AccentFill`) at .50, in dark and light, with a mix's 2px gaps.

- It covers the loaded range that holds the position, on the track's real length.
- A file on this computer, or a track loaded whole: a full fill.
- It grows over 500 ms (linear). Reduce motion: no animation. Another track, or a part that begins elsewhere, shows at once.
- Another device plays: no fill.
- No new copy, nothing for screen readers, and the times stay as they are.

## What changes

1. **Engine**: one new event, `EngineEvent.Cached(Ranges, ToEnd)`. `MpvEngine` observes `demuxer-cache-state` only as a
   signal and reads the value when the signal comes, so a value from the last file can't wait in mpv's queue. It reads
   it once more when a file has loaded. That takes two named imports, `mpv_get_property_string` and `mpv_free`.
2. **`CachedRanges` (new file)**: reads the JSON (`seekable-ranges`, `eof-cached`) and holds updates to one in 0.5 s. A new
   or moved start, the track's end and a new file go at once. It runs on mpv's event thread only, so it needs no lock.
   The ranges are sorted by start (mpv puts the one it reads now first), so the last one is the one `eof-cached` is about.
3. **Player**: `LoadedPart`, the part to show in seconds, or null.
   - The range that holds the position, with 1 second of room: a seek lands a little beside it. After a seek the old part
     stays until a range holds the new position. `Player.Seek` works the part out again from the ranges it has, so a
     jump back while paused or fully loaded shows at once. With `eof-cached` the last range ends at the track's length.
   - A converted stream that begins in the middle: moved by `StreamStart`, as the position is.
   - `_source.Url.IsFile`: 0 to the length, and mpv's ranges are not used. mpv reads at most 64 MiB ahead in files too.
   - **The last file's ranges after a new load**: left out while the player waits for the new file (`_awaitingFile`).
   - **The next track's ranges before mpv says which track plays**: ranges are forgotten when a file ends, what comes after
     that is kept, and `PlaylistPos` shows it.
   - Null on a load, at the end of the queue, on an error, in `Halt` (also sign-out) and in `Mirror` (Play on).
4. **`Bar`**: a `LoadedPart` property (start and end, 0 to 1), drawn between track and fill, inside the same clip for the gaps.
   It animates only when the start stays (within 1%) and the end grows. Steps under
   a pixel (a long mix) show at once: animating them took 46% CPU in the box, against 2% before this change. The volume bars don't set it.
5. **`NowPlayingViewModel`**: `LoadedPart` as parts of the length. It raises only its own change, so only the seek bar
   draws again. No other listener of `Player` uses the name.
6. **docs/design/web/README.md**, under "Player bar", once for web and desktop:
   > The loaded part of the track is a quieter fill (the Accent fill at .50), over the track and under the elapsed part, as
   > tall as the bar and with its ends, with a mix's gaps. It runs over the loaded part that holds the position, on the
   > track's real length, so it can begin in the middle after a jump ahead. A track on this computer, or loaded whole, has a
   > full fill. It grows over 500 ms (linear; reduced motion: no animation). Another track, or a part that begins
   > elsewhere, shows at once. While another device plays there is none. Screen readers don't read it. The desktop mini
   > player does not show it.

   The web task adds the same rule. The one that merges second keeps the text that is there.

## With #546

#546 (the new engine interface) is open today. Both orders work:

- The event is named `Cached` because #546 has an `EngineEvent.Loaded(Entry)`.
- The parsing and the throttle are in their own file. `MpvEngine` gets a few lines and `Player.Handle` one case.
- After #546, `Started` takes the place of `PlaylistPos`, and `Mpv` holds the two imports.

Check it again before the code starts. If it has merged, merge main first and build on it.

## Files

- `src/clients/Coral.Desktop/Playback/`: `AudioEngine.cs`, `CachedRanges.cs` (new), `LibMpv.cs`, `MpvEngine.cs`, `Player.cs`
- `src/clients/Coral.Desktop/ViewModels/NowPlayingViewModel.cs`
- `src/clients/Coral.Desktop/Views/Controls/Bar.cs`, `Views/PlayerBar.axaml`
- `docs/design/web/README.md`
- `tests/clients/Coral.Desktop.Tests/SeekBarLoadedTests.cs` (new)

## Test

- **One test**, in the real window with the fake engine and mpv's own JSON: the seek bar's fill while a track loads, after a
  jump ahead, on the next track (its ranges come before `PlaylistPos`), with a file on this computer, and with
  another device playing. It checks the part the bar has, not frames of the animation, so it has no waits.
- The tests of the code that changes and of its users: `PlayerTests`, `PlayerBarTests`, `PlayerBarLayoutTests`,
  `SeekBarTimeTests`, `VolumeSliderTests`, `MixTests`, `RemoteControlTests`, `PlayReportTests`, `MediaSessionTests`,
  `TaskbarButtonsTests`, `GuardSourceTests`, and `MpvSmoke` with a real libmpv. CI runs the rest.
- By hand, in the real app with a real libmpv through the slow proxy: Original and a converted stream, a jump ahead and
  back, the next track without a gap, a downloaded mix over 64 MiB, and Play on. Compare the fill with mpv's own values.
- Count the draws of the player bar's other parts while a track loads: none from loading. Look at the CPU use of
  the animation on a long mix, where each step is under a pixel.
- **Pictures** for the user, before and after, dark and light: half loaded, full, a mix.

## Open questions

None. The user confirmed: the mini player's bar stays as it is, without the fill.

## Size

About 120 lines of app code.

## Next tasks

None. The web has its own task.

PR title: "The desktop app now shows how much of a track has loaded on the seek bar".
