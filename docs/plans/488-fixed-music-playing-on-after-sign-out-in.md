# 488: Sign out stops the music, and an old session can't sign out a new one (iPhone app)

## In the app now

Main 2a938638 on the task's simulator, against the coral service. A temporary UI test drove the app, and a second
session of the same user watched Play on. (`mpv` had no sound output in these runs; its position still moves.)

1. **The music plays on.** Played All Eyez On Me, then Settings > Sign out. The sign-in page came at once, with no
   player. The lock screen still showed Ambitionz Az A Ridah with its cover, at 0:12 and moving. At Sign out it was
   at about 0:02.
2. **The new session is signed out within a second or two.** Signed in again and touched nothing. The app went back to
   the sign-in page. Three out of three runs. The app's own log (`authLog`) says why:

   ```
   11:00:47 local sign in
   11:00:47 401 on UpdatePlay: signing out
   11:00:48 sign out
   ```

   So no second album is needed. After signing in, the app joins Play on. The hub still names the old session's device
   as the player, so the app stops the old play and reports it with the ended session.
3. **Other devices see a player that is gone.** After Sign out the hub kept "playing" on this iPhone until its 20 s
   grace ended, or longer (still "playing" when the app had signed in again).
4. **Downloads stay for the next user.** Downloaded Life After Death as one user, signed out, signed in as another
   user. Settings showed the first user's album: "Downloads, 158 MB".

From the code, not seen in a run:
- A running download goes on after Sign out. Its links are signed and need no session, and iOS runs the transfer.
- `Refresher` has the same fault as the 401: a late refresh of an old session writes its tokens over the new
  session's tokens in the keychain. The next launch then starts with an ended session.
- A late network failure of an old session counts toward "offline" for the new one.

## Goal

- Sign out, and a 401 of the current session, stop the music and clear the player, queue, Now playing and lock screen.
- The seconds heard reach the server before its session ends. The sign-in page never waits for that.
- Only the session that is signed in now can sign the app out, save tokens or change the offline state.
- The user's own Sign out deletes all downloads. The user's decision: "Downloads should be deleted on sign out."

## What changes

### 1. Each session knows whether it is the current one (`SignedInSession`)

- A small type in a new file, `Coral/App/SignedInSession.swift`, holds a session's id (`UUID`) and its guarded
  callbacks. `AppModel` only holds the current one, and `signOut` clears it.
- All four callbacks (`onTokens`, `onUnauthorized`, `onReachable`, `onUnreachable`) go to the main actor and do nothing
  when their session is not the current one.
- `CoralAPI` writes "signing out" today before anyone checks the session. It now passes the operation name to
  `onUnauthorized`, and `SignedInSession` writes the `AuthLog` line after its check:
  - The current session, as today: `401 on UpdatePlay: signing out`
  - An old session, and nothing else: `401 on UpdatePlay: old session, ignored`
- An old `CoralAPI` still works for the last reports, with its own tokens in memory.
- `loadLibrary` sets the role only when the session is still the same after the wait, so the old user's role never
  reaches the new one.

### 2. Sign out ends playback (`AppModel.signOut`, `Player`, `RemoteControl`)

There are two ways into the same sign-out: the user's own Sign out, and a 401 of the current session. Only the user's own
Sign out deletes downloads (part 4). Both do this in one step on the main actor:

1. `RemoteControl.leave()` leaves Play on (part 3). It copies the queue, the current item and the position into the last
   "paused" report before the player is cleared.
2. `Player.signedOut()` (new, in `Player+PlayOn.swift`, next to `halt` and `clearNowPlaying`):
   - `halt()`: reports the play, stops mpv, lets the audio session go so other apps can carry on.
   - Clears the queue, index, source, context, position, error, artwork, More like this and its running request, the
     played list, and the files loaded ahead (`Prefetch.clear`). The lock screen info becomes nil.
   - Shuffle and repeat go off, as at a fresh start. Autoplay goes back to this iPhone's saved setting.
   - It never sends a Play on command, so another device that plays goes on.
3. The rest as today, plus: Now playing, sheets and notices close (`Navigation.reset()`). Without this, a 401 with Now
   playing open would open it again at the next play.
4. The session ends in the background: wait for the play reports, cancel the server's download jobs (the user's own Sign
   out only), then `logout`. All of it is one `BackgroundWork`, so
   it can finish when the user leaves the app.

`Player` keeps one task that ends when every report so far has ended (`endPlay` adds to it). A track skipped just before
Sign out is then reported too, and `logout` never overtakes a report.

A server that never answers: each request has its 15 s limit, nobody waits for it, and the server's session stays.

Requests that start music when they are answered (Start radio, an artist's Play, a recent song in Search) check after the wait that the session is
still the same. Else music could start after Sign out.

### 3. Play on

- When this iPhone is the player, its last message on the hub is "paused", at the current position, with the queue as it
  was. Then the hub closes, when the report is sent or after at most 2 s. Other devices show the pause at once and can carry on from there. The
  server drops this iPhone after its 20 s, as today.
- This also covers signing in again within those 20 s: the hub no longer says that this iPhone plays.
- `leave()` takes the hub out of `RemoteControl`, removes its callbacks and gives it to a task of its own, which sends the
  report and closes the hub. `CoralApp`'s `disconnect()` comes just after: it finds no hub and closes nothing, so it can't
  cut off the report. A new sign-in makes a new hub.
- When another device plays, the hub closes and nothing is sent.
- No server change.

### 4. Downloads

The user's own Sign out:
- Deletes all downloads: finished ones, running ones, their list and the Live Activity. This includes a download that
  finishes after Sign out: its transfer is cancelled, and a file that still lands is deleted.
- The list is empty at once and the sign-in page shows at once. The files go off the main thread.
- A small "delete downloads" mark is saved (`UserDefaults`) before the delete starts and removed when it is finished. A
  launch that finds the mark finishes the delete before it loads the list or picks up iOS's running transfers. After a
  new sign-in, new downloads start when the delete is finished.

A server job that is still being made: when its answer comes and its download is gone, the job is cancelled with the
session that asked for it. `logout` waits for these requests too.

The user id, its check and the mark are a small type of their own, `DownloadsAccount`, that `Downloads` holds. `AppModel`
only says who signs in.

A 401 of the current session:
- The files stay and running downloads go on. The same account finds them as they were, on any address of the server.
- When an account with another user id signs in, everything is deleted before that account's session starts, in the same
  way and with the same mark.
- The user id is a Guid from the server, saved in `UserDefaults` at sign-in (it is not a secret) and kept after a 401. An
  app updated from an older version has none: it is saved at the next library load.
- No saved id when an account signs in after a 401 (an updated app whose session ended before its first library load):
  the app compares the username, which it already keeps in `UserDefaults` after a sign-out. It reads the old one before
  sign-in writes the new one.
  - Another username: another account. Everything is deleted before its session starts, as above.
  - The same username: the files stay, and the new id is saved. This also holds at another server address, which can be
    the same server (its name or its IP address). A person with the same username on a second server is then not
    recognised; from the first saved id on, they are.
  - No username saved either: there was no earlier account to compare with. The files stay.

What is deleted: only Coral's own download files, with names of the form `<track id>.<container>`, in Coral's Downloads
folder. An old `index.json` (the list of older versions) goes too, so no later launch brings its downloads back. "Remove all downloads" empties the whole folder today; it gets the same rule. Other files in the folder no longer count in the downloads' size, so they can't make Sign out ask.

### 5. Sign out asks first

- With downloads on the phone, Sign out asks, with their size. It is Coral's own `bottomActionSheet`, as for "Remove all
  downloads". It has no title.
- Right after launch it first waits for the saved list, so the size is known when it decides whether to ask.
- With nothing on the phone it signs out without asking, also when a first download has only started.
- The dialog is built first, with a `#Preview` and a shot case. Its picture goes to the user with `add_screenshot`, light
  and dark, before QA. The rest is built meanwhile. If the user changes the dialog, it is changed before QA.

Listening history and saved covers stay on the phone at Sign out. That is today's choice and stays.

### Copy

| Where | Before | After |
| --- | --- | --- |
| Sign out's sheet, text | — | Signing out also removes 158 MB of downloads from this iPhone. (the real size) |
| Sign out's sheet, button | — | Sign out |
| Sign out's sheet, button | — | Cancel |

## Files (`src/clients/Coral.iOS`)

| File | Change |
| --- | --- |
| `Coral/App/SignedInSession.swift` | new: the session id, the guarded callbacks, the 401 log lines |
| `Coral/App/AppModel.swift` | holds the current session, the two ways to sign out and their order, the role's check, user id |
| `Coral/API/CoralAPI.swift` | passes the operation name to `onUnauthorized`, no longer writes the 401 line |
| `Coral/App/Navigation.swift` | `reset()` |
| `Coral/App/RemoteControl.swift`, `RemoteControl+Playing.swift` | `leave()`: last "paused" report, then close |
| `Coral/App/CoralApp.swift` | gives `AppModel` the `RemoteControl` |
| `Coral/Player/Player.swift`, `Player+PlayOn.swift` | `signedOut()`, the task for all reports, Start radio's check |
| `Coral/Player/Downloads.swift`, `DownloadStore.swift` | delete all, the mark, finishing it at launch, only Coral's files |
| `Coral/Player/DownloadSession.swift`, `DownloadLink.swift` | `ended()`: waits until the cancelled transfers have ended |
| `Coral/UI/Settings/AccountPage.swift`, `AboutPreview.swift` | the question before Sign out, its preview |
| `Coral/Player/DownloadsAccount.swift` | new: the user id, its check, the delete mark |
| `Coral/Player/Downloads+Jobs.swift` | new: the server's jobs, moved out of `Downloads.swift`, and cancelling one still being made |
| `docs/design/ios/README.md` | Sign out in the list of the action sheet's uses |
| `Coral/App/UITestProbe.swift`, `StartRadio.swift` | the DEBUG value for silence; no notice after a sign-out |
| `Coral/UI/Library/ArtistView.swift`, `Coral/UI/SearchView.swift` | the check after the wait |
| `CoralTests/Shots/ShotCases.swift` | the dialog's shot case |
| `CoralTests/SignOutTests.swift` | new |
| `CoralUITests/SignOutUITests.swift` | new |

## Tests

Unit tests (`SignOutTests`, no server: a fake transport, a fake `PlaySink`, a fake hub sink):
- Sign out while a track plays: queue, index, lock screen info and Now playing are empty, and nothing is left to play.
- The order: the listened seconds, then `logout`. Also for a track skipped just before.
- A transport that never answers: `signOut` returns at once and the app is signed out.
- A 401 of the current session signs out and clears the player.
- A late 401 of an old session leaves the new session, its queue and its tokens. Also with no music.
- A late token refresh, a late network failure and a late role answer of an old session change nothing.
- The log line for a 401 of the current session and of an old one.
- `disconnect()` right after `leave()` doesn't cut off the "paused" report, which has the queue and position from before
  the clear.
- Another device plays: Sign out sends it no command. This iPhone plays: the last report says "paused".
- Sign out with finished and running downloads: files, rows, transfers and list are gone, and jobs are cancelled before
  `logout`.
- The app closed during the delete: a new start with the mark finishes it, and nothing of it is listed or picked up.
- A 401, then the same user: files, list and running downloads as they were.
- A 401, then another user: everything is gone before the new session starts.
- A 401 with no saved user id: the same username keeps the files, also at another address, and the new id is saved.
  Another username: everything is gone before the new session starts.
- A job still being made at Sign out is cancelled before `logout`.
- The size is known once the saved list is loaded.
- An `index.json` that can't be read is deleted too.
- Another file in the Downloads folder stays, for Sign out and for Remove all.

UI test (`SignOutUITests/testSignOutStopsTheMusic`): play, sign out, sign in, no mini player, play another album, the
position moves, still signed in. A UI test can't hear, so silence is checked through a DEBUG value in `UITestProbe`:
whether mpv is idle. The test signs in with only the address (local sign-in), so no password sheet appears.
It fails on main today at "still signed in".

UI test (`SignOutUITests/testSignOutAsksWithDownloads`): with a download on the phone, Sign out asks. Cancel stays signed in
and keeps it. Sign out shows the sign-in page, and after signing in again Downloads is empty. The first test covers Sign out
with no downloads, which doesn't ask.

Both UI tests sign in with the server field and the Sign in button only, so they work with today's fields and with
#487's card ("Sign in available"). Checked by running them with #487's `SignInView` as well.

By hand on the simulator: the lock screen after Sign out, and the Play on watcher from this plan's first run.
Then the UI classes `SignInUITests`, `SessionUITests`, `PlaybackUITests` and `DownloadsUITests`, and all unit tests. The
new tests run three times each. They are not added to CI's smoke tests; the unit tests run there.

## Open questions

None. The user decided what happens to downloads (part 4). The user approved the plan. Only the dialog's picture
still waits for the user: it is shown in light and dark before QA, and the rest is built meanwhile.

## Found, not part of this task

When a download link expires (24 h) while signed out, `replan` can't plan again without a session and `run()` starts the
same expired link again, over and over. This is from reading the code. It needs its own task.
