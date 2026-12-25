# 526: Changing the download folder in the desktop app no longer stops the window

## In the app now

Main 565cfa20 on Linux: the real window (drawn without a screen), with real albums from the coral service.
- **Another drive at 40 MB/s (simulated):** the window stood still for 1.4 s for 53 MB. 50 GB would take about 20 minutes.
- **A drive that is too small loses music:** of 5 files, one was cut and two were empty. Coral deleted the three full ones
  in the old folder and still showed all 5 as downloaded.
- **Closed halfway (simulated):** the moved track downloaded again, and its copy stayed in the new folder.

## The rule

Copy to `<name>.part` in the new folder, flush it to the drive (`Flush(flushToDisk: true)`), rename it, then delete the old
file. Without the flush, the last files can be only in memory when the drive is unplugged. On the same drive, one rename. While the old folder has a file, **that one counts**, and the one in the new folder is copied over.

## What changes

`downloads.json` gets two optional fields: `Location` (the folder in use) and `MovingFrom` (folders that still hold files to
move). Without them, the folder in the preferences counts, as today.

1. **Change… returns at once.** The worker checks the new folder, saves the two fields and answers. It then moves one file
   per job, after deletes and downloads. If the save fails, nothing changes and today's line for a bad folder shows.
2. **Music plays.** A track plays from the folder its file is in. mpv can have an old path for the next track. When a local
   file can't be opened, the player asks for its path once more and plays the new one. Else it skips, as today.
3. **Closing.** The next start reads `MovingFrom` and goes on. A folder leaves the field when none of the listed files, or
   their `.part`, is in it.
4. **New drive full or unplugged.** The `.part` goes, and the old file stays and plays. Coral tries again after 30 s. When the
   old folder is away, its tracks stay "downloaded" and wait for it.
5. **Remove, sign out, a second Change….** The file being copied is stopped first, and its `.part` goes. Remove and sign out
   then delete in all these folders, by #495's rules. A second Change… first puts copies of files that are still in the old
   folder into `Deleting`, so half a file never replaces a full one. Then the folder that was in use joins `MovingFrom`, and the
   new one leaves it if it was there. So a change from A to B and back to A ends with A in use and only B in `MovingFrom`.

**A path in the new folder that is still in `Deleting`** leaves the saved list before the move writes to it, as today (`Take`).

**Two checks at Change…, and again when a start goes on with a move**, with a small empty test folder:
- Made in the new folder, then looked for in the folder that was in use and in **every** folder in `MovingFrom`. Where it is
  visible, the two are the same folder by another path. Coral keeps the path it knows, and that folder is never in
  `MovingFrom` while it is in use. So no file is copied onto itself or deleted as the old one.
- `Directory.Move` from the old folder to the new one works only on the same drive (tried on Linux). Then a plain rename is
  enough. Else Coral copies.

## Files

About 250 lines of app code, in `src/clients/Coral.Desktop`:
- `Services/DownloadMove.cs` (new): moves one file and says how it ended.
- `Services/DownloadFiles.cs`: the copy and the two checks.
- `Services/DownloadList.cs`, `DownloadWorker.cs`, `DownloadModels.cs`: the two fields, where a file is, the move job.
- `Services/Downloads.cs`, `ViewModels/DownloadsPage.cs`: `MoveTo` is awaited.
- `Playback/Player.cs`, `ViewModels/ShellViewModel.cs`: the second look for a path.

No server change, no new looks or texts, no locks.

## Tests

One for each of the five cases, and one for the same folder by another path (a link): a Change… to a link
to the folder in use, and from A to B and then to a link to A. Case 5 is one test with Remove, sign
out and a second Change… as its inputs. Today's tests for moving wait for the files. Then the full Desktop suites, and the
runs from "In the app now" again. Windows and macOS are not covered: CI runs these tests on Linux only.

## Next tasks

- The same track downloaded as FLAC and as AAC: only one file counts, and Coral downloads the other again and again.

## Open questions

None. All five cases can be done simply. When the new drive is full, no text says that files stayed in the old folder,
because this task adds no texts.
