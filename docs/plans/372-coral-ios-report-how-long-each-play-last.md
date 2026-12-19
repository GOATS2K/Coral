# 372. Coral.iOS: report how long each play lasted

## Goal
The iPhone app tells the server how long the user really listened in each play, so the server (task 369) can count
only real plays: half the track or 4 minutes, whichever comes first. The app only measures and reports seconds. The
server applies the rule. No UI changes.

## What the server gives (merged in #369, used as is)
- `POST /api/history/plays` (`LogPlay`) with `LogPlayRequest { trackId, playlistId, playedAt, id }`. With an `id`
  the play starts at 0 listened seconds. The same id again changes nothing (204).
- `PUT /api/history/plays/{id}` (`UpdatePlay`) with `UpdatePlayRequest { listenedSeconds }`: the total so far. The
  stored value never goes down. 404 if the play is not this user's.
- Threshold `T = min(ceil(duration / 2), 240)` (`PlayCounting.Threshold`).

Nothing is missing on the server.

## What changes

### API client
- `openapi/openapi-generator-config.yaml`: add `UpdatePlay` to `filter.operations`.
- Run `scripts/generate-client.sh` from the repo's `openapi.json`. The checked-in `Coral/API/Generated` is older than
  #369 (`LogPlayRequest` has no `id` yet), so this also adds `id`. Commit the files as the script writes them.

### Measuring listened time: `Coral/Player/PlayReport.swift` (new)
- `struct ListenedClock` (pure, unit-tested). It is fed mpv's `time-pos` samples:
  - It adds `t - last` when that is above 0 and at most 5 s, and only while the player plays (not paused, not
    `waiting` after a load or seek).
  - A seek, a load or a loop clears `last`, so the jump is never added. The next sample sets `last` again.
  - Backward steps are never added. The 5 s cap is a guard against a jump that no reset caught.
  - Pauses and buffering add nothing because `time-pos` does not move.
- `final class PlayReport` (one per play, `@MainActor`): the play's `UUID`, track, playlist, its clock, the last
  seconds sent, and whether the threshold report went out.
  - `start()`: POST with the new id.
  - `report()`: PUT `Int(seconds)` rounded down, only when it is above the last value sent.
  - Requests of one play run one after the other (each waits for the one before), so a PUT never reaches the server
    before its POST. If the POST failed, the PUTs of that play are skipped (the server has no such play).
  - Every request runs inside `UIApplication.beginBackgroundTask`, so a report on pause with the screen locked still
    goes out before iOS suspends the app. When iOS's time for it runs out
    first (a slow server), the request is cancelled and the task ends, so iOS never kills the app for it.
  - A failure goes to `PlayLog.add` and `console` and nothing else. Playback never waits for a report.
- The sender is a small protocol (`PlaySink`: `log(id:item:)` and `update(id:seconds:)`). The app's sink calls the API
  through `app.api.run`. Tests use a fake sink that records the calls.

### Player wiring: `Coral/Player/Player.swift`
- `logPlay(_:)` becomes `startPlay(_:)`: it ends the play before (with a final report) and starts a new
  `PlayReport` with a new GUID. Called at the same places as today: `load` when `start == 0`, and `.playlistPos`
  for a gapless change.
- `.timePos`: feeds the current play's clock (raw `t`, before the quarter-second throttle of `position`). When the
  seconds first reach `T`, it reports once.
- The four moments:
  1. Threshold: above.
  2. Pause: `.pause(true)` from mpv (the button, the lock screen, a call, unplugged headphones).
  3. The track ends: gapless change (`.playlistPos`), end of the queue (`.idle`), a track that cannot play
     (`.endFile` with an error), and a repeat one loop.
  4. The user leaves: every `load` of another play (Next, Previous, a tap in the queue, a new queue, a
     recommendation, Shuffle all), and `halt()` (stopped by another device).
- `seek(to:)` clears the clock's `last`. Seeks forward and back add nothing.
- Repeat one: mpv loops the file itself (`loop-file inf`), with no new file and no playlist change. When repeat is
  One and `time-pos` jumps back from near the end to near the start with no seek from the user, the play ends and a
  new play (new GUID, new POST) starts. I will check by experiment which mpv events a loop sends, and adjust the test
  to what mpv really does.
- Every play gets its own id: each `startPlay` makes a new `UUID`, so the same track twice in a row, a repeat one
  loop and Previous to a track that ended or was left are separate plays.

### Play on
- A mirroring iPhone reports nothing: `handle` already ignores mpv events while `isRemote`, `mirror` never calls
  `startPlay`, and `send(...)` returns before `load` for remote controls.
- Playback moves away: `halt()` reports the current play's seconds and ends it.
- Playback moves here mid-track (`resume` with a position above 0): as today, no new play is logged (it was logged on
  the other device), so this iPhone reports nothing until the next track. See open question 1.

### Offline
- Unchanged: `logPlay` already fails offline and nothing is queued. A play whose POST failed sends no PUTs. Syncing
  offline plays is a separate feature.

## Files
- `src/clients/Coral.iOS/openapi/openapi-generator-config.yaml`
- `src/clients/Coral.iOS/Coral/API/Generated/*` (regenerated)
- `src/clients/Coral.iOS/Coral/Player/PlayReport.swift` (new)
- `src/clients/Coral.iOS/Coral/Player/Player.swift`
- `src/clients/Coral.iOS/CoralTests/PlayReportTests.swift` (new)
- `src/clients/Coral.iOS/README.md` only if a note is worth keeping.

`xcodegen generate` after adding the files (the project is generated).

## How I will test it

### Unit tests (`CoralTests/PlayReportTests.swift`, fake data)
`ListenedClock` on its own, and a `Player` with no `AppModel` and a fake `PlaySink` (set through `Player.playSink`),
driven by DEBUG-only `handleForTesting(_ event: MPV.Event)`, which feeds mpv events, and `setLoadedForTesting`, which
sets mpv's playlist for a gapless change. Cases:
- Play 10 s, pause 30 s (no samples), play 5 s: one PUT of 10 on pause, then 15 on Next.
- Seek forward 60 s after 5 s, play 5 s: 10. Seek back to 0 after 20 s, play 5 s: 25.
- Skip after 3 s: POST A, PUT A 3, POST B with another id.
- The threshold: a 200 s track sends 100 once when it gets there, and the final value when it ends.
- Repeat one: a loop ends the play with its seconds and starts a new id. Next under repeat one also starts a new id.
- The same track twice in a row, and Previous back to a track that was left: two different ids.
- Gapless change: the old play gets its final seconds, the new one a POST.
- End of the queue (`.idle`): the last play gets its final seconds.
- `halt()`: reports and ends the play. While `isRemote`, events send nothing; `mirror` sends nothing.
- A POST that fails: no PUTs for that play, and the player state (index, paused, position) is the same as with a sink
  that works.

### On the simulator with the real server
- Debug build, launched signed in with `scripts/test-server.sh`'s `kiruna-simctl` line, plus `--env MPV_AO=null`.
- Play an album of the coral service: skip one track after 3 s, pause and resume, seek forward and back, set repeat
  one on a short track and let it loop, send the app to the background (open Settings) and let a track pass its
  threshold there.
- Read the app's `playLog` lines and console for each POST and PUT, their ids and seconds, and 204s.
- Check on the server that the counted plays count: `GET /api/history/albums/most-played` and `GET /api/history/artists/{artistId}/tracks`
  include the tracks that passed the threshold, and leave out the one skipped after 3 s.
- The simulator has no lock screen command, so "screen locked" is checked as "in the background". The
  `beginBackgroundTask` wrapper is what keeps a locked phone sending.
- Run the existing `CoralTests` to see nothing else broke.

## Open questions (with what I will do unless told otherwise)
1. Taking over mid-track (Play on, TakeOver or Play here at a position above 0): today no play is logged on the new
   device, because the old one logged it. The new device does not know that play's id, so its listened seconds for
   the rest of that track are not reported. I will keep this. The old device reports what it played. A fix needs the
   play id in the hub's state, which is a server change.
2. Previous more than 3 s into a track seeks back to 0 on the same track. I treat that as a seek in the same play
   (no new id). Previous to the track before, or to a track that ended, is a new play.
3. The app being killed: nothing is sent at that moment. The threshold report already made the play count, so only
   the seconds after it are lost.
