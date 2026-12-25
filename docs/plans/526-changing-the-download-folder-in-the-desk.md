# 526: Changing the download folder in the desktop app no longer stops the window

## In the app now

Main 565cfa20 on Linux. The real window (drawn without a screen) downloaded real albums from the coral service, then
changed the folder on the Downloads page. A temporary test did this. It is not in the repo. The other drive is a real
second file system of 64 MB.

| Change to | Files | Window stood still | After it |
|---|---|---|---|
| The same drive | 3, 53 MB | 9 ms | Good |
| Another drive | 3, 53 MB | 27 ms | Good |
| Another drive at 40 MB/s (simulated) | 3, 53 MB | 1.4 s | Good. 50 GB would take about 20 minutes |
| **A drive that is too small** | 5, 138 MB | 33 ms | **Music is lost, see below** |
| Coral closed after the first file (simulated by an exception) | 3, 53 MB | | The moved track downloaded again. Its copy stays in the new folder for good |

**The drive that is too small** is worse than the task says. One file was cut (21 of 34 MB) and two were empty. Coral
deleted the three full files in the old folder and still showed all 5 tracks as downloaded, with no error.

**A second fault, found in the code and seen in a test of `DownloadList` alone:** when two downloads hold the same track as
two file types (original FLAC and AAC), only one of the files counts. The list then gives out the other file again and
again, without a wait. The rule for "which files are here" is rewritten in this task, so this is fixed with it.

## Goal

- Change… returns at once. The worker moves the files. People can play, remove, sign out, change the folder again or
  close Coral meanwhile.
- **The rule:** a file under its final name is whole. It gets that name only when it is complete, and the old one is deleted
  only after that.
- When all is done, every track is whole in exactly one place, and nothing else of Coral's is left.
- Same screens, same words. No locks.

## How it works

### The folders

`downloads.json` gets one optional field, `Folders`: the folder in use first, then the old ones that can still hold files.
- Change… from A to B saves `[B, A]`. That is the whole command: check B, save, show.
- A second Change… to C during the move saves `[C, B, A]`. Back to A saves `[A, B]`.
- An old folder leaves the field when Coral has read it and it holds none of the names in the list, `.part` files too.
- If the save fails, nothing changes and the page shows the line it has today for a folder Coral can't use.

At a start `Folders` counts. `DownloadLocation` in the preferences counts only when the field is missing (a list from an
older version). The page still writes the preference after a Change…, so an older version finds the folder.

A file is looked up **by its name** (`<track id>.<container>`) in the folders, the one in use first. So a track plays from
wherever its file is.

### Moving one file

1. The new folder has the name already: go to step 4. This is how a move that was cut off after step 3 ends.
2. Delete an old `.part`, then make `<name>.part` in the new folder. On the same drive it is a second name for the same
   file (`File.CreateHardLink`, new in .NET 11), which is as fast as today and takes no space. When the drive can't do that,
   Coral copies the bytes and has the system write them to the disk.
3. Rename it to its final name.
4. Delete the old file. If that fails (Windows, a playing file), its path goes into `Deleting`, as #495 does.

This works from any step after a restart, so the worker saves nothing for a file that moved. Only a failed step 4 is saved.

**A path in `Deleting` is not there, and nothing is written to it.** The list gives out no move for a file while its path in
the new folder, or the `.part` of it, is in `Deleting`. So step 1 never sees such a file. The move waits until the file is
deleted and the saved list no longer names it, as a new download does today. Until then the track plays from the old folder.

Example on Windows: x plays while it moves from A to B. B/x is whole, and A/x waits in `Deleting`. The user changes back to A:
1. A/x doesn't count, also when its size is right. B/x stays, and x plays from B.
2. The player lets go of A/x. The next try deletes it, and the list is saved without it.
3. B/x moves to A by the four steps.

A restart at any point goes on the same way, because `Deleting` and `Folders` are in the same file. `Take` took such a path
off the list, so the moved file could overwrite it. Waiting replaces it, so there is one rule for downloads and moves.

**The `.part` is always deleted before it is written, for downloads too.** After a crash it can be a second name for the
full file, and writing into it would destroy that file.

### What the worker does

- A move is one more job. One job runs at a time: **deletes first, then downloads, then moves.** So a download started
  during a long move waits for the file being moved.
- A move job takes files until 250 ms have passed, and at least one. So 5,000 small files on a fast drive don't make 5,000
  rounds, and Stop, Remove and a second Change… wait for nothing: they stop the copy.
- Moves need no server. They go on offline and after a 401.
- An old folder is read by a job at the start, after a Change… and every 30 s while it is away. It is never read in each
  round, because a network folder that is away can take many seconds.

### The cases

| Case | What happens |
|---|---|
| Old folder away | Its tracks stay "downloaded". Coral looks again every 30 s and moves them when it is back. No new download by itself. Remove, then Download, gets them again |
| New folder away or full | The file stays in the old folder and plays from there. The `.part` goes. Coral tries again after 30 s. Before a copy it checks the free space |
| Second Change…, also back to the first folder | The copy stops and its `.part` goes. Files move from every old folder to the one in use. A name that is already there is never written again |
| Sign out, another account signs in | As #495: first one save with the empty list and every path in `Deleting`, in all folders, with both paths and the `.part` of the file being moved. Then the job stops and the deletes start. If the save fails, nothing is deleted and the move goes on |
| Remove | As today for files that are not moving. For those in the running move job, all their paths go into `Deleting`, and they are deleted when the job has ended |
| Coral closes | The next start goes on |

### Files that are already in the new folder

At a Change… to a folder that is not in `Folders`, a listed name can be there already, for example half a file from today's
version. It counts as whole when it has the size Coral saved for the track. Otherwise it goes into `Deleting`, and that
track moves or downloads after it is gone. A path that is in `Deleting` already gets no size check: it stays there and goes.
Other files are left alone.

### Two paths to one folder

`Z:\Music` and `\\nas\music`, a link, or other capitals can be the same folder. Then step 4 would delete the only copy. So
before Coral treats a name in both folders as two files, and at each Change…, it writes its small test file in one folder and
looks for it in the other. If it is there, the two are one folder, and nothing moves or is deleted.

`Deleting` can name a file by the other path too. So a Change… also compares the new folder with the folders of the paths in
`Deleting`, and uses the path that is known already. A folder that was away then is compared before the delete: when a listed
file with the same name is in the folder in use and the two are one folder, the path leaves `Deleting` and the file stays.

### Playing

The player gives mpv the path of the next track early, and the file can move before mpv opens it. When a local file can't be
opened, the player asks the worker for its path once. With a new path it plays that one from the same place. With the same
path it shows today's line and skips.

## Files

All in `src/clients/Coral.Desktop`:

| File | Change |
|---|---|
| `Services/DownloadFolders.cs` (new) | The folders, the names in each, and where a file is. No disk. Moved out of `DownloadList` |
| `Services/DownloadMove.cs` (new) | Moves files by the four steps and says how each ended, as `DownloadTransfer` does for a download |
| `Services/DownloadList.cs` | Next gives move and read jobs. `Clear` and `Remove` name the paths in all folders. No move to a path in `Deleting`. `Take` and `Moved` go |
| `Services/DownloadWorker.cs` | `MoveTo` gets short: check, save, show. Runs the two jobs |
| `Services/DownloadFiles.cs` | Link, copy, `.part` deleted before it is made, "is this the same folder" |
| `Services/DownloadModels.cs` | `Folders` in the index |
| `Services/Downloads.cs`, `ViewModels/DownloadsPage.cs` | `MoveTo` is awaited. The page writes the preference after it |
| `Playback/Player.cs`, `ViewModels/ShellViewModel.cs` | A local file that can't be opened is looked up once |

No server change and no new endpoint. **Copy:** no line is added or changed.

**Stop rule:** `DownloadWorker` has 322 lines. If it grows, I move code out, or stop and say so.

## Testing

**Stop at every step.** The tests count each disk call. A run stops at call 1, the next at call 2, and so on to the last one;
a copy also stops with half its bytes. Each time a new store starts on the same folders and works until it waits. This runs for:
- a move, a second Change… to a third folder, a Change… back to the first
- a sign-out, another account, Remove of an album and of a track, each during the move
- a Change… from A to B where the old file can't be deleted, then back to A. The file is freed before the Change… back, after it,
  or only after a restart
- each of them with links (same drive) and with copies (another drive)

Checked **at the stop:** each listed track has a full file under its final name, and no cut file has a final name.
Checked **at the end:** each listed track is whole in exactly one place, the folder in use. `Deleting` is empty. Removed tracks are nowhere. No
`.part` is left. A file of the user's own is unchanged. The server got no request for a track that was already here.

**Also:**
- Random orders of commands, stops and restarts with a fixed seed, with the same checks.
- Old folder away at a start, during a move and at a sign-out, then back. New folder away and full.
- Half a file and a full file already in the new folder. A link to the same folder, also when `Deleting` names a file in it. A crash with a `.part` that is a link.
- The same track as FLAC and as AAC: each file is asked for once.
- The next track moves after mpv got its path: it plays and is not skipped.
- `TheWindowsThreadNeverTouchesTheDisk` with commands during a slow move. Change… returns before the first file has moved.
- The table from "In the app now" again, with before and after in the pull request.
- The full Desktop suites and Coral.Desktop.EmbeddedTests.

**Tests that change:** `MoveTo` gets an `await`, and checks for moved files wait for them. In `DownloadWorkerTests`,
`AssertOnlyMoves` and the waits in `AMoveWaitsFor…` describe today's one long move. They become "a move never runs
beside a download or a delete".

`AMovedFileIsNotTakenForTheOldOne` (`SignOutDownloadsTests`) expects `Deleting` to be empty right after the Change… back. It
will expect the track to stay whole in the other folder until the old file is gone, and then to be in the folder in use.

**Not covered here:** Windows and macOS. CI runs the desktop tests on Linux only.

## Order of work

Each step builds, passes the tests and is its own commit.
1. `DownloadFolders`, files looked up by name, the fix for two file types.
2. `DownloadMove` and the `.part` rule, with their tests.
3. The jobs in the list and the worker, `MoveTo`, the page, and the stop-at-every-step tests.
4. The player.
5. Measure again. Update the comments that describe the old way.

## Open questions

None that stop the work. Assumed:
- **The new drive is full:** the files that don't fit stay in the old folder and play from there, and Coral tries again. No
  text says so, because the task wants no new texts. The user may think all files have moved.
- **An old drive that never comes back:** its tracks stay "downloaded" until the user removes them. Today Coral downloads them
  again by itself after a Change…. This follows the task.
- **Files that an earlier version cut** and that are in the folder in use stay as they are. Remove and Download gets them again.
- **Title:** "Fixed the desktop app standing still while it moves downloads to another folder". The lost music on a full drive gets
  its own changelog line.
