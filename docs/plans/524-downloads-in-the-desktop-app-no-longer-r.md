# 524: Downloads in the desktop app no longer run on the window's thread

## In the app now

Main b6b2f42f on Linux. The real window (drawn without a screen) downloaded 200 real tracks, 1.9 GB, from the coral
service. A temporary test did this. It is not in the repo.

The slow disk is simulated: each disk call on the download folder takes 10 ms longer, as on a network drive.

| 200 tracks | Time | Window's thread held | Longest | Over 100 ms | Disk calls on that thread |
|---|---|---|---|---|---|
| Local disk, Home open | 14.7 s | 4.3 s (29%) | 53 ms | 0 | 2,982 (0.4 s) |
| Local disk, Downloads open | 22.6 s | 9.4 s (42%) | 358 ms | 6 | 43,163 (0.7 s) |
| Slow disk, Home open | 33.3 s | 27.0 s (81%) | 297 ms | 199 | 2,982 (24 s) |
| Slow disk, Downloads open | stopped at 45 s, 56 tracks done | 42.7 s (94%) | 1,970 ms | 56 | 4,190 (43 s) |

"Held" adds up every wait over 2 ms of a small job posted to the window's thread. Drawing is not in these numbers.

What this shows:
- **All disk calls run on the window's thread.** None ran on another one.
- **The disk is only part of it.** On a local disk it is 0.4 to 0.7 s of the 4 to 9 s. The rest runs there too: each
  80 KB of a file, saving the list, and working out every list again on each change.
- **The Downloads page asks for the size of every finished file on each redraw**, four times a second. So it gets slower
  with every track.

The two faults from the task, both seen:
- **Refused links:** with a 403 for every link after the first two, Coral asked for 818 files in 10 s. It planned the
  download again each time.
- **A delete that throws:** the worker ended. The next download saved 0 tracks in 10 s.

## Goal

- The window's thread does no disk work, no transfer and no list building for downloads.
- One owner for the list and the files, fed by a Channel. No locks.
- A round that changes nothing waits. This holds by design and is tested as a rule.
- People see the same screens and words. Files stay where they are. #495's rules for deleting stay.

## Is it simpler?

Yes, so I recommend doing it. The number of lines stays about the same (995 today in two files).

- `DownloadStore` has 954 lines and about 15 fields that any of its methods can change between two awaits. `_cleared`,
  `_deletingNow`, `_deleteWaits`, `_deleteFailedBefore`, `_current`, `_currentKey`, `_known` and `_filling` exist to
  handle that. With one owner and one running job, most of them go.
- `Remove`, `RemoveTrack`, `Clear`, `MoveTo` and a cancelled transfer each delete files in their own way today. After
  this there is one way.
- The rules can be tested with no disk, no network and no waiting.

**Stop rule:** if the list with its rules needs the disk or the clock inside it, or the worker grows past about 300
lines, I stop and say so.

## The classes

All in `src/clients/Coral.Desktop/Services`.

| Class | Its one job | What moves there |
|---|---|---|
| `DownloadModels.cs` | The records (item, entry, owner, index) | The top of `Downloads.cs`. The format of `downloads.json` stays, plus two optional fields (see Moving) |
| `DownloadList` (new) | The list and its rules. No disk, no network, no clock: the time is passed in | Items, `Deleting`, `Owner`, waits, what is on the disk. `Download`, `Stop`, `Remove`, `Clear`, `SignedIn`, `Next`, `Saved`, `Mark` |
| `DownloadFiles` (grows) | The disk | Reading and saving `downloads.json`, listing the folder, sizes, free space, the write check, delete, move |
| `DownloadTransfer` (new) | One file from its link to its place | The body of `Fetch`. It returns what happened and never changes the list |
| `DownloadWorker` (new) | The loop | `Work`, `Plan`, `FillSearchTexts`, cancelling jobs on the server |
| `DownloadSnapshot` (new) | What the window reads. Never changes once made | `Items`, `Local`, `HasLocal`, `State`, `Progress`, `Downloading`, `Done`, sizes, `Find` (search) |
| `DownloadStore` (small) | The window's side | Sends commands, holds the newest snapshot, raises `Version` and `Offline` |

### The loop

1. The window sends a command (Download, Stop, Remove, Clear, SignedIn, MoveTo, Resume, Offline) to the Channel.
2. The worker reads it, changes the list, saves it and sends a snapshot.
3. When no job runs, it asks the list for the next one: delete, move or download. One job at a time, so a delete never
   meets a download. This is #495's rule.
4. The job runs beside the loop and its result comes back through the same Channel. So Stop works at once during a long
   move or a slow file.

The loop and its jobs run on background threads (`Task.Run`). I read "its own thread" as "never the window's thread".

The window takes only the newest snapshot. If it is busy, older ones are dropped. A tick during a file changes only the
running track's numbers. The listing and the sizes are not read again.

### `Next` and `Fetch` can't disagree

- `Next` returns a job with everything it needs: the server's address, the checked link, the file's path. `Fetch`'s own
  "is anyone signed in" check goes. A bad link becomes an error in the list before a job exists.
- Each job ends in one result: saved, deleted, moved, an error on the entry, or a wait until a time or a wake-up.
- The list applies the result. A job that changed nothing always gets a wait, also when it threw. The loop's `try` is
  around every job, deletes too.

### The waits

| What happened | Today | After |
|---|---|---|
| Link refused (403, 404, 410), first time | Plans again at once | The same. This is the normal expired link |
| Refused again | Plans again at once, without end | Waits 30 s and tries again, then waits 2 min for a last try. If that is refused too, the track gets the error "HTTP 403", as other HTTP errors do today |
| The next track of that download is refused too | The same | Gets the error at once. A saved track, a new Download or a reconnect starts the count again |
| A delete throws | The worker ends | Logged, tried again as a file in use: after 2 s, then every 30 s |
| Folder away, unexpected error | Tries again after 30 s | The same |
| Server away, planning failed | Waits for a start or a reconnect | The same |

Other downloads go on while one waits.

### What stays from #495

- `Clear` saves the list first. If that fails, nothing is deleted, the list stays and the user stays signed in.
- Only names in `downloads.json` that Coral gives are deleted. Links, folders and other files are left alone.
- A path leaves `Deleting` on the disk before a new file may take it.
- A new download waits until the old file is gone and the list is saved.
- Jobs on the server are cancelled before `logout`. A job still being made is cancelled when its answer comes.
- The owner rules, also with only a name saved.

`Remove` also puts its files in `Deleting` now, and the worker deletes them. The same files go, some milliseconds later.
Closing Coral in between no longer leaves them behind.

### Moving the folder

Today the window stops until every file is moved. After this it goes on. So during a move people can play, remove, sign
out or close Coral. The plan has to cover each of these.

**Who saves the folder.** The worker does, in `downloads.json`. It gets two optional fields:
- `Location`: the folder in use.
- `MovingFrom`: the folders that can still hold files to move.

The order for a move from A to B:
1. Check that B can be written, as today.
2. Save `Location` = B and `MovingFrom` = [A] in one write. If this fails, nothing moves and the page shows the line it
   has today for a folder Coral can't use. (Today the files move anyway, and a restart can lose them.)
3. Move the files one by one.
4. Take A out of `MovingFrom` and save, once each file in A is moved or saved in `Deleting`.

At the start, `Location` from `downloads.json` wins. `DownloadLocation` in the preferences is used only when that field
is missing, as after an older version. The shell still writes the preference, after step 2 and at a start where the two
differ, so an older version finds the folder. No step waits for the preference, because `PreferencesStore.Save` only logs
a failed save. So closing Coral at any point, also between steps 3 and 4, leaves a list that names the right folders.

A new Change… during a move stops the move after the current file. From B to C gives `Location` = C and `MovingFrom` =
[A, B]. Back to A gives `Location` = A and `MovingFrom` = [B].

**Where each file is.** The list keeps the full path of each file on the disk, and changes it after each moved file. At a
start the worker lists `Location` and every folder in `MovingFrom`. If a track's file is in both, the one in `MovingFrom`
counts and is moved again: a move to another drive that was cut off leaves half a file under the final name. When a
source folder can't be read, today's rule for a file that can't be moved applies: the track downloads again into the new
folder, and the old path goes into `Deleting`.

**Deleting during a move.** `Clear`, `SignedIn` with another account, `Remove` and `RemoveTrack` stop the move after the
current file. `Deleting` gets:
- the path where the list says each file is, in A or in B
- both paths for the file being moved now
- the paths in every folder of `Location` and `MovingFrom` for files recorded as saved, when one of these folders can't
  be read, or when the worker has not listed them yet after a start

These paths are saved in the same write that takes the tracks off the list. The delete runs only when the move job has
ended. So a file is never moved to a path that was already checked and found empty. After a restart `Deleting` holds full
paths, so it needs neither folder field. The rule for `Clear` stays: if the write fails, nothing is deleted, the list
stays, and the move goes on.

**Playing during a move.** The snapshot follows each moved file, so the player gets the path in A or in B, whichever is
right. Between the move of one file and its snapshot, or when mpv got the path earlier for the next track, a path can be
old. So when a local file fails to open, the player asks the worker for the path once. If it is another path, the player
opens that one at the same position. It shows "Can’t play this track · skipping" only when the path is the same or the
second try fails. The window's thread never checks the disk for this.

### Other places that change

- `ShellViewModel`, `SignInViewModel`, `SetupViewModel`: `SignedIn`, `Clear` and `Restored` are awaited. The session
  opens only after the last account's list is gone, as now. Sign out is off from the first click, so a second click does
  nothing.
- `ShellViewModel`: a renewed token is saved on the window's thread, like the two callbacks beside it. The worker can now
  be the one that renews it, and a late save could bring back a session after Sign out.
- `DownloadsPage`, `DownloadQualityDialog`: free space comes from the snapshot.
- `Player`: a local file that fails to open is looked up again once (see Moving).
- `App`: the store gets the preference's folder as the fallback. On closing, Coral waits up to 1 s for commands already sent, so a Remove just before closing is saved.
- `Rows`, `OfflineMarks`, `Converters`, `QuickSearch`, `Pages`: they keep calling `DownloadStore`, which answers from the
  snapshot.
- `Models.g.cs`, endpoints, server: no change. Nothing is missing.

One read stays on the window's thread: `downloads.json`, once at the start before the window shows. It is in the app's
own folder. Without it, downloaded marks would appear late. The music folder is listed by the worker. Until then the
saved status counts, as it does today when the folder is away.

**Copy:** no line is added or changed.

## Testing

- **The rule, on `DownloadList` alone:** thousands of random runs with a fixed seed. Commands and job results come in any
  order: refused, thrown, folder away, not saved, cancelled. After each result: the same job never comes back unless the
  time moved on, a command came or the list changed. Also: with no more commands, every run ends with all saved, an error
  or a wait.
- **The same rule on the real loop:** a server that refuses every link, and a delete that always throws. The number of
  requests must stay small, and the next download must work.
- **`DownloadList` case by case:** the table of waits, `Clear` when saving fails, shared tracks, the owner rules.
- **`SignOutDownloadsTests` and `DownloadTests` stay.** Calls that returned at once get an `await`. Checks that a file is
  gone right after `Remove` wait for it. No other check changes. If one has to, I say which and why.
- **Moving, with real files and a move held after one file, before the last one and after the last one:**
  - Close and start **twice**. The second start uses the new folder, downloads nothing again, and leaves no file in the old
    one. Again with a preference that can't be saved.
  - Sign out, another account's sign-in, Remove of an album and of a track. Both folders end with none of Coral's removed
    files, and a file of the user's own stays. Each one also with a restart before the delete, and with the old folder away.
  - A cut-off copy at the new path is replaced by the full file.
  - Change… again, to a third folder and back to the first.
  - Play a track that has moved, one that has not, and one whose path was given to mpv before it moved. None is skipped.
- **New:** Remove then close, a token renewed during Sign out, commands
  during a slow move.
- **No disk on the window's thread:** a test fails if `DownloadFiles` is called there after the start.
- **Measure again** with the same four runs and put before and after in the pull request. Aim: no disk calls on the
  window's thread, slow disk as smooth as local disk, held for under 5% of the time.
- **Before and after pictures** of the Downloads page and Settings, compared pixel by pixel where the data is fixed.
- The full Desktop test suites, and Coral.Desktop.EmbeddedTests.
- **Not covered here:** Windows' refusal to delete an open file. That test runs only on a PC.

## Order of work

Each step builds, passes the tests and is its own commit.

1. `DownloadModels` and `DownloadList` with its tests, the two faults first.
2. `DownloadFiles` and `DownloadTransfer`.
3. `DownloadWorker`, `DownloadSnapshot` and the small `DownloadStore`. The callers await.
4. Moving with `Location` and `MovingFrom`, the player's second look, and closing.
5. Measure again, pictures, and the comments and `docs` that describe the old way.

## Open questions

I go on with the first choice unless you say otherwise.

1. **Label:** I would leave out `internal`. On a slow drive people will notice this. Title: "Fixed the desktop app
   stuttering while it downloads to a slow drive".
2. **Refused links:** the last try comes after 2 min. Another time is one number to change.
