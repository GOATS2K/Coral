# 520: Music you hear offline on the iPhone counts in your history when you're back online

## In the app now

Main 6e33cf63 on the task's simulator, against the coral service through a small proxy that can be cut. A temporary UI
test drove the app.

1. Downloaded "Search of the Miraculous" by Sorrow, then cut the server. The app showed "Offline".
2. Played the album. "Never Too Far" played to 0:11 and went on.
3. Brought the server back. Home showed "Back online".
4. Opened Playlists, Recently played. The album is not there. `GET api/history/recent` doesn't have it either. No play
   request came through the proxy after the server was back.

Checked on the coral service with curl:

| Request | Answer |
| --- | --- |
| A play from two days ago | 204, and Recently played shows that time |
| The same id again, with no time | 204, nothing changes |
| Its seconds, twice | 204, and it counts as one play |
| Seconds for an unknown play | 404 |
| A start time one hour ahead | 400 "The play time is in the future." |
| An unknown track | 404 |

## Goal

- A play the server didn't get is kept on the phone and sent when the server is back, with its start time, the seconds
  heard, its playlist and its seed.
- No play counts twice.
- No play is sent under another account.

## What changes

### 1. One list, one place that sends (`UnsentPlays`)

#504's build sent a play directly and kept it only after a failure, so there were two places that sent. Here every play
goes through the list:

- When a track starts, its play goes in the list and in the new table `unsent_play`. Then the list is sent.
- When more seconds are reported (at the threshold, on pause, at the end), the row gets the new seconds and the list is
  sent again. A play whose start was sent and whose seconds failed is kept this way too.
- A play leaves the list when the server has its start and its latest seconds.
- Online this gives the same requests as today. The row lives for a moment.
- `send` works through the list one play at a time, oldest first: `LogPlay`, then `UpdatePlay` when there are seconds. A
  second `send` waits for the first.

The table: the play's id, the request as JSON (track, start time, playlist, seed track or seed playlist) and the seconds.
The server takes one seed per play, so the request has the one that `APIPlaySink.request` picks today.

### 2. When it is sent

- With each new play and each report.
- When the server is back (`Reachability.backAgain`).
- At launch, when the saved rows are loaded, and after sign-in.

### 3. What an answer means

| Answer | The play |
| --- | --- |
| 204 | leaves the list |
| No network, a timeout, a 401 | stays, and `send` stops there |
| Another server error (500, 403) | stays, and `send` goes on with the next play, so one bad play never blocks the rest |
| 404, 409, or a 400 that stays | is dropped, with a line in the play log |

`APIError` gets `refused` for 400 and 409. Today they look like a server error.

### 4. The start time

- A play that started less than 10 s ago is sent with no time, as today. The server then uses its own clock.
- An older play is sent with its real start time.
- A start time ahead of the phone's clock (the clock was fast and is right again) is sent with no time, so as now.
- If the phone's clock is still fast, the phone can't see it. The server answers 400. The play is then sent once more
  with no time.

### 5. Never twice

The id is made when the track starts and is saved with the play. If an answer is lost, or Coral closes between the answer
and the delete, the same id is sent again and the server ignores it. The seconds are a total and only go up.

### 6. Whose plays

`AppModel` holds the list of the account on the phone. It is cleared together with the listening history (#504), in the
same transaction and under the same mark, so a launch after a close in between finishes it.

| | The unsent plays |
| --- | --- |
| **Sign out, the server answers** | sent in the background, then the session ends |
| **Sign out, no answer** | tried in the background, then lost |
| **A 401, then the same account** | kept, and sent after sign-in |
| **A 401, then another account** | deleted before its session starts |

- The sign-in page never waits. The sending runs in the "sign out" background work that exists, before `logout`.
- At Sign out the old list is cut off from the database and the app makes a new one. The old list goes on in memory with
  the old session's client. A late failure stays in it and never reaches the next user's list.
- Rows that are still loading at Sign out are dropped, with the check the history has (`listening.clears`).
- After Sign out, closing Coral before the sending ends loses what was left.

### Copy

No change.

### Stays as it is

- The server. It has every endpoint this needs, and the app's generated client has them too.
- The server scrobbles to Last.fm only plays that started in the last 5 minutes. Older ones go in the history only.
- If iOS closes Coral during a track, the seconds since the last report are missing.

## Files (`src/clients/Coral.iOS`)

| File | Change |
| --- | --- |
| `Coral/App/UnsentPlays.swift` | new: the list, `send` and the start time rule |
| `Coral/App/LibraryStore.swift` | the table, two changes (save, remove), loading, and the delete in `clearHistory` |
| `Coral/App/AppModel.swift` | holds the list, and sends at launch, sign-in, back online and Sign out |
| `Coral/Player/PlayReport.swift` | `APIPlaySink` hands its play to the list and no longer sends |
| `Coral/Player/Player.swift` | gives the sink the list |
| `Coral/API/CoralAPI.swift` | `APIError.refused` |
| `CoralTests/UnsentPlaysTests.swift` | new |
| `CoralTests/SignOutTestCase.swift` | the fake server also keeps request bodies and can fail like a lost network |

`PlayReport` and its tests stay as they are. A new table needs no migration (`CREATE TABLE IF NOT EXISTS`).

## Tests

Unit tests on the fake server of `SignOutTestCase`. The first one fails on main.

- **Offline:** a play made offline is sent when the server is back, with its id, start time, seconds and playlist. The
  same for a seed track and for a seed playlist. Three plays go oldest first.
- **Seconds only:** the start is sent and the seconds fail. They are sent later.
- **Relaunch:** kept plays are sent at the next launch.
- **Never twice:** the answer to `LogPlay` is lost, so the same id goes again. Two sends at once send a play once.
- **More heard while it is being sent:** the last seconds arrive.
- **Answers:** 404 and 409 drop the play. A 500 on one play still sends the next one and keeps the first.
- **Start time:** a new play has no time. A future one has no time. A 400 is followed by one try with no time.
- **Sign out:** plays go before `Logout`, and `app.api` is nil at once. With no answer the rows are gone, and the next user
  sends nothing. A failure that comes after the next sign-in stays out of the new list.
- **A 401:** the same account sends them. Another account sends nothing, and the table is empty.

Then:
- The temporary UI test of this plan again: the album must be in Recently played, and on the server with the time it
  started. It runs once more with Sign out after "Back online". It stays out of the repo, because the unit tests cover
  the same paths in seconds.
- All unit tests, `scripts/lint.sh`, and the classes `PlaybackUITests`, `OfflineUITests`, `SignOutUITests` and
  `SessionUITests`. The new unit tests run three times.

## Size

About 130 lines of app code: `UnsentPlays` 80, `LibraryStore` 20, `AppModel` 20, the rest 10. Without tests.
As built: 187 lines added and 40 removed.

## Open questions

None stop the work. Two assumptions:

1. **No limit on number or age.** A play is a small row, and the server takes any past time.
2. **Every play is saved when it starts**, also online. It costs two or three small writes per track, off the main thread.
   In return there is one place that sends, and a play survives when iOS closes Coral during a request.
