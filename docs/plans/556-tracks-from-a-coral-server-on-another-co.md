# 556: Drag tracks from a server on another computer into other apps

## In the app now

- The real window, headless, on the `coral` server, which is not on this computer: "Archangel" dragged from its album row out
  of the window. No drag started, no toast, nothing played. The row's menu has Download and no "Show in Explorer".
- `FileDrag` returns on the press when the files are not on this computer. By the code that is the same for a downloaded track.
- The original comes over the API the app already uses. Tried on 6 tracks (m4a, FLAC, MP3): the bytes from
  `/api/stream/tracks/{id}` with `delivery=original&quality=original` have the same SHA-256 as the file in the library.
  `/api/tracks/{id}/file-info` gives the real name and the size, also to users who are no admin.
- The link takes 3 to 35 ms and a 15 MB FLAC about 45 ms, on this box's network. Over a 50 Mbit/s line 30 MB takes about 5 s.
- A download is saved as `<track id>.flac`, so another app would get a wrong name.

## Goal

A drag out of the window works the same with a server on another computer. The other app gets the original file, whole, with
its real name.

## From task 553 (branch read, PR #427 not merged yet)

- `Views/FileDrag.cs` is the one drag for playlists and files. `ShellViewModel.Dragged`, `DraggedTracks` and `DropOn` hold the
  tracks and the drop on a playlist. The chip in the window is `DragChip`.
- Its state `_looking` is what this task needs: Coral still holds the pointer, the chip follows it, letting go on a playlist
  adds the tracks, Escape ends it. The system's drag has not started.
- Everything on that branch could be read. This plan is for the code after that merge.

## When it fetches, and when the system's drag starts

1. The drag starts as in 553. With a server on another computer Coral stays in `_looking` and starts no system drag.
   Playlists take the tracks at once.
2. **The fetch starts when the pointer leaves the window** with tracks in the hand. A press, a click, a reorder, a drag to a
   playlist and a pointer that passes over start nothing.
3. The files are complete: **the system's drag starts on the next pointer move**, with real paths. Moving makes it a real mouse
   event with the current place, which macOS needs (see below).

A drag that starts before the file is complete was rejected:

- Avalonia gives Windows a list of paths (`CF_HDROP`). It can make the list late, but only by blocking Coral's window and the
  app that asks. The app decides when it asks, and may do so as soon as the pointer enters it.
- A path to a file that still grows is a half file. That must never happen.
- Virtual files (Windows `FILECONTENTS`, macOS file promises) are not in Avalonia 11.3.23. They would need our own COM and
  Objective-C code.

What this means for the user: while Coral fetches, the other app shows no drop mark, and holding over the taskbar or the Dock
does not open an app. The other app has to be visible already.

### What was tried, and what was not

- **Linux, tried** (X11 in Xvfb, a small Avalonia 11.3.23 app, a second X11 window that takes drops, a synthetic mouse): with
  the button held, moves arrive until 300 px outside the window. A small topmost window that follows the pointer does not break
  that. The system's drag can start more than a second later, outside the window. The other window got no drag message:
  Avalonia's Linux drag works only inside Coral. So other apps get no files on Linux, and that is true for local music too.
  **On Linux nothing is fetched.** Playlists still work.
- **Windows and macOS, read only** in Avalonia's source. Windows: the mouse stays captured outside, and `DoDragDrop` reads the
  button's state, so a late start should work. macOS: the drag needs a mouse event. Without one Avalonia makes one up from the
  old position, so Coral waits for a move.
- **Not tried:** Explorer, Finder, Ableton Live, a pen. This box has none of them. The first build step is only the late start,
  tried by hand on Windows and macOS with a slow server (see Tests). If it fails there, the plan comes back to the user.

## Letting go

- **On a playlist, or anywhere in the window, or Escape:** the fetch stops and its half file is deleted.
- **Outside, too early** (the user's choice): the fetch goes on. A toast shows the progress, then says that it is ready. The
  second drag gives the files at once.
- The same track in two drags is fetched once. Sign out and closing Coral stop a fetch and delete its half file.

## Where the files live

The user's answer: "The same downloads folder as the user would normally use." Read as Coral's own folder, Downloads › Location
(~/Music/Coral by default).

- The path is `<Location>/<Artist> - <Album>/<the file's real name>`. The folder per album is needed: many albums have an
  "01 - Intro.flac".
- **Coral never deletes them.** Remove download, Remove all downloads and Sign out delete only files with the names Coral
  gives (`<track id>.<type>`), as today. A changed Location leaves dragged files where they are, so a set that points at one
  still finds it. The user deletes them in Explorer or Finder.
- They are no downloads: not in the Downloads list, not played offline.
- A file with that name and the server's size is there already: it is given again, with no fetch. Another size (the file changed
  on the server, or two discs use one name): the next folder, "<Artist> - <Album> (2)". An existing file is never written over.
  A changed file with the same size gives the older copy.
- Characters and names that this computer can't store become "_". The name comes from the server, so any path in it is cut off.

## Downloaded tracks

- An original on this computer is copied to its real name and given at once, with no fetch. It takes its size on the disk a second
  time. The copy goes through a temporary name, like a fetch.
- It counts as the original when every download with the track has "Original quality", and when the server answers, its size is the server's.
  An AAC copy is never given: the original is fetched.
- Offline: the name has to be known. The server's download plan gets `fileName`, and downloads.json keeps it. A download from before
  this has no name, so it needs the server once per drag.

## Several tracks

One after the other, in list order, with one progress for all. The drag starts when all are there. A track whose file the server
no longer has is left out, as today. Any other error stops the rest. What is there already stays for the next try.

## Design (on this branch, nothing uses it yet)

- `Views/DragFetchWindow.axaml`: the chip outside the window. It is 553's chip with a second line and a 20px ring in the accent. It is its own small
  window, since Coral's window can't draw outside itself. It shows after 200 ms, so files that are here already don't make it flash.
- `ViewModels/DragFetch.cs`: its text and progress.
- Letting go too early, ready, and the failed cases are the existing toast, with the track's cover.
- When the system's drag starts, the chip goes and the system shows its own pointer.

## Copy (before → after)

- Chip: — → "Archangel" / "Getting file"
- Chip, several: — → "4 tracks" / "Getting 4 files"
- Toast after letting go early: — → the same two lines, with a bar
- Toast when done: — → "Archangel" / "Ready. Drag it again."
- Toast when done, several: — → "4 tracks" / "Ready. Drag them again."
- Server away: — → "Couldn’t reach the server." (Coral's line today)
- Disk full: — → "This computer is out of space." (Coral's line today)
- Location gone or read-only: — → "Coral can’t save to the download folder."
- The server has no file: — → "Can’t find this file." / "Can’t find these files." (Coral's lines today)
- Any other error: — → "The download stopped. Try again." (Coral's line today)

A failure shows its toast at once and takes the chip away. The tracks stay in the hand, so a playlist still takes them.

## Files

- `Services/DragFiles.cs` (new): gives the paths for tracks. It looks for the file, copies the download, or fetches it with
  `DownloadTransfer` as `<track id>.<type>.part` in the album's folder, checks the size and moves it to its real name. Used only on the
  UI thread, with one running task per track, so it needs no lock.
- `Views/FileDrag.cs`: the start of the fetch, the chip window, the late start of the system's drag, letting go.
- `Services/DownloadTransfer.cs`, `DownloadList.cs`: `FetchResult.Failed` says when the disk is full. Downloads behave as before.
- `Services/DownloadModels.cs`, `DownloadStore`: `FileName` in an entry, and the original of a track.
- `Api/CoralApi.cs`: `TrackFileInfo`, which the server has already.
- Server: `FileName` in `DownloadTrackDto` and `TrackDeliveryService`. Then `openapi.json`, `schema.d.ts` and `Models.g.cs` as the tools write them.
  An added field needs no new `VERSION`: 2.1.0 is not released yet.
- `docs/design/web/README.md`: "Into other apps" and Downloads.

## Tests

- New `DragFilesTests`: real name and same bytes, a copy of a download, an AAC download is fetched instead, offline with and without a saved
  name, reuse, another size goes to "(2)", names Windows can't store, a path in the name, a cut connection, full disk, Location gone,
  no half file under a real name in any of these, one fetch for the same track twice, sign out.
- `FileDragTests` get a server on another computer: no request after a press, click, reorder, hover or drop on a playlist. A fetch only after leaving
  the window. List order. Letting go early, then the second drag at once. Escape. Back into the window. Each toast. Nothing on Linux.
- Run with them: `TrackDragTests` (553), `DownloadTests`, `DownloadListTests`, `DownloadWorkerTests`, `OfflineViewTests`, `ShowInExplorerTests`,
  and the server's delivery tests for `fileName`. The pull request's checks run the whole suites.
- **By hand, before merge, on Windows and macOS** with a server on another computer: a small and a very large file into Explorer or
  Finder, and into Ableton Live's arrangement and browser. Hold still when the file gets ready, then move. Let go early, then drag again.
  Two screens with different scale. Four picked tracks. A downloaded track offline. A local library still works as before.

## Limits

- After a crash during a fetch, a `.part` file can stay in the album's folder. The next drag of that track replaces it.

## Open questions

- Is the folder read right? If the system's Downloads folder was meant, only the base path changes.

## Next tasks

- Drag files into other apps on Linux. Avalonia 11.3 has no support for it, also with local music.

## Size

About 290 lines of app code, without tests and generated files: desktop 285 (51 are on this branch), server 5.
