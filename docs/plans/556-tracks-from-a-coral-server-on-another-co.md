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

## From task 553 (merged, PR #427)

- `Views/FileDrag.cs` is the one drag for playlists and files. `ShellViewModel.Dragged`, `DraggedTracks` and `DropOn` hold the
  tracks and the drop on a playlist. The chip in the window is `DragChip`.
- Its state `_looking` is what this task needs: Coral still holds the pointer, the chip follows it, letting go on a playlist
  adds the tracks, Escape ends it. The system's drag has not started.
- The merged code is the code this plan was written against.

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
- **Tried by QA on a Mac**, into Finder: it refused every drag, because Coral's marker was an item of its own and macOS drags each
  item as a separate thing. The marker now sits on the first file (`FileDrag.Mark`, the same as in the branch `fix/mac-drag-files-out`).
  With that change one file, four picked files, a 19.6 MB FLAC on a slow connection and a 638 MB file arrived byte for byte.
- **Not tried by the planner:** Explorer, Finder, Ableton Live, a pen. This box has none of them. The first build step is only the late start,
  tried by hand on Windows and macOS with a slow server (see Tests). If it fails there, the plan comes back to the user.
  The build agent has no such computer. Finder is done (above). Windows and Ableton Live are still to do before the merge.
- **Tried after the build**, the real app on X11 with the `coral` server and fetching switched on for the try: the chip outside the
  window, the late start, letting go early and the "Ready" toast, going back into the window.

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
- A file there is given again, with no fetch, only when it is the server's file of now (next part). Else, for example after a tag
  or cover edit, or when two discs use one name, the new file goes to the next folder, "<Artist> - <Album> (2)". An existing file is
  never written over, so a set that uses the older one still works.
- Characters and names that this computer can't store become "_". The name comes from the server, so any path in it is cut off.

## Is it still the server's file

The size alone does not tell. Coral's tag editor lets the padding take up a change, so an edited FLAC or MP3 often keeps its size.
Coral writes the edit to a new copy that takes the file's place, so the time of the last write does change. Undo does the same.

- `file-info` gets `modifiedAt`. It reads the size and the time from the file on the disk, since the database can be behind.
- Coral gives each original it saves the server's time as the file's own last-write time. The file carries its version, so no list is
  needed. An app that writes into the file changes the time too, and the next drag gives a fresh original.
- **While the server answers, every drag asks `file-info` first.** A dragged file or a download is given again only when the size and the
  time are the server's (2 seconds of difference are allowed, for drives that store times in 2-second steps). Else it is fetched.
- The time is read before the bytes. An edit during a fetch then leads to one more fetch at the next drag, never to an old file.
- No `modifiedAt` (an older server, or the file's drive is away): nothing is reused.

## Downloaded tracks

- An original on this computer is copied to its real name and given at once, with no fetch. It takes its size on the disk a second
  time. The copy goes through a temporary name, like a fetch.
- It counts as the original when every download with the track has "Original quality", and while the server answers, its size and time are the server's.
  An AAC copy is never given: the original is fetched.
- The server's download plan sends `fileModifiedAt` for a file it does not convert, and `DownloadTransfer` sets it on the file before its
  final move. A download that moves to another drive keeps the time.
- A download from before this has the time it was saved, so Coral can't tell its version. Its first drag fetches the original.
- Offline: the name has to be known. The server's download plan gets `fileName`, and downloads.json keeps it. A download from before
  this has no name, so it needs the server. Offline Coral can't ask for changes: it gives the original it downloaded,
  when the file has the size and time the server's plan gave. A converted copy that a removed download left has another time.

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
  `DownloadTransfer` as `<track id>.audio.part` in the album's folder, sets the server's time and moves it to its real name. A connection that ends early is an error today already. Used only on the
  UI thread, with one running task per track, so it needs no lock.
- `Views/FileDrag.cs`: the start of the fetch, the chip window, the late start of the system's drag, letting go.
- `Services/DownloadTransfer.cs`, `DownloadList.cs`: `FetchResult.Failed` says when the disk is full. A saved original gets the server's time.
- `Services/DownloadFiles.cs`: a copy to another drive keeps the time.
- `Services/DownloadModels.cs`, `DownloadStore`: `FileName` in an entry, and the original of a track.
- `Api/CoralApi.cs`: `TrackFileNow`, the `file-info` call that never takes a saved answer, or an old one would hide a change. Track details keeps
  `TrackFileInfo`, which shows the saved answer offline.
- Server: `ModifiedAt` in `TrackFileInfoDto` and `TracksController`, `FileName` and `FileModifiedAt` in `DownloadTrackDto` and `TrackDeliveryService`. Then `openapi.json`, `schema.d.ts` and `Models.g.cs` as the tools write them.
  Added fields need no new `VERSION`: 2.1.0 is not released yet.
- `docs/design/web/README.md`: "Into other apps" and Downloads.

## Tests

- `DragFilesTests` in `Coral.Desktop.EmbeddedTests`, a real server over HTTP: the same bytes, again after a tag edit that keeps the size, and after its Undo.
- New `DragFilesTests`: real name and same bytes, a copy of a download, an AAC download is fetched instead, offline with and without a saved
  name, reuse, a file edited on the server with the same size (a dragged one and a downloaded one) is fetched and goes to "(2)", the
  older file stays, an edit during the fetch, no `modifiedAt`, a download from before this, a file another app changed, names Windows can't store, a path in the name, a cut connection, full disk, Location gone,
  no half file under a real name in any of these, one fetch for the same track twice, sign out.
- `EveryDraggedItemIsAFile` in `FileDragTests`, taken over from `fix/mac-drag-files-out`: no dragged item is without a file.
- New `RemoteDragTests`, the real window with a server on another computer: no request after a press, click, reorder, hover or drop on a playlist. A fetch only after leaving
  the window. List order. Letting go early, then the second drag at once. Escape. Back into the window. Each toast. Nothing on Linux.
- Run with them: `TrackDragTests` (553), `DownloadTests`, `DownloadListTests`, `DownloadWorkerTests`, `OfflineViewTests`, `ShowInExplorerTests`,
  and the server's tests for the new fields: a real `TagWriter` edit that keeps the size, and its Undo, change `modifiedAt`. `DownloadWorkerTests`
  checks that a move to another drive keeps the time. The pull request's checks run the whole suites.
- **By hand, before merge, on Windows and macOS** with a server on another computer: a small and a very large file into Explorer or
  Finder, and into Ableton Live's arrangement and browser. Hold still when the file gets ready, then move. Let go early, then drag again.
  Two screens with different scale. Four picked tracks. A downloaded track offline. A local library still works as before.

## Limits

- After a crash during a fetch, a `.part` file can stay in the album's folder. The next drag of that track replaces it.

- A program on the server that changes a file and keeps both its size and its time is not seen.
- Two files of one album folder with the same name, size and time (two discs of WAV files) count as one file.
- A drive that does not store the time gets a new copy at each drag.

## Open questions

- Is the folder read right? If the system's Downloads folder was meant, only the base path changes.

## Next tasks

- Drag files into other apps on Linux. Avalonia 11.3 has no support for it, also with local music.

## Size

Planned: about 315 lines of app code, without tests and generated files. Built: 573 added and 38 removed (desktop 551, server 22).
The files' part (`DragFiles`) and the pointer's part (`FileDrag`) are each about twice what was planned.
