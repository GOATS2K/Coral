# 578. iOS: the time left is right from the start of a track on mobile data, and dragging ahead works

## In the app now
The app on the simulator at 192 kbps, against the `coral` service with real music. That server converts a 5-minute
track in about 4 s, so a small proxy showed its playlists growing by 3 s of audio each second, like a slow server.

- "Luminosity" (FLAC, 4:39): the length said 0:10, then 0:24, 0:39 and 0:54. The screenshot shows 0:07 and -0:17.
- A drag to 70 % of the bar landed at 0:17 of 0:24. The right place is 3:15.
- "NQ State of Mind, Vol. 3" (AAC mix, 1:15:17), also at 192 kbps: the same, 0:10, 0:24, 0:39.
- Without the proxy, a 0:48 track said 0:05 for its first seconds. mpv reads the playlist again only every 5 s, so the
  fault shows on fast servers too.

The mix matters for the fix. The server never re-encodes MP3 and AAC. It copies them into HLS, and there it ignores
`start` (it answers 0). Copying a 75-minute mix took 1.0 to 1.4 s, so a start at a tune comes before that part is there.
The same track asked for as its stored file (`delivery=original`) has the same audio, its whole length at once, and
answered a range 80 MB in within 0.01 s.

## Goal
1. The length is the library's from the start and stays the same while a converted track loads.
2. A drag, the lock screen, +15 s, Play on or a tune to a part mpv doesn't have yet plays from there within a moment,
   with today's loading ring and glow. So does a track that starts far in.

## What changes
**The link** (`serverLink`, `fetchLink`)
- `fetchLink` takes the track and where it will play, and returns a small `TrackStream`: `url`, `start` (seconds of the track)
  and `grows` (HLS: the playlist can still be growing).
- A lossless track at a bitrate: HLS as today, with `start` when it plays from inside the track. `start` stays under the
  track's length, because the server ignores one past the end.
- A track with a known lossy codec at a bitrate: the stored file. So mixes seek at once and need no waiting. An unknown
  codec stays HLS, so a FLAC never goes out at full size on mobile data.
- Original quality: the same request as today. Downloads and files loaded ahead: no request, as today.

**The length**
- `.duration` from mpv sets `duration` as today, except when the stream `grows` and the library has a length.
- For a stream that grows, the player keeps mpv's value as "what mpv has" (`made`), for the seek check.
- Seek bar, time left, mini player, lock screen and repeat one's loop check already read `duration`.

**Positions**
- The player knows where the playing stream starts (its `start`, `streamStart` below, 0 for everything but a converted stream asked for
  further in). It is added to mpv's positions and taken off seeks, `start=` and `mpv.expect`.
- It takes effect when mpv gets the link. Positions that come before mpv's `fileLoaded` are from the stream before and
  are dropped, so the bar stays where the user let go.

**The seek**
- Inside what mpv has: an mpv seek, as today.
- Before `streamStart`, or past `made`, in a stream that grows: `load` the same track again at that time.
- A seek while a link loads: if the stream that comes doesn't fit the new time, the link is asked for again. The same
  check runs for a seek between the link and `fileLoaded`.

**The same play**
- `load`'s `takenOver` becomes `samePlay`: the play open now goes on, so nothing ends and nothing is logged. A load taken
  over from another device uses it too, and so do the retry and Play after a lost connection. `resume` ends any open play
  itself.
- The new load follows `wantsPlay`, so a pause holds. `loadedAt` stays, so Previous behaves as before.

**The next track**
- It is appended after the new load, asked for from 0. On `playlistPos` its own `TrackStream` takes over (`streamStart` 0).
- mpv opens it early, often while its playlist still grows. ffmpeg takes such a playlist for a live stream and starts three
  parts from its end, so the track began in the middle (found by QA; it was so before this task). mpv now gets
  `live_start_index=0`: every playlist starts at its first part.
- Repeat one loops inside mpv, which would go back to `streamStart`. While `streamStart` is above 0, mpv's loop is off
  and nothing is appended. At the end the player loads the track from 0 as a new play. This costs a short gap, once.
- A drag to the end, or +15 s near it, is a new load with about a second of audio left. mpv can go idle before the next
  track's link is there. Today `.idle` takes that for the end of the queue: it pauses at 0:00 (only with gapless off does
  it go on). In a stream that `grows`, `.idle` now loads the next track when there is one, the way gapless off does. It
  also does so when the next track was appended just after mpv went idle, since mpv doesn't start that by itself. The
  queue stops only after its last track. Repeat one loads the same track from 0 there. Other streams keep today's path.
  A pause holds there too.
- mpv calls a start past the last audio a broken file, so in a stream that `grows` a start is at most 1 s before the end.

No new UI and no new copy.

## Files
- `Coral/Player/Player+Engine.swift`: the link, `load`, the events.
- `Coral/Player/Player.swift`: `seek`, the state, `repeatMode`.
- `Coral/Player/MPV.swift`: `live_start_index`.
- `Coral/Player/Player+PlayOn.swift`: `resume`, and the reset on `mirror`, `halt` and sign-out.
- `Coral/Player/TrackStream.swift` (new): the `TrackStream` type and which delivery a track gets.
- `CoralTests/GrowingStreamTests.swift` (new); `PauseWhileLoadingTests.swift` for `fetchLink`'s new shape.

`Player.swift` is over 500 lines already. If it grows, `seek` moves to `Player+Engine.swift`.

## Tests
Four new unit tests. Real mpv, no audio device, and a tiny HTTP server in the test that serves a playlist without its end:
- The length stays the library's while the playlist grows.
- A seek past the converted part asks for a link with `start` and plays from there. The bar shows the time of the track,
  and no second play is logged. The same test then seeks to the end while the next track's link is held back: the next
  track starts from 0:00 when its link comes.
- A seek to the very end while paused shows no error and stays paused. Play goes on to the next track.
- The next track starts at 0:00 when mpv opens it with much of it made, but not all.

They wait on the player's state, with no fixed sleeps.

Run on this Mac: the new class, `PauseWhileLoadingTests`, `PlayReportTests`, `PlayerNowPlayingTests`,
`PlayerPausedTests`, `PlayerQueueTests`, `PositionThrottleTests`, `TracklistsTests`, the sign-out classes,
`PlaybackUITests` and `MixUITests`, and `scripts/lint.sh`. The pull request's checks run the rest.

By hand on the simulator, no sound, with and without the slow proxy, at 192 kbps:
- the length from the first second; a drag ahead; a drag back to before the stream's start
- a pause during the new load; a drag while the link loads
- a tune far into a mix; a track taken over from another device at 3:00
- a drag to the end and +15 s near it, while the track converts: the next track starts; on the last track it stops
- the next track after a drag plays without a gap from 0:00; repeat one after a drag
- the server's log: one play, and the seconds heard before and after the drag added up
- Original quality and a downloaded track: length, seek and the requests are as on main

## Open questions
None that stop the work. Assumed: playing the stored file for MP3 and AAC at a bitrate is fine, since the server sends the
same audio today.

## Size
About 95 lines of app code.

## Next tasks
None from here. The desktop app has the same fault and its own task.
