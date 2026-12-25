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

## Scope

The user made it smaller on 2026-12-25. The rule: after Sign out the next person sees nothing of the last one.
- Plays the server doesn't have (also music heard offline) get their own task right after this one. Sign out does what it
  did before for a play being sent at that moment.
- The history from the server is filled from two album lists, with no requests per artist. It need not be exact.

## Goal

- Sign out clears the listening history and the recent searches on the phone. Another account never sees them.
- Signing in fills the history from the albums the server knows.
- After Sign out no Live Activity appears.
- A download queued during the delete is still there after a new start.
- With Reduce Motion the sign-in form is never covered.

## What changes

### 1. Whose data is on the phone (`PhoneAccount`)

`DownloadsAccount` becomes `PhoneAccount` and moves to `Coral/App`. It keeps the user id, the check for another account
and the marks. The saved keys stay the same, so an updated app still knows its account. `AppModel.start` asks it once and
then clears both the downloads and the history.

| | Downloads | Listening history, recent searches |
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

Not in this task (see Scope).

### 4. Signing in fills the history

- `PhoneAccount` marks that the history is missing: after Sign out, for another account, on a new phone. After the library
  load the app fetches `RecentlyPlayed` and `MostPlayedAlbums` (100 each) once, in the background. The mark goes when the
  history is saved, so the next launch tries again when Coral was closed in between.
- The most played album gets the most plays, the last one gets 1, and so does an album that was only played recently.
  An artist's place comes from their albums ("Various Artists" excepted).
- Only the album entries of `RecentlyPlayed` fill the album dates and the last album. Its playlists don't.
- For plays made meanwhile the higher number counts. A Sign out meanwhile drops the answer.
- "Your most played" on artist pages starts empty: the lists have no songs.
- `MostPlayedAlbums` is new in the app's generated client. No server change.

**Showing the server's lists on Home was checked, and is more code.** Home reads the history in four places (Favourites, Not
played yet, New to you, the Recently played sort), and each would need a second source. The lists would also go after the
first play on the phone, because it then has a history.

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
- An old `index.json` is deleted before the database opens, so its list isn't imported just to be deleted.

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

### Copy

No change. The question at Sign out stays as #488 made it.

## Files (`src/clients/Coral.iOS`)

| File | Change |
| --- | --- |
| `Coral/App/PhoneAccount.swift` | from `Coral/Player/DownloadsAccount.swift`, with the new marks |
| `Coral/App/AppModel.swift` | the order at Sign out, 401, sign-in and launch |
| `Coral/App/Listening.swift`, `Catalog.swift` | `clear()`, taking the server's history, the Recently played sort |
| `Coral/App/ListeningRestore.swift` | new: fetches the two lists and makes the history from them |
| `Coral/App/LibraryStore.swift`, `LibraryImport.swift` | clearing, writing the fetched history |
| `Coral/App/SearchModels.swift` | clears the recent searches |
| `Coral/Player/LiveDownloads.swift` | the two checks |
| `Coral/Player/Downloads.swift`, `DownloadStore.swift` | rows first, then files, and the two steps of the mark |
| `Coral/UI/SignInView.swift` | the header's transition |
| `Coral/UI/HubView.swift` | "Not played yet" is picked again when the history comes back |
| `Coral/App/Database.swift` | a new database that both stores open at once |
| `openapi/openapi-generator-config.yaml`, `scripts/generate-client.sh`, `Coral/API/Generated` | `MostPlayedAlbums`, and the optional fields |
| `CoralTests/SignOutTestCase.swift`, `SignOutHistoryTests.swift` | new: the shared fake server and app, and the tests |

## Tests

Unit tests with the fake server of `SignOutTests`. The first ones of each group fail on main.

- **History:** Sign out empties the lists, the rows and the recent searches. Another user after a 401 finds none. The same
  user after a 401 finds all. A Sign out during the launch's load leaves nothing. A launch with the mark clears first.
  "Remove all downloads" keeps the history. An updated app keeps its account and history.
- **Fetching:** the history made from fixed lists. Plays made meanwhile stay. A Sign out during the fetch changes nothing.
  An interrupted fetch runs again at the next launch.
- **Live Activity:** Sign out while a cover loads leaves none, for `wake()` and for `refresh()`.
- **Queue:** the new user's download is there after a close during the delete, and the old files are gone. Closed before
  the rows were gone: the old rows go.
- **Sign-in header:** no automatic test, as the user decided: it needs more pictures a second than CI's Mac makes. QA looks
  at it with Reduce Motion on.
- **Database:** two stores open a new database at the same moment, 25 times, and both save.

UI test in `SignOutUITests`: play, sign out, sign in as a second user, and Favourites and Search's Recent are empty. Sign in
as the first user again and the artist is back. The test makes the second user through the API and skips when it can't.

Then `SignOutUITests`, `SignInUITests`, `SessionUITests`, `DownloadsUITests`, `OfflineUITests`, `PlaybackUITests`, all unit
tests and `scripts/lint.sh`. The new tests run three times.

## Open questions

None. The user decided the scope, and that the recent searches go too.
