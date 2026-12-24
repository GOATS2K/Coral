# 495: Signing out in the desktop app removes your downloads from the computer

## In the app now

Main 6c7d162a, on Linux. The real window (drawn without a screen, with a silent audio engine) against the coral service.
A temporary test clicked and signed in; it is not in the repo.

1. **Sign out keeps everything.** Signed in as `kiruna` and downloaded an album: 15 files, 96 MB. Clicked Settings >
   Sign out. It asked nothing. The sign-in page came, and all 15 files and the list were still there.
2. **The next user gets them.** Signed in as `second`, a new account. Its Downloads page listed the first user's album
   with its 15 files.
3. **Signing out during a download freezes the window.** Started an album of 27 tracks and signed out during the first
   one. That track was saved, then the window stopped for good (no response for 25 s, then the test ended it).
   `DownloadStore.Work` takes the next track, `Fetch` returns at once because nobody is signed in, and the loop goes
   round without a pause on the window's thread. A 401 uses the same code (`ShellViewModel.SignOut`).

From the code, not seen in a run:
- `ShellViewModel.SignOut` runs for the user's Sign out and for a 401. Neither tells `DownloadStore`.
- `downloads.json` does not say whose downloads it lists.
- `Remove` logs a file it can't delete and forgets it. On Windows this happens to the playing file.
- `downloads.json` is written in place. Closing Coral during the write can leave half a file, and then the list is lost.

## Goal

- The user's Sign out deletes all downloads: finished and running ones, and their list. With downloads it asks first.
- After a 401 the files stay. The same account finds them as they were. For another account they go first.
- Only files that Coral downloaded are deleted.

## What changes

### 1. Which files are deleted (`Services/Downloads.cs`)

- Only the files `downloads.json` names: `<download folder>/<track id>.<container>` and the same name with `.part`. The
  store makes a list of these paths. It never lists a folder to find files to delete, and never deletes a folder.
- The container comes from the server. One that has anything but letters and digits is refused, for downloading and for
  deleting, so a path can't leave the folder.
- Before each delete: a link is left alone, and so is a folder. So nothing behind a link is touched. The check is
  `LinkTarget`; files in OneDrive are normal files to it. A download folder that is itself a link (to a larger disk) works
  as today: the files in it are Coral's.
- The music folders of "Use this computer" are never read here. When the download folder is inside one, the user's own
  files have other names and stay.
- The download folder itself stays, also when it is empty.

### 2. Deleting (`DownloadStore.Clear`)

- `downloads.json` gets a second list, `Deleting`: the full paths that still have to go. `Clear` empties the downloads,
  fills `Deleting` and saves, in one step. The list is empty at once.
- The file is written to a temporary name and then moved into place, so closing Coral can't leave half a list.
- The store's worker (the loop that reads its channel) deletes, off the window's thread, before it fetches anything.
  One loop does both, so a delete and a download never meet. No locks.
- The running download is cancelled first. A file that still lands is in `Deleting`, so it goes too.
- **Coral closes during the delete:** the next start finds `Deleting` and goes on, before anyone signs in.
- **A file that can't be deleted** (open on Windows, no permission, a drive that is away) stays in `Deleting`. The worker
  tries again after 2 s, then every 30 s, and at each start. The other files don't wait for it.
- A path in `Deleting` never counts as downloaded. A new download of the same track waits until the old file is gone.
- A path leaves `Deleting` on the disk before a new file may take it, so no later try and no restart deletes a new file.
  `MoveTo` takes the path out first, then moves. A new download waits until the old file is gone and the list is saved.
- **`downloads.json` can't be saved** (a full disk): nothing is deleted, and the list stays as it was on the screen. Sign
  out stops there: the user is still signed in, and the question shows the reason. Another account can't sign in then,
  because it would see the downloads. The sign-in page shows the reason.
- `Remove`, `RemoveTrack` and `RemoveAll` put a file they can't delete in `Deleting` too, and so does `MoveTo` for a file
  it couldn't move. Without this, Sign out would no longer know about it.

### 3. Sign out (`ShellViewModel`)

- Sign out with downloads on the disk opens the question. Cancel, Esc and a click outside change nothing. With no
  downloads it signs out at once, also when a first download has only started, as on the iPhone.
- After the yes: the saved session goes and `Clear` runs, both before the wait for the server. So closing Coral during
  that wait is covered.
- The server's download jobs are cancelled (`DELETE /api/downloads/jobs/{id}`, as today) before `logout`, within the 2 s
  that Sign out may take today. A job still being made is cancelled when its answer comes. Offline, nothing is sent.
- The question closes when the session ends for another reason. The files then stay.
- Downloads hidden because the server is on this computer are deleted too, and count in the size.
- "Use this computer" and switching back are not Sign out: the session and the downloads stay, as today.

### 4. A 401, and who signs in

- `downloads.json` gets an `Owner`: the server's user id and the username. It is set at sign-in, so it is the same at
  every address of the server. `Clear` removes it.
- After a 401 the files and the list stay. The track being downloaded finishes, and the rest wait for the next sign-in.
  `Next()` gives no work when nobody is signed in. This also ends the freeze.
- At sign-in (also after setting up a server), before the session opens: another owner means `Clear`, then the new owner is
  saved. The new account sees an empty list. The files go in the background, as in part 2.
- **An app updated from an older version** has no owner. With a saved session, the username is known at the start and the
  id comes with `GET /api/Auth/me`. The name is saved at the start, before any request. While only the username is known, the usernames are compared (as #488).
- **No owner at all** (signed out before the update): nobody can tell whose files they are. They stay, and the account
  that signs in becomes the owner, as in #488. Coral doesn't guess from its caches.
- The owner of "Use this computer" signs in another way and never becomes the owner of the downloads. While that
  library is open, the store asks its server for nothing: no jobs and no files. The downloads wait for their own server.

### 5. The question

It uses `ConfirmDialog`, the dialog of "Remove all downloads?", with its red button. Its code is on this branch
(`SignOutQuestion` in `ViewModels/Dialogs.cs`); nothing opens it yet.

| Where | Before | After |
| --- | --- | --- |
| Title | — | Sign out? |
| Text | — | Signing out also removes 96 MB of downloads from this computer. |
| Button | — | Sign out |
| Button | — | Cancel |

- The text and buttons are #488's. The place is the desktop app's own word: "this PC" on Windows, "this Mac" on macOS,
  "this computer" on Linux.
- **Missing in #488: a title.** Its sheet has none, and every desktop dialog has one. "Sign out?" follows "Remove all
  downloads?".
- **When the list can't be saved:** "This computer is out of space." from Updates, for a full disk. For another cause (no
  permission) Coral has no text that fits, so the system's own message shows. The pull request says so.
- Windows shows Sign out before Cancel, as in every dialog.

## Files

| File | Change |
| --- | --- |
| `src/clients/Coral.Desktop/Services/Downloads.cs` | `Clear`, `Deleting`, the owner, no work without a session, the safe write |
| `src/clients/Coral.Desktop/Services/DownloadFiles.cs` | new: which path is Coral's, and deleting one file |
| `src/clients/Coral.Desktop/ViewModels/ShellViewModel.cs` | the question, the order at Sign out, the owner at sign-in |
| `src/clients/Coral.Desktop/ViewModels/Dialogs.cs` | the question (already here) |
| `src/clients/Coral.Desktop/ViewModels/SignInViewModel.cs`, `SetupViewModel.cs` | the reason when another account can't sign in |
| `docs/design/web/README.md` | the question, under Downloads and the Card button |
| `tests/clients/Coral.Desktop.Tests/SignOutDownloadsTests.cs` | new |

No server change. Endpoints used: `DELETE /api/downloads/jobs/{id}`, `POST /api/Auth/logout`, `GET /api/Auth/me`. All
exist.

## Tests

`SignOutDownloadsTests`, with temporary folders and a fake server:
- Sign out with finished, running and waiting downloads: files, `.part` files and list are gone. Jobs are cancelled before
  `logout`.
- These survive: a file next to the downloads, the user's music, a file named like a track id that Coral didn't list, a
  linked folder and what is in it, a link with a download's name and its target, a file outside the folder that a
  bad container points to.
- A download folder that is a link: Coral's files go, the rest stays.
- Coral closes during the delete: a delete that stops halfway, then a new store on the same folders finishes it and lists
  nothing. The same when it closes during the 2 s wait.
- A file that can't be deleted: the others go, it isn't listed, and it goes at a later try. On Linux with a read-only
  folder. On Windows with a file held open; this test runs only on Windows.
- A download of the same track by the next user waits for the old file and is not deleted.
- A file moved to a path that still had to be deleted stays, also after a restart.
- A full disk (`/dev/full`, on Linux): nothing is deleted, still signed in, the reason shows, and it works once there is
  space. Another account can't sign in meanwhile.
- With "Use this computer" nothing is asked for waiting downloads.
- The folder is away at Sign out: the files go when it is back.
- 401, then the same account (also at another address): files and list as they were, and the rest downloads.
- 401, then another account: its list is empty from the start and the files go.
- No owner saved: kept with the same username and with none, deleted with another username.
- 401 and Sign out during a download of many tracks: the window keeps answering. This fails on main today.
- The question: asked with downloads, with the size. Cancel changes nothing. Not asked without downloads.
- "Use this computer" and back: the downloads stay.

Then all desktop tests, and the run from "In the app now" again against the coral service.

CI runs the desktop tests on Linux only. The user runs the test for an open file on a Windows PC in QA:

```
dotnet test tests/clients/Coral.Desktop.Tests -p:SkipFrontendBuild=true --filter "FullyQualifiedName~SignOutDownloadsTests"
```

By hand there: play a downloaded track, sign out, and look in the download folder after about 5 s. The file is gone.

## Changelog

The freeze is a fault of its own, so the pull request names it under "Changelog":
- Signing out in the desktop app removes your downloads from the computer
- Fixed the desktop app freezing when you were signed out during a download

## Open questions

None that stop the work. Assumed:
- Downloads with no known owner stay (part 4).
- Files that an older version couldn't delete are in no list. They stay on the disk, and no account sees them in Coral.
