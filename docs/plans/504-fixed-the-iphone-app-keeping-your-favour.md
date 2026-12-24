# 504: Sign out clears the listening history, and a stopped download stays off the lock screen (iPhone app)

## In the app now

Main e331f378 on the task's simulator, against the coral service. Temporary tests drove the app.

1. **The next user sees the last user's artists.** As `kiruna`: played Untrue by Burial for some seconds, then Sign out.
   Signed in as `bo`, who had never played anything. Home's Favourites showed Burial.
2. **Search has the same fault.** `bo`'s Search page listed "Untrue" under Recent. `kiruna` had opened it.
3. **The Live Activity comes back.** In a unit test the cover took 2 s to answer and Sign out came after 0.5 s. Three
   seconds later there was an active Live Activity for the deleted download.
4. **The new user's queue is lost.** In a unit test the delete was still running, and the new user had one download in
   the queue. After a new start the queue was empty.
5. **The large logo covers the form.** With Reduce Motion on, tapped "Use a username and password". The first picture and
   the one after 0.17 s show the large logo and "Coral" over the address and Sign in. After 0.34 s they were gone.

From the code:
- A play that can't be sent is dropped. The app keeps no list of unsent plays, so music heard offline never reaches the
  server. It counts only in the phone's own history.
- `LiveDownloads.refresh()` has the same gap as `wake()`, and cancelling the ticker doesn't stop it.

## Goal

- Sign out clears the listening history and the recent searches on the phone. Another account never sees them.
- Plays the server doesn't have are sent first when it answers.
- Signing in brings back what the server knows.
- After Sign out no Live Activity appears.
- A download queued during the delete is still there after a new start.
- With Reduce Motion the sign-in form is never covered.

## What changes

### 1. Whose data is on the phone (`PhoneAccount`)

`DownloadsAccount` becomes `PhoneAccount` and moves to `Coral/App`. It keeps the user id, the check for another account
and the marks. The saved keys stay the same, so an updated app still knows its account. `AppModel.start` asks it once and
then clears both the downloads and the history.

| | Downloads | Listening history, recent searches, unsent plays |
| --- | --- | --- |
| Sign out | deleted (as today) | cleared |
| A 401, then the same account | kept | kept |
| A 401, then another account | deleted before its session starts | cleared before its session starts |

### 2. Clearing the history

- `Listening.clear()` empties the memory at once and deletes the rows off the main thread. Favourites, Not played yet, New
  to you, "Your most played" on artist pages and the Recently played sort all come from it.
- The old `history` setting of early versions goes too, so it can't be imported later.
- A saved history that is still loading at Sign out is dropped.
- A mark is saved before the clear and removed after it. A launch that finds the mark clears first. The mark is separate
  from the downloads' mark, because "Remove all downloads" must keep the history.
- The Recently played page already comes from the server.

### 3. Plays the server doesn't have

- A play that can't be sent (no network, a server error, a 401) is kept in a new table, `unsent_play`, in the app's
  database: its id, track, start time, source and seconds heard. If the server refuses it for good (400, 404, 409), it is
  dropped.
- Kept plays are sent when the server is back, after a library load, and at Sign out before `logout`. The server ignores
  an id it already has, so sending twice is harmless. I checked this, and a late `playedAt`, on the coral service.
- **Sign out when the server answers:** the plays are sent, then the session ends. The sign-in page shows at once, as today.
- **Sign out when it doesn't answer:** the app tries once in the background and stops at the first failure. Those plays are
  then lost, because they belong to an account that has left the phone.
- **A 401:** they stay for the same account and are sent when it signs in again.
- Each account has its own list. A late failure after Sign out never lands in the new user's list.

### 4. Signing in brings the history back

- `PhoneAccount` marks that the history must be fetched when an account starts with none (after Sign out, for another
  account, on a new phone). After the library load the app fetches it in the background. The mark goes when it is saved,
  so a closed app tries again at the next launch.
- It uses endpoints the server already has. `MostPlayedAlbums` and `MostPlayedArtistTracks` are new in the app's generated
  client:
  1. `RecentlyPlayed` (100): played albums and when, and the last album.
  2. `MostPlayedAlbums` (100): more played albums.
  3. `MostPlayedArtistTracks` for up to 30 artists of those albums, four at a time: play counts for songs and artists.
- An album with no counted plays counts as one play for itself and its artists ("Various Artists" excepted). Burial in the
  test above then comes back.
- Plays made meanwhile are kept: for each count the higher number wins. The rows are written in one step.
- A Sign out meanwhile drops the answer.

**Missing on the server:** a list of the most played artists. So the result is close, but not exact:
- The server counts a play after half the track or 4 minutes. The phone counts every start. The order can change.
- "Not played yet" can show an album that was played long ago, beyond the 100 recent and 100 most played.
- An artist heard only on compilations or in playlists can be missing.

No server change here. A "most played artists" endpoint could be its own task.

### 5. Live Activity

- `wake()` stops after `await state()` when its task is cancelled.
- `refresh()` compares a counter that `endNow()` raises, and sends nothing when it changed.
- A cover that arrives after the end is not kept.

### 6. The new user's download queue

It is a small change, so it is in.

- The delete first removes the rows (fast), then the files (slow, outside the store's queue). Today the files go first, and
  the new user's rows wait behind them.
- When the rows are gone, the mark changes from "rows and files" to "files only". A launch with "files only" deletes the
  files and keeps the rows. New transfers already wait for the delete, so every file there is an old one.
- Files are then matched by their Guid name alone, since the rows are gone. The server's ids are always Guids.

### 7. Sign-in header with Reduce Motion

With Reduce Motion the large header goes at once, and the small one still fades in where nothing is under it. Without
Reduce Motion nothing changes. The way back (small to large) stays as it is: the small header doesn't reach the form.

### 8. Found while building

- **A new database could fail to open.** The downloads and the library open it at the same moment. On a new phone the second
  one could get "database is locked" and then save nothing until the next launch. The new tests ran into it. It now tries
  again for up to 5 s.
- **Newer server fields.** Making the client again also brings the fields the server got since the last time (an album's
  track and disc count, its label, how a music folder names albums, a stream's start). Those that the server always sends
  are on the script's list of optional fields. Else the albums saved on the phone and the answers of an older server
  couldn't be read. The app doesn't use them yet.
- `APIError.refused` (400 and 409) is new, so a play that is refused for good can be told from a server error.

### Copy

No change. The question at Sign out stays as #488 made it.

## Files (`src/clients/Coral.iOS`)

| File | Change |
| --- | --- |
| `Coral/App/PhoneAccount.swift` | from `Coral/Player/DownloadsAccount.swift`, with the new marks |
| `Coral/App/AppModel.swift` | the order at Sign out, 401, sign-in and launch |
| `Coral/App/Listening.swift`, `Catalog.swift` | `clear()`, taking the server's history, the Recently played sort |
| `Coral/App/ListeningRestore.swift` | new: fetches the history and builds it (a plain function) |
| `Coral/App/UnsentPlays.swift` | new: one session's unsent plays |
| `Coral/App/LibraryStore.swift`, `LibraryImport.swift` | `unsent_play`, clearing, writing the fetched history |
| `Coral/App/SearchModels.swift` | clears the recent searches |
| `Coral/Player/PlayReport.swift`, `Player.swift` | hands over a play that can't be sent |
| `Coral/Player/LiveDownloads.swift` | the two checks |
| `Coral/Player/Downloads.swift`, `DownloadStore.swift` | rows first, then files, and the two steps of the mark |
| `Coral/UI/SignInView.swift` | the header's transition |
| `Coral/UI/HubView.swift` | "Not played yet" is picked again when the history comes back |
| `Coral/App/Database.swift` | a new database that both stores open at once |
| `Coral/API/CoralAPI.swift` | `APIError.refused` |
| `openapi/openapi-generator-config.yaml`, `scripts/generate-client.sh`, `Coral/API/Generated` | the two operations, and the optional fields |
| `CoralTests/SignOutTestCase.swift`, `SignOutHistoryTests.swift`, `SignInHeaderTests.swift` | new: the shared fake server and app, and the tests |

## Tests

Unit tests with the fake server of `SignOutTests`. The first ones of each group fail on main.

- **History:** Sign out empties the lists, the rows and the recent searches. Another user after a 401 finds none. The same
  user after a 401 finds all. A Sign out during the launch's load leaves nothing. A launch with the mark clears first.
  "Remove all downloads" keeps the history. An updated app keeps its account and history.
- **Unsent plays:** a play made offline is sent before `logout`, with its start time and seconds. With no answer it is gone,
  and the next user's list is empty. After a 401 the same user's play is sent. A 404 drops it. It survives a relaunch.
- **Fetching:** the history built from fixed answers. Plays made meanwhile stay. A Sign out during the fetch changes
  nothing. A failed fetch runs again at the next launch.
- **Live Activity:** Sign out while a cover loads leaves none, for `wake()` and for `refresh()`.
- **Queue:** the new user's download is there after a close during the delete, and the old files are gone. Closed before
  the rows were gone: the old rows go.
- **Sign-in header:** with Reduce Motion, no picture taken after the form has moved has the logo over it.
- **Database:** two stores open a new database at the same moment, 25 times, and both save.

UI test in `SignOutUITests`: play, sign out, sign in as a second user, and Favourites and Search's Recent are empty. Sign in
as the first user again and the artist is back. The test makes the second user through the API and skips when it can't.

Then `SignOutUITests`, `SignInUITests`, `SessionUITests`, `DownloadsUITests`, `OfflineUITests`, `PlaybackUITests`, all unit
tests and `scripts/lint.sh`. The new tests run three times.

## Open questions

None stop the work. I assumed two things:

1. **Unsent plays include music heard offline.** That needs the small list in part 3. Without it, only plays being sent at
   that moment are sent (as today), and Sign out would delete the only record of the offline ones.
2. **Recent searches go too.** The task doesn't name them, but the next user sees them in the same way.
