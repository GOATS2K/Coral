# 579: The desktop app's time left is right while a converted track loads, and dragging ahead works

## In the app now

I ran main's desktop app without a screen, with the libmpv from the 2.1.0-beta.4 release and no sound device, against the
coral service. Streaming quality was 192 kbps and the track a 56 minute FLAC (library length 3376 s).

| What I did | What I saw |
|---|---|
| Play | "-56:16" until the stream opened, then "-0:04". mpv's length was 5 s |
| Drag to 90% | It went to 4.5 s, 90% of those 5 s |
| Seek to 3000 s (what a drag asks for once the length is right) | It stopped for 1.5 s, then **the next track played** |

What I measured for the fix:

- This server converts about 18 s of music per second, so the 56 minutes take 3 minutes.
- Lossy tracks (MP3, AAC) are copied, always from 0: `CreateStream` ignores `start` for them. The server answers as soon as the
  playlist exists, so the copy can still be running. A 7 minute MP3 was complete at the first look. With the same ffmpeg
  arguments in this box, a 2 hour MP3 had 9 minutes listed after 0.2 s and was not complete after 2.6 s.
- With `start=3000` the answer said `start: 3000`. mpv opened it 10 ms after the link came, and its time starts at 0 there.
- mpv's own repeat (`loop-file`) goes back to the start of the **stream**. For a stream from 3370 s that is 3370, so repeat one
  needs care.
- mpv sends its length after "file loaded", and reads the list of parts again only every few seconds. Its length is
  often behind the server.
- `Player.Buffering` is not drawn anywhere. The loading state people see today is the bar resting at the chosen time, with the
  system media controls paused until sound comes (`Player.Starting`). This stays.

## Goal

1. A converted track shows the library's length from the start, everywhere. With no library length (0), it shows mpv's.
2. A drag past what mpv has, or before where the stream starts, plays from there within a moment. So does a track that starts far in.
3. It is the same play: no new play is logged and no heard second is lost.
4. Original quality, files on this computer and downloads take the same path as today. The one difference is that a pause
   while they load holds.

## What changes

**`Api/CoralApi.cs`**: `Stream` gets `int start = 0`. The address has `start` only when it is over 0. A new `StreamPlaylist` reads a
stream's playlist as text (`api/stream` answers are never cached).

**`Playback/Player.cs`**

- **What the engine plays.** `Link` returns a small record: the address, `Parts` (an HLS stream) and `Start` (from the answer).
  The player keeps one for the playing entry and one for the next. A file or original quality has `Parts` false and `Start` 0,
  so nothing below touches it.
- **Length.** With `Parts`, mpv's length is kept as "how much mpv has". `Duration` stays the library's. If the library has 0,
  `Duration` is `Start` plus mpv's.
- **Position.** `Start` is added to mpv's times and taken off seeks to mpv.
- **Seek.** With `Parts`, a time before `Start` or past what mpv has loads the track again from there. When mpv has the track to
  its end (within 1 s), a seek goes to mpv as today, so a drag to the very end still ends the track.
- **Loading again** uses `Load` with a "same play" flag. It then skips the end and start of the play in `PlayReporter`. The old
  sound stops at once.
  - It asks with `start` in whole seconds. A stream that starts there needs no seek, so it plays up to 1 s before the chosen
    time.
  - An answer with `start` 0 means that the stream begins at 0. It may still be growing (a copied track). See the next point.
  - It never asks for a time at or past the library's length: the latest is the length minus 1 s. So a drag to the end of a
    track that still converts plays the last second, and the track ends normally. With no length there is no limit.
  - A further drag while the link is on its way moves the target. When the link comes for another second, it asks once more. So
    turning the wheel over the bar does not start one conversion per step.
  - When the server is away, the retry and a press on Play keep the "same play" flag.
- **Pause and Play while a load waits** change what happens when it is ready, for every load: a drag, a takeover, a resume, a
  tune's start. Today a pause there is lost. The player shows what the user picked, in place of mpv's own state.
- **Waiting for a copied track.** With `Parts`, `Start` 0 and a chosen time over 0, the player reads the playlist before it gives
  the link to mpv. It goes on when the playlist has its end mark (`#EXT-X-ENDLIST`). Else it looks again after 0.5 s, on the
  player's clock.
  - Measured while building: in a playlist with no end mark, mpv can't seek past what it has read, also when the time is
    listed. Right after opening that is almost nothing, and it got stuck near the start. So waiting for the listed time, as `untilMade` does in Coral.Web, is not enough here.
  - A 3 hour MP3 took about 4 s to copy. A converted track with no library length waits for its whole conversion, because the
    server gives it no `start`.
  - Each look uses the newest target, so a further drag during the wait counts. Another track or load ends the wait.
  - A playlist that can't be read goes the same way as a link that can't be had: the error shows, and it tries again when the
    server is away.
  - This covers a drag, a tune's start, a takeover and a resume, as all of them go through `Load`. The track stays silent and
    the bar rests at the chosen time.
- **Starting far in** (takeover, resume, a tune of a mix) already goes through `Load`. It now asks with that `start`.
- **Repeat one.** While the stream has a `Start` over 0, mpv's own repeat is off and the next track stays out of
  mpv. At the end the player loads the track from 0, which is a new play as today. Repeat one off: the next track is lined up again.
- **The next track** is asked for with no `start`, so it stays gapless and starts at 0.
- `SayWhyItWaits` asks with the playing `start`. Without this it would begin a second conversion of the whole track.
- `WasCutOff` works for converted tracks as a result: it compares with the real length. `LoadFromCut` then asks with `start`.

No new locks: all of this runs on the UI thread, as today. No new UI and no copy. No server change.

## Files

- `src/clients/Coral.Desktop/Api/CoralApi.cs`
- `src/clients/Coral.Desktop/Playback/Player.cs`
- `src/clients/Coral.Desktop/Services/PackageCheck.cs` (only if the new parameter needs it)
- `tests/clients/Coral.Desktop.Tests/PlayerTests.cs`, and `Fakes.cs`, `UpdateTests.cs` for the new parameter

## Tests

Two tests in `PlayerTests`, with the fake engine: no waits and no sound.

1. **A converted track keeps its length, and a drag ahead plays there.** mpv reports 5 s and the length stays the library's. A
   drag to 150 s asks with `start` 150, and mpv's 1 s shows as 151. A drag back to 20 s asks with `start` 20. A drag to the
   end asks for its last second. The play is logged once. The next track starts at 0.
2. **A drag ahead in a copied track waits for the copy, and a pause holds.** The answer has `start` 0 and the playlist has no end mark.
   A drag to 150 s gives mpv nothing yet. Pause. The playlist gets its end mark and the fake clock moves on: mpv gets the link,
   seeks to 150 when the file has loaded, and stays paused.

Then I run `PlayerTests`, `PlayReportTests`, `RemoteControlTests`, `MediaSessionTests`, `MixTests`, `SeekBarTimeTests` and
`GuardSourceTests`. CI runs the whole suite.

By hand, with the released libmpv and no sound device, against the coral service (not committed):

- the table above again
- a drag when the server has the whole track
- a drag and a takeover far into a long MP3 while the server copies it (a scratch server with a 3 hour MP3 made by ffmpeg)
- a drag back, repeat one after a drag, and the change to the next track
- a takeover at 50 minutes
- original quality before and after, with the calls to mpv compared

Not checked: real sound, Windows and macOS. This box has none of them.

## Checked by hand

The built app with the 2.1.0-beta.4 libmpv, no screen and no sound device, against this branch's server with fresh conversions:

| What I did | What I saw |
|---|---|
| Play the 56 minute FLAC at 192 kbps | "-56:16" from the start, and it counts down |
| Drag to 90% | It played from 50:38 after 0.5 s, the same play |
| Drag, then pause at once | Still paused when loaded. Play went on from there |
| Drag back to 60 s | It played from 60 s |
| Drag to the very end | The last second loaded, then the next track from 0 |
| Repeat one, seek to 3373 s | No next track in mpv. At the end the track began again from 0 as a new play |
| Repeat one off after a seek | The next track was lined up again and played at the end |
| Takeover at 3000.6 s | It played from 3000 s |
| Takeover, or a tune's start, then pause at once | Still paused when loaded |
| A 3 hour MP3, drag to 10000 s while the server copies it | It waited about 3.7 s, then played from there. A pause in the wait held |
| 56 minute FLAC while it converts: seeks to just under mpv's length (at 5, 80 and 1095 s), then back to 5 s and ahead to 600 s | Each played from there |
| 3 hour MP3 in its first seconds: a seek to just under mpv's length (15 s) | It played on from there after up to 4.5 s, when mpv read the playlist again |
| Original quality: play, seek, drag to the end | The same calls to mpv as on main |

With the fake engine: the server goes away during a drag. The retry and a press on Play both went on with the same play.

## Open questions

None that stop the work. Two things I assumed:

- The length stays the library's when the conversion is done. mpv's exact one differs by under a second.
- After a drag the server runs two conversions of the track for a while. Coral.Web has the same effect.

## Size

About 120 lines of app code expected, nearly all in `Player.cs`.
