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

## What changes

### 1. Each session knows whether it is the current one (`AppModel`)

- `makeAPI` gives each `CoralAPI` a session id (`UUID`), and `AppModel` keeps the current one. `signOut` clears it.
- All four callbacks (`onTokens`, `onUnauthorized`, `onReachable`, `onUnreachable`) go to the main actor and do nothing
  when their id is not the current one. An ignored 401 is one line in `AuthLog`.
- `CoralAPI` stays as it is: the old one still works for the last reports, with its own tokens in memory.

### 2. Sign out ends playback (`AppModel.signOut`, `Player`, `RemoteControl`)

`signOut` does this in one step on the main actor, for the button and for a 401:

1. `RemoteControl` leaves Play on (below).
2. `Player.signedOut()` (new, in `Player+PlayOn.swift`, next to `halt` and `clearNowPlaying`):
   - `halt()`: reports the play, stops mpv, lets the audio session go so other apps can carry on.
   - Clears the queue, index, source, context, position, error, artwork, More like this and its running request, the
     played list, and the files loaded ahead (`Prefetch.clear`). The lock screen info becomes nil.
   - Shuffle and repeat go off, as at a fresh start. Autoplay goes back to this iPhone's saved setting.
   - It never sends a Play on command, so another device that plays goes on.
3. The rest as today, plus: Now playing, sheets and notices close (`Navigation.reset()`). Without this, a 401 with Now
   playing open would open it again at the next play.
4. The session ends in the background: wait for the play reports, then `logout`. All of it is one `BackgroundWork`, so
   it can finish when the user leaves the app.

`Player` keeps one task that ends when every report so far has ended (`endPlay` adds to it). A track skipped just before
Sign out is then reported too, and `logout` never overtakes a report.

A server that never answers: each request has its 15 s limit, nobody waits for it, and the server's session stays.

Requests that start music when they are answered (Start radio, an artist's Play) check after the wait that the session is
still the same. Else music could start after Sign out.

### 3. Play on

- When this iPhone is the player, its last message on the hub is "paused", at the current position, with the queue as it
  was. Then the hub closes, after at most 2 s. Other devices show the pause at once and can carry on from there. The
  server drops this iPhone after its 20 s, as today.
- This also covers signing in again within those 20 s: the hub no longer says that this iPhone plays.
- When another device plays, the hub closes and nothing is sent.
- No server change.

### 4. Downloads

- Same account back, on any address of the server: as today. Running downloads go on while signed out, and the files
  stay.
- **Another account signs in: finished downloads stay, as today. Only what is still running stops.** Tracks already on
  the phone stay in the list. A download with no finished track leaves the list. This is what Stop does in the Live
  Activity today (`Downloads.stopQueue()`), so there is no new code path. So no new files of the earlier account land
  for the next one.
- No finished file is ever deleted by signing in. Accounts are compared by the server's user id, a Guid that each
  server makes itself. A different id can be another person, but also the same person on a second server, on a rebuilt
  server, or with their own second account. The app can't tell these apart.
- Stopping is right in those cases too: the running links belong to the earlier server, and `enqueue` would put them on
  the new server's address.
- The user id is saved in `UserDefaults` at sign-in (it is not a secret). An app updated from an older version has no
  saved id: it is saved at the next library load. With no id saved, nothing stops.
- The stop waits for the saved list (`ready()`) and runs before `resume()`, so nothing of the earlier account starts
  again.

Listening history and saved covers stay on the phone at Sign out. That is today's choice and stays.

### Copy

No new or changed copy.

## Files (`src/clients/Coral.iOS`)

| File | Change |
| --- | --- |
| `Coral/App/AppModel.swift` | session id, guarded callbacks, `signOut` order, user id at sign-in |
| `Coral/App/Navigation.swift` | `reset()` |
| `Coral/App/RemoteControl.swift`, `RemoteControl+Playing.swift` | last "paused" report, then close |
| `Coral/App/CoralApp.swift` | gives `AppModel` the `RemoteControl` |
| `Coral/Player/Player.swift`, `Player+PlayOn.swift` | `signedOut()`, the task for all reports, Start radio's check |
| `Coral/UI/Library/ArtistView.swift` | the check after the wait |
| `CoralTests/SignOutTests.swift` | new |
| `CoralUITests/SignOutUITests.swift` | new |

## Tests

Unit tests (`SignOutTests`, no server: a fake transport, a fake `PlaySink`, a fake hub sink):
- Sign out while a track plays: queue, index, lock screen info and Now playing are empty, and nothing is left to play.
- The order: the listened seconds, then `logout`. Also for a track skipped just before.
- A transport that never answers: `signOut` returns at once and the app is signed out.
- A 401 of the current session signs out and clears the player.
- A late 401 of an old session leaves the new session, its queue and its tokens. Also with no music.
- A late token refresh and a late network failure of an old session change nothing.
- Another device plays: Sign out sends it no command. This iPhone plays: the last report says "paused".
- Downloads: the same id keeps running downloads. Another id stops them and keeps every finished track, its file and its
  row. No saved id changes nothing.

UI test (`SignOutUITests/testSignOutStopsTheMusic`): play, sign out, sign in, no mini player, play another album, the
position moves, still signed in. A UI test can't hear, so silence is checked through a DEBUG value in `UITestProbe`:
whether mpv is idle. The test signs in with only the address (local sign-in), so no password sheet appears.
It fails on main today at "still signed in".

By hand on the simulator: the lock screen after Sign out, and the Play on watcher from this plan's first run.
Then the UI classes `SignInUITests`, `SessionUITests`, `PlaybackUITests` and `DownloadsUITests`, and all unit tests. The
new test runs three times. It is not added to CI's smoke tests; the unit tests run there.

## Open questions

1. **Should another person on this iPhone see the earlier account's finished downloads?** The plan leaves them, as today:
   the next account sees them in Downloads and can remove them with "Remove all downloads". To keep them apart, the app
   would have to ask at sign-in ("Keep" or "Remove"), because a different account can be the same person. That is a new
   dialog with new copy, so it needs a design and is best a task of its own.

## Found, not part of this task

When a download link expires (24 h) while signed out, `replan` can't plan again without a session and `run()` starts the
same expired link again, over and over. This is from reading the code. It needs its own task.
