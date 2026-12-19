# 369. Play history: store how long each play lasted, and count only real plays

## Goal
The server stores how long each play was listened to. Most played albums, an artist's most played tracks and the
album recommendations then use only plays that count. The rule is Last.fm's: a play counts once the user has
listened to half the track or 4 minutes, whichever comes first. A play with no listened time (an older app, or a row
from before this task) counts, as today.

This is the server part. Web, Desktop and iOS send the listened time in their own tasks. Scrobbling is a later task.

## What changes

### Data
- `TrackPlay.ListenedSeconds` (`int?`, src/lib/Coral.Database.Models/TrackPlay.cs). Null means "not known".
- Migration `AddTrackPlayListenedSeconds` (`dotnet ef migrations add`). It adds the nullable column only. Existing
  rows stay null. No new index: `Id` is already the primary key.

### The rule, in one place
New `src/lib/Coral.Services/PlayCounting.cs` (static class):
- `MaxSeconds = 240`.
- `bool Counts(int? listenedSeconds, int durationSeconds)`: null counts, else
  `listened * 2 >= duration || listened >= 240`.
- `Expression<Func<TrackPlay, bool>> Counted`: the same test on `p.ListenedSeconds` and `p.Track.DurationInSeconds`,
  written with `*`, `>=` and `||` only, so EF turns it into SQL on SQLite (no `Math.Min`).
- A unit test runs the expression compiled and `Counts` over the same table of cases, so the two never drift.

### API
- `LogPlayRequest.Id` (`Guid?`, optional). Doc: "A GUID the app makes for this play. Send it to report the
  listened time later with PUT api/history/plays/{id}. A second POST with the same id changes nothing."
- `POST /api/history/plays`:
  - With an id: the play is stored with `Id = id` and `ListenedSeconds = 0`.
  - The same id again for the same user: nothing changes, no playback event, 204.
  - The id already used by another user's play: 409 ApiError. Two POSTs with the same id at the same time: the
    second insert fails on the primary key, the service reads the row again and answers as above.
  - Without an id: as today, `ListenedSeconds` stays null.
  - The playback event at the start of a track stays as it is.
- New `PUT /api/history/plays/{id}`, body `UpdatePlayRequest { int ListenedSeconds }`
  (src/lib/Coral.Dto/History/UpdatePlayRequest.cs). The total listened so far in that play.
  - Negative: 400 ApiError.
  - Not a play of this user: 404 ApiError.
  - Stored value = max(stored, sent). A lower or repeated value changes nothing. A value above the track's length
    is kept. 204 in every success case.
  - A play logged without an id (null) gets the sent value: it now reports its time.
- `HistoryService.UpdateListened(userId, playId, seconds)` returns `ListenedUpdate` (NotFound, Unchanged, Updated,
  Counted). No read-modify-write and no lock. Two PUTs at once stay correct because each write is one conditional
  SQL update (`ExecuteUpdateAsync`), and SQLite runs each statement on its own:
  1. Read the play's track length with `Id = id AND UserId = user`. No row: NotFound. The length never changes for
     the play, so the threshold `T = PlayCounting.Threshold(duration)` (min(duration / 2, 240), rounded up) is fixed.
  2. If `sent >= T`: `UPDATE ... SET ListenedSeconds = sent WHERE Id = id AND UserId = user AND
     (ListenedSeconds IS NULL OR ListenedSeconds < T)`. One row changed: this call made the play count. Result
     Counted, and the code calls `OnPlayCounted(playId)` (empty for now, with a comment) so the scrobbling task
     finds the play's start time and the moment it counted there. Only one caller can match this WHERE, so the hook
     runs exactly once per play. No event is raised in this task.
  3. Else, or when step 2 changed no row: `UPDATE ... SET ListenedSeconds = sent WHERE Id = id AND UserId = user
     AND (ListenedSeconds IS NULL OR ListenedSeconds < sent)`. One row: Updated. None: Unchanged.
  - `PlayCounting.Counts` uses the same `Threshold`, so the SQL and the code agree. A null row that gets its first
    value goes through the same steps (null is below every threshold).
- Controller descriptions for the three lists say they use plays that count.
- `VERSION` 1.1.0 → 1.2.0 (additions only, docs/versioning.md).
- Generated types: `openapi.json` from `dotnet build`, `bun generate-client` (Coral.Web `src/api/schema.d.ts`) and
  `generate-models.py` (Coral.Desktop `Models.g.cs`). iOS builds its client from openapi.json, nothing to commit.

### Use it
In `HistoryService`:
- `GetMostPlayedAlbums`: `.Where(PlayCounting.Counted)` before grouping.
- `GetMostPlayedTracksByArtist`: the same. `PlayCount` and `LastPlayedAt` come from counted plays only.
- `GetAlbumRecommendations`: the seed window (latest 500 plays) and the "already played" set use counted plays only.
  So an album the user only skipped through can still be recommended.
- `GetRecentlyPlayed`: unchanged, it uses every play.

### New copy (API errors)
- — → "Play not found."
- — → "listenedSeconds must be 0 or more." (same form as the existing "limit must be between 1 and 100")
- — → "This play id is in use."

## Files
- src/lib/Coral.Database.Models/TrackPlay.cs
- src/lib/Coral.Database/Migrations/<new migration> and the snapshot
- src/lib/Coral.Services/PlayCounting.cs (new)
- src/lib/Coral.Services/HistoryService.cs
- src/lib/Coral.Dto/History/LogPlayRequest.cs, UpdatePlayRequest.cs (new)
- src/server/Coral.Api/Controllers/HistoryController.cs
- src/server/Coral.Api/openapi.json, src/clients/Coral.Web/src/api/schema.d.ts,
  src/clients/Coral.Desktop/Api/Models.g.cs (generated)
- VERSION
- tests/lib/Coral.Services.Tests/HistoryServiceTests.cs, PlayCountingTests.cs (new)
- tests/lib/Coral.Api.Tests/HistoryControllerTests.cs (new: status codes and ApiError bodies)

## Tests
xUnit on the in-memory SQLite test database (`TransactionTestBase`), as the existing history tests.
- PlayCounting: a 200 s track at 99, 100, 101 s; a 600 s track at 239, 240, 241 s (the 4 minute limit); null counts;
  a 0 s track; the compiled expression agrees with `Counts` for every case.
- LogPlay with an id: stored with that id and 0. Same id twice: one row, one playback event. Without an id: null.
  Another user's id: conflict.
- UpdateListened: raises the value; a lower value after a higher one keeps the higher; the same value twice; above
  the track's length is kept; a null row gets the value; another user's play and an unknown id are NotFound;
  the result is Counted only on the call that crosses the threshold, and later higher values are Updated.
- Two PUTs at once: two `HistoryService`s on two DbContexts over one shared SQLite database (a temp file, since the
  test base's in-memory connection is per context), `Task.WhenAll` of a low and a high value, repeated 50 times on
  fresh plays. The stored value is always the higher one, and exactly one call per play returns Counted.
- Most played albums, an artist's most played tracks, album recommendations: each with a mix of counted, skipped
  and null plays. Skipped plays don't rank or seed; null and counted ones do. Recently played still lists a
  skipped play.
- Controller: 204 / 400 / 404 / 409 with the ApiError texts above.
- Then `dotnet build` and `dotnet test`, and a check against `.kiruna/scratch-api.sh` with curl: POST with an id,
  PUT a few values, GET most played before and after the play counts.

## Open questions (my choices)
- `ListenedSeconds` is a whole number (`int`). Apps round down. A fractional value in JSON answers 400.
- A track with no known length (0 s) counts as soon as it is logged. Last.fm also skips tracks under 30 s; the task's
  rule has no such limit, so I leave it out.
- Same id from another user answers 409. It only happens when an app reuses ids.
- Recommendations: a skipped album is not "played", so it can be recommended.
