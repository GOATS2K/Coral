# 371. Coral.Desktop: report how long each play lasted

## Goal
Coral.Desktop tells the server how long each play was really heard, with the endpoints from #369:
`POST /api/history/plays` with a new `id`, then `PUT /api/history/plays/{id}` with `listenedSeconds`. The server
decides if the play counts (half the track or 4 minutes). No UI changes. Two log lines change (see Copy).

## What the server gives us (#369, merged)
- `LogPlayRequest.Id` (`Guid?`): a GUID the app makes. The same id twice changes nothing.
- `PUT api/history/plays/{id}`, body `UpdatePlayRequest { ListenedSeconds }`: the total so far. The server keeps
  max(stored, sent), so a repeated or lower value is harmless. 404 when the play is unknown.
- Both types are already in `src/clients/Coral.Desktop/Api/Models.g.cs`. Nothing is missing.

## What changes

### API client (`Api/CoralApi.cs`)
- `ICoralApi.LogPlay(Guid trackId, Guid? playlistId, CancellationToken ct)` gets a `Guid? playId` and sends it as
  `LogPlayRequest.Id`.
- New `ICoralApi.UpdatePlay(Guid playId, int listenedSeconds, CancellationToken ct)`:
  `PUT api/history/plays/{playId}` with `UpdatePlayRequest`.

### Measuring listened time: new `Playback/ListenedTime.cs`
A small class with no I/O, easy to test. It reads the engine's `time-pos` reports (`EngineEvent.TimePos`), which
only move while audio really plays:
- Each report adds `now - last` when that step is above 0 and at most 1 s. mpv reports many times a second while
  playing, so normal playback always adds.
- Any other step (a seek forward or back, a loop back to 0, a late report from before a seek) adds nothing and only
  moves `last`. So pauses, buffering and seeks never add time.
- `Seconds` = the total, rounded down to whole seconds (the server takes an int).
- `Reset()` at a new play.

### One play, one id: new `Playback/PlayReporter.cs`
Owns the current play: `record Play(Guid Id, Guid TrackId, int Threshold)`, its `ListenedTime`, the last seconds
sent, and whether the threshold report was sent. Everything runs on the UI thread, like the rest of `Player`, so
there is one owner and no lock.
- `Start(QueueItem item)`: ends the play before (see `End`), makes a new `Guid`, and sends
  `LogPlay(track, playlist, id)`. The POST task is kept; every PUT for this play awaits it first, so a PUT never
  reaches the server before its play.
- `Heard(double position)`: feeds `ListenedTime`. When the seconds first reach the threshold, it sends a PUT.
  Threshold = min(ceil(duration / 2), 240), the same formula as the server's `PlayCounting.Threshold`
  (copied with a comment that names it; the desktop doesn't reference Coral.Services).
- `Report()`: sends a PUT with the current seconds, if they are above the last value sent.
- `End()`: `Report()`, then forgets the play. Later time-pos reports go nowhere until the next `Start`.
- `EndNow(TimeSpan wait)`: for quitting. Sends the PUT on the thread pool and waits at most 500 ms.
- A failed POST or PUT is caught (`CoralApiException` and `OperationCanceledException`) and written to the log
  (lines in Copy below). It never touches the player state. After a failed POST the play's PUTs are
  skipped, since the server doesn't know the id.

### Where `Player.cs` calls it
| Moment | Today | After |
|---|---|---|
| A track starts (`Load` with `startAt <= 0`) | `LogPlay(item)` | `_plays.Start(item)` (ends the old play first) |
| Gapless change (`PlaylistPos`) | `LogPlay(next)` | `_plays.Start(next)`: the old play ended, so it reports, then the new one is logged |
| `TimePos` while playing here | moves `Position` | also `_plays.Heard(t.Seconds)` (not while `_awaitingFile`) |
| Pause (`EngineEvent.Pause(true)`) | sets `Paused` | also `_plays.Report()` |
| End of the queue (the `Idle` branch that pauses at the end) | pauses, `Position = 0` | also `_plays.End()` |
| Repeat one loops the file | nothing | a new play: see below |
| Another track (`Load`, `Next`, `Previous`, `Jump`, a More like this click) | — | covered by `Start` in `Load` |
| Load part-way (`startAt > 0`: carry on from another device, Play here) | no play logged | `_plays.End()` for the old one; no new play (as today) |
| Stop: `Halt()` (another device takes over, Play on) and `Reset()` (sign-out) | — | `_plays.End()` |
| A track that fails (`EndFile` with an error) | — | `_plays.End()` |

Repeat one: mpv loops the file itself (`loop-file`), so there is no track change. `Player` sees it as a `TimePos`
that drops back near 0 while `Repeat == One`, with no user seek since the last report (`Seek()` sets a flag that the
next report clears), and the last position within 2 s of the end. Then it calls `_plays.Start(Current)`: the old
play reports, and the loop is a new play with its own id.

Every play gets its own id: repeat one (above), the same track twice in a row (two `Load`s), and Previous to a
track that ended or was left (each is a `Load`, so `Start`). After the end of the queue the play has ended;
pressing Play again goes through `Load(i, 0)`, so it is a new play.

### Play on
- A device that mirrors another one never reports: `Handle` already returns early when `Remote` is set, so no
  `TimePos` reaches the reporter, and `Mirror` never calls `Load`.
- Playback moves away: `RemoteControl.EnterRemote` calls `Player.Halt()`, which now ends the play, so the old
  device reports what it played.
- The device that takes over carries on part-way (`Resume` → `Load(i, position)`). It logs no new play, as today,
  so the play is not counted twice. Its next track is a new play.

### Sign-out and quit
- `ShellViewModel.SignOutHere` calls `Player.EndPlay()` before `api.Logout()`, so the PUT still has a valid token.
  `Player.Reset()` ends the play too, for the sign-outs that don't log out first.
- `App.axaml.cs` `ShutdownRequested`: calls `player.EndPlayNow()` before the engine is disposed. It waits at most
  500 ms for the PUT. A play that reached the threshold was already reported then, so it counts in any case.

## Copy
Log lines only (the app log). Nothing on screen changes.
- `[Coral] couldn't log a play: {message}` → `[Coral] Play log failed for {trackId} ({message})`
- — → `[Coral] Play time report failed for {playId} ({message})`

## Files
- `src/clients/Coral.Desktop/Api/CoralApi.cs`: `LogPlay` with an id, new `UpdatePlay`.
- `src/clients/Coral.Desktop/Playback/ListenedTime.cs` (new).
- `src/clients/Coral.Desktop/Playback/PlayReporter.cs` (new).
- `src/clients/Coral.Desktop/Playback/Player.cs`: the calls in the table; the old `LogPlay` method goes.
- `src/clients/Coral.Desktop/ViewModels/ShellViewModel.cs`: end the play before logout.
- `src/clients/Coral.Desktop/App.axaml.cs`: end the play on quit.
- `tests/clients/Coral.Desktop.Tests/PlayReportTests.cs` (new, with `ListenedTimeTests`) and `PlayReportLiveTests.cs` (new);
  `PlayerTests.cs` and other tests that check `LogPlay` get the new argument.

## How I will test it
Unit tests in `tests/clients/Coral.Desktop.Tests`, with `FakeEngine`, `Make.Api()` (NSubstitute) and
`Player.Handle(new EngineEvent.TimePos(...))` steps of 0.25 s:
- Plain play: 10 s of reports, then pause: one PUT with 10.
- Pauses: play 5 s, pause, no reports for a while, play 5 s more, pause: PUTs 5 then 10.
- Seek forward: play 5 s, seek to 100, play 5 s, pause: 10.
- Seek back: play 20 s, seek to 2, play 5 s, pause: 25.
- A late report from before a seek adds nothing.
- Skip after 3 s: play 3 s, `Next()`: PUT 3 for the first play, then a POST with a new id for the next track.
- Threshold: a 200 s track sends a PUT with 100 as soon as 100 s are heard, once, then the end report.
  A 600 s track sends it at 240.
- Repeat one: play to the end, `TimePos` drops to 0: PUT for the first play, a new POST with another id. A seek
  back to 0 by the user with repeat one is not a new play.
- Same track twice, gapless change, Previous to the track before: each POST has a new id.
- Track end at the end of the queue: one end PUT.
- Play on: with `Remote` set, `TimePos` reports and `Mirror` send no POST or PUT. `Halt()` after playing 7 s sends
  PUT 7.
- `Resume` part-way sends no POST.
- A failing POST or PUT (the substitute throws `CoralApiException`) keeps playing: index, pause and engine calls
  are as without the failure. After a failed POST, no PUT.
- PUTs for a play wait for its POST (a POST task that is not done yet holds the PUT).
- `EndPlayNow` returns within 500 ms when the PUT hangs.

Then a check against a real server: `PlayReportLiveTests` (opt-in: `CORAL_LIVE_PLAYS=1` and
`KIRUNA_SERVICE_CORAL_URL`) plays two tracks of never-played albums through `Player` with the fake engine, skips
the first before its threshold and hears the second to its threshold. Most played albums then has the second album
and not the first. The box has no libmpv, so time-pos reports stand in for audio. The coral service runs a server
older than #369 (no PUT route), so the check runs against a scratch Coral.Api of this branch with `tests/Content`.

Run: `dotnet test tests/clients/Coral.Desktop.Tests`.

## Open questions (my assumptions)
- Previous that restarts the current track (`Position > 3`, `Seek(0)`) is a seek in the same play, not a new play.
  The task lists new plays for repeat one, the same track again and Previous to a track that ended or was left.
- The device that takes over part-way logs no play for that track, so its time on it is not reported. The old
  device reported its part. Sharing one play id across devices would need the hub to carry it, which #369 does not.
- Offline (downloaded tracks with no server): the POST fails and is logged, as today. No queue for later.
