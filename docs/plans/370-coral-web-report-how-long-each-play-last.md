# 370. Coral.Web: report how long each play lasted

## Goal
Coral.Web tells the server how long each play was really heard, with the endpoints from #369:
`POST /api/history/plays` with a new `id` when the track starts, then `PUT /api/history/plays/{id}` with
`listenedSeconds`. The server decides if the play counts (half the track or 4 minutes). The old client rule
(30 s or half the track before the POST) goes. No UI changes. Two console lines change (see Copy).

## What the server gives us (#369, merged)
- `LogPlayRequest.id` (uuid, optional): a GUID the app makes. The same id twice changes nothing.
- `PUT /api/history/plays/{id}`, body `UpdatePlayRequest { listenedSeconds }`: the total so far. The server keeps
  max(stored, sent), so a repeated or lower value is harmless. 404 when the play is unknown.
- Both are in `src/api/schema.d.ts` already. Nothing is missing.
- The coral service (`http://coral:5000`) already answers the PUT (checked: 404 "Play not found." for an unknown id),
  so the e2e run against real music can use it.

## What changes

### Measuring listened time: new `src/player/listened.ts`
No Jotai or DOM imports, so the bun unit tests can load it.
- `ListenedTime` takes the audio element's time (`audio.currentTime`, not the track-relative position, so it is
  the same on the gapless path, hls.js and native HLS):
  - `heard(t)`: adds `t - last` when that step is above 0 and below 1.5 s (timeupdate fires about 4 times a second
    while playing). Any other step (a seek, a loop back to 0, a late report) adds nothing and only moves `last`.
    So pauses, buffering and seeks never add time. The same rule `played` uses today for Previous.
  - `jump()`: on the element's `seeking` event, forgets `last`. A short seek forward (under 1.5 s) then adds nothing.
  - `split(at)`: a gapless join at element time `at`. The part of the last step after `at` is taken off this play
    and returned, so the next play starts with it. The join is measured as heard.
  - `seconds`: the total, rounded down (the server takes an int).
- `threshold(duration)` = min(ceil(duration / 2), 240), the same formula as the server's `PlayCounting.Threshold`
  (copied with a comment that names it). Used only to know when to send the threshold report.

### One play, one id: new `src/player/plays.ts`
Also free of Jotai and DOM: it gets its two requests and `uuid` passed in, so the unit tests can drive it.
- `start(trackId, playlistId, duration)`: ends the play before (see `end`), makes a new id, sends the POST. The POST
  promise is kept; each PUT of this play waits for it, so a PUT never reaches the server before its play. A
  successful POST still calls `playLogged()` (the history and most played lists go stale, as today).
- `heard(t)`, `jump()`, `split(at)`: pass to the play's `ListenedTime`. When the seconds first reach the threshold,
  it sends a PUT (so the play counts even if the tab is then closed).
- `report()`: sends a PUT with the current seconds when they are above the last value sent.
- `end()`: `report()`, then forgets the play. Later time reports go nowhere until the next `start`.
- A failed POST or PUT is caught and logged with `console.info` (lines in Copy). It never touches the player. After
  a failed POST the play's PUTs are skipped, since the server doesn't know the id.

### Where `engine.ts` calls it
Only the tab that plays the audio (`localPlayer`) ever starts a play. A mirror never loads audio, so it never
reports.

| Moment | Today | After |
|---|---|---|
| A track loads from its start (`load` with `at = 0`, not a relink) | nothing | the old play ends (reports). This entry may start a play. |
| The audio starts (`playing`) and this entry may start a play | nothing | `start(...)`: POST with a new id |
| `timeupdate` | `logPlay` after 30 s or half the track | `heard(audio.currentTime)`; the `logPlay` rule goes |
| `seeking` | — | `jump()` |
| `seeked` | — | `heard(audio.currentTime)`: the count goes on from where the seek landed |
| Pause (`pause` event; also fires when the audio ends) | — | `heard(audio.currentTime)`, then `report()` |
| Gapless join (`advance`) | `logged = null` | `split(offset)` ends the old play (reports), then `start` for the new entry with the split part |
| Repeat one, hls.js path (`next(true)` seeks to 0) | seek 0 | the play ends, and the next `playing` or the next time step starts a new one |
| Repeat one, gapless path | `advance` with the same entry | like a gapless join: a new play |
| End of the queue (`next(true)` pauses at 0) | pause | the play ends. Play again starts a new play |
| Another track (`playIndex`, `next`, `previous` to the track before, More like this, a removed entry) | — | covered by `load` |
| Part-way load (`at > 0`: Play on take over, Play here) | no play | the old play ends; no new play for this entry (as Coral.Desktop, #371) |
| Relink (the stream was gone, same track again) | — | the play goes on (no end, no new id) |
| Stop: `release()` (another device plays now), `stop()` | — | the play ends: the old device reports what it played |
| Sign-out (`Settings.signOut`) | logout, then `engine.reset()` | `await engine.endPlay()` before the logout, so the PUT still has the cookie |
| The tab closes (`pagehide`) | — | `heard(audio.currentTime)`, then `report()` with `keepalive: true`, so the request outlives the page |
| A track that fails (`cantPlay`) | — | the play ends |

Every end of a play first reads the element's time once more (`heard(audio.currentTime)`), since timeupdate comes
only 4 times a second: without it a skip at 3.0 s reported 2. `load` ends the old play before it detaches the audio.
A play's count starts at the element's time on `playing`. Sign-out waits at most 1 s for the last report
(`engine.finishPlay()`).

The engine's `timeupdate` listener runs before the gapless pipeline's, so at a join the old play may have heard a
little past the next track's start. `split(offset)` moves that part to the new play. `Gapless` passes the offset to
`onAdvance(item, offset)` (one argument added in `gapless.ts`).

Every play gets its own id: repeat one (above), the same track twice in a row (two loads), and Previous to a track
before (a load). Previous that only restarts the current track (`played >= 3`, a seek to 0) stays the same play.
After the end of the queue the play has ended, so Previous or Play there starts a new one.

`logged` and `logPlay` go. All PUTs send `keepalive: true` (openapi-fetch passes it to `fetch`), so the reports at
a track change and on close are not cut off by the page going away.

## Copy
Console lines only. Nothing on screen changes.
- `[player] logPlay failed` → `[player] Play log failed`
- — → `[player] Play time report failed`

## Files
- `src/clients/Coral.Web/src/player/listened.ts` (new)
- `src/clients/Coral.Web/src/player/plays.ts` (new)
- `src/clients/Coral.Web/src/player/engine.ts`: the calls in the table; `logPlay` goes; `endPlay()` exported.
- `src/clients/Coral.Web/src/player/gapless.ts`: `onAdvance(item, offset)`.
- `src/clients/Coral.Web/src/pages/Settings.tsx`: `await engine.endPlay()` before logout.
- `src/clients/Coral.Web/e2e/mock-api.ts`: the PUT route, and `server.plays` records each POST and PUT.
- `src/clients/Coral.Web/e2e/plays.spec.ts` (new).
- `tests/clients/Coral.Web.Tests/plays.test.ts` (new, with the `ListenedTime` tests).

Two fixes for CI failures on this branch's PR (both from merged work; the user asked to fix them here):
- `src/clients/Coral.Web/e2e/gapless.spec.ts`: "a next track that fails leaves the playing one alone" polled the
  position, which goes back to 0 when the queue ends, so on a busy machine it missed t2 past 1.5 s. It now checks the
  largest position t2 reached.
- `src/clients/Coral.Desktop/Playback/PlayReporter.cs` (#371): `EndNow` sent the quit report with `Task.Run(...)
  .Wait(wait)`. On a busy CI runner the other thread didn't reach the request within the wait, so nothing was sent
  and `PlayReportTests.QuittingWaitsAtMostTheGivenTime` failed. The request now starts on the calling thread (with no
  synchronization context) before the wait. No lock.

## How I will test it
Unit tests (`bun run test`), with steps of 0.25 s fed to `ListenedTime` and `plays.ts` with fake requests:
- Plain play of 10 s, then pause: one PUT with 10.
- Pauses: 5 s, pause, a long gap with no reports, 5 s more, pause: PUTs 5 then 10.
- Seek forward: 5 s, seek to 100, 5 s, pause: 10. A short seek forward (1 s) adds nothing.
- Seek back: 20 s, seek to 2, 5 s, pause: 25.
- Skip after 3 s: the play ends with PUT 3, then a POST with a new id.
- Threshold: a 200 s track sends PUT 100 when 100 s are heard, once. A 600 s track sends it at 240.
- Repeat one: play to the end, the time drops to 0: PUT for the first play, a POST with another id.
- Gapless join: the step that crosses the offset is split; the two plays add up to the time heard.
- A failing POST: no PUTs for that play. A failing PUT: logged, the next report is still sent.
- A PUT waits for its play's POST.

Browser tests (`e2e/plays.spec.ts`, mocked API, phone and desktop, assertions that retry). Each pause, seek or skip
waits inside the page until the element reaches a set time and acts at once (`engineAt`), so the seconds are exact:
- Play a track: a POST with an id comes when it starts. Pause at 1.3 s: PUT 1. Play on, pause at 3.1 s: PUT 3.
- Half the 4 s track while it plays: PUT 2, then PUT 4 at its end.
- Seeks: 1.6 s, back to 0, 1.6 s, forward to 3, pause at 3.3: PUT 3.
- Skip at 3.1 s: PUT 3, and the next track's POST with a new id.
- Repeat one: each loop is a POST with its own id.
- A gapless run (the `gaplessTracks` fixtures): one POST per track as heard, and each PUT is about the track's
  length.
- The same track twice in a row: two ids.
- A mirror (`isRemote` set, as `playOn.spec.ts` does): no POST or PUT. `release()` after playing: the PUT comes.
- The PUT failing (`server.fail`) does not stop playback: the position still moves and the next track plays.
- `CORAL_E2E=coral bun run e2e plays` runs the same checks on the coral service's real music.

Then `bunx eslint .` and the full `bun run e2e`.

## Open questions (my assumptions)
- Previous that restarts the current track (played 3 s or more) is a seek in the same play. The task's new plays
  are repeat one, the same track again, and Previous to a track that ended or was left.
- Part-way loads (Play on take over, Play here) log no play, as on Coral.Desktop, so a play is never counted on two
  devices. The device that gave up playback has reported its part.
- Offline: a failed POST is logged and its play is not reported. No queue for later.
