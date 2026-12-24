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
| `DownloadModels.cs` | The records (item, entry, owner, index) | The top of `Downloads.cs`. The format of `downloads.json` stays |
| `DownloadList` (new) | The list and its rules. No disk, no network, no clock: the time is passed in | Items, `Deleting`, `Owner`, waits, what is on the disk. `Download`, `Stop`, `Remove`, `Clear`, `SignedIn`, `Next`, `Saved`, `Mark` |
| `DownloadFiles` (grows) | The disk | Reading and saving `downloads.json`, listing the folder, sizes, free space, the write check, delete, move |
| `DownloadTransfer` (new) | One file from its link to its place | The body of `Fetch`. It returns what happened and never changes the list |
| `DownloadRequests` (new) | The questions to the server | The requests of `Plan` and `FillSearchTexts`, cancelling jobs |
| `DownloadWorker` (new) | A round: what happens after each message, the running job, the commands | `Work`, `DeleteFiles`, `MoveTo`, `CheckLocation` |
| `WorkLoop` (new) | The Channel: runs what it is sent, one after the other | `Wake` and the reading of the Channel |
| `DownloadSnapshot` (new) | What the window reads. Never changes once made | `Items`, `Local`, `HasLocal`, `State`, `Progress`, `Downloading`, `Done`, sizes, `Find` (search) |
| `DownloadStore` (small) | The window's side | Sends commands, holds the newest snapshot, raises `Version` and `Offline` |

### The loop

1. The window sends a command (Download, Stop, Remove, Clear, SignedIn, MoveTo, Resume, Offline) to the Channel.
2. The worker reads it, changes the list, saves it and sends a snapshot.
3. When no job runs, it asks the list for the next one: delete or download. One job at a time, so a delete never meets
   a download. This is #495's rule.
4. The job runs beside the loop and its result comes back through the same Channel. So Stop works at once during a
   slow file.

The loop and its jobs run on background threads (`Task.Run`). I read "its own thread" as "never the window's thread".

The window takes only the newest snapshot. If it is busy, older ones are dropped. A tick during a file changes only the
running track's numbers. The listing and the sizes are not read again.

### `Next` and `Fetch` can't disagree

- `Next` returns a job with everything it needs: the server's address, the checked link, the file's path. `Fetch`'s own
  "is anyone signed in" check goes. A bad link becomes an error in the list before a job exists.
- Each job ends in one result: saved, deleted, an error on the entry, or a wait until a time or a wake-up.
- The list applies the result. A job that changed nothing always gets a wait, also when it threw. The loop's `try` is
  around every job, deletes too.

### The waits

| What happened | Today | After |
|---|---|---|
| Link refused (403, 404, 410), first time | Plans again at once | The same. This is the normal expired link |
| Refused again | Plans again at once, without end | Waits 30 s and tries again, then waits 2 min for a last try. If that is refused too, the track gets the error "HTTP 403", as other HTTP errors do today |
| The next track of that download is refused too | The same | Gets the error at once. A saved track, a new Download or a reconnect starts the count again. So does a restart: the count is not saved |
| A delete throws | The worker ends | Logged, tried again as a file in use: after 2 s, then every 30 s |
| Folder away, unexpected error | Tries again after 30 s | The same |
| Server away, planning failed | Waits for a start or a reconnect | The same |

Other downloads go on while one waits.

A track that got "HTTP 403" (or 404, 410) keeps its error when another track of its download is planned again. A new
Download clears it.

### What stays from #495

- `Clear` saves the list first. If that fails, nothing is deleted, the list stays and the user stays signed in.
- Only names in `downloads.json` that Coral gives are deleted. Links, folders and other files are left alone.
- A path leaves `Deleting` on the disk before a new file may take it.
- A new download waits until the old file is gone and the list is saved.
- Jobs on the server are cancelled before `logout`. A job still being made is cancelled when its answer comes.
- The owner rules, also with only a name saved.

`Remove` stays as it is too: it deletes the files first, then saves the list. `Deleting` gets only a file that couldn't be
deleted. The worker does it, and the window shows the shorter list before the deletes.

### Moving the folder

Moving gets its own task after this one. Here it works as today: the window waits until every file is moved.

The worker does the move, so it is the only one that touches the files:
1. Check that the new folder can be written, as today. If not, nothing changes and the running job goes on.
2. The running job is stopped and the worker waits for its end. Nothing new starts.
3. The files move, with #495's rules for a path that still has to be deleted.
4. The worker goes on with the new folder.

`downloads.json` and the player don't change for this.

### Other places that change

- `ShellViewModel`, `SignInViewModel`, `SetupViewModel`: `SignedIn`, `Clear` and `Restored` are awaited. The session
  opens only after the last account's list is gone, as now. The sign-in and setup pages check that they are still open
  after that wait. Sign out is off from the first click, so a second click does nothing.
- `ShellViewModel`: a renewed token is saved on the window's thread, like the two callbacks beside it. The worker can now
  be the one that renews it, and a late save could bring back a session after Sign out.
- `DownloadsPage`, `DownloadQualityDialog`: free space comes from the snapshot. Opening them asks for a new one.
- `App`: on closing, Coral waits up to 1 s for commands already sent, so a Remove just before closing is saved.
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
- **`SignOutDownloadsTests` stays.** It changes only by an `await`. If a test needs more, I stop and say so.
- **`DownloadTests` stays.** Calls that returned at once get an `await`, or the check waits for the result.
- **Moving:** a move during a download and during a delete. The job has ended before the first file moves, nothing starts
  before the last one has moved, and the download goes on in the new folder.
- **New:** Remove then close, a token renewed during Sign out, commands during a slow delete.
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
4. Closing, and the token.
5. Measure again, pictures, and the comments and `docs` that describe the old way.

## Decided

- **Label and title:** no `internal` label. Title: "Fixed the desktop app stuttering while it downloads to a slow drive".
- **Refused links:** the waits are 30 s, then 2 min for the last try.
- **Moving the folder** in the background is the next task. The order here: this one, then that one.
- **#522 is merged before this one.** When it is in main, this branch merges main and uses its `Guard` and `Forget` for the
  worker and for work nobody waits for: the `try` blocks of `WorkLoop`, `DownloadRequests` and the jobs, and each `_ =`
  on a command.
