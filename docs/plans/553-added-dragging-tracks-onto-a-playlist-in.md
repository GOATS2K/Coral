# 553: Drag tracks onto a playlist (desktop and web)

## In the app now

Web (`bun dev` on the `coral` server, 18 playlists, 1280×800) and Desktop (the real window, headless, same server):

- An album row dragged to a playlist does nothing in either app. On web the row can't be dragged at all.
- The title and the cover in the player bar: on web they drag as plain links and no playlist takes them. On Desktop nothing happens.
- The way there today is right-click › Add to playlist › the playlist. The toast is "Added to Running" with Undo.
- Six of the 18 playlists fit in the sidebar at that size. The list scrolls.
- The narrow sidebar has a Playlists icon and no playlists.
- Web has no reordering in a playlist, although the design rules say it has. This task leaves that as it is.
- On web a failed Add to playlist shows nothing.

## Goal

Drag one track, the picked tracks or the player bar's track onto a playlist. It joins at the end, with the toast and Undo
of Add to playlist.

## What changes

- **From:** every track list (album, artist, playlist, More like this, Favourites, Recently played, Tracks, Search,
  Queue, Up next), and the player bar's title and cover. A picked row takes the whole pick, in list order. Another row
  takes itself. Mouse and pen; touch keeps press and hold.
- **Mixes:** on the mix page and in the tracklist panel, a tune that is in the library drags as that track, a "Maybe" too
  (as "Play this track" in its menu). While a mix plays, the player bar's title and cover drag the mix itself, as the bar's
  Add to playlist does. The title in the hand is the mix's.
- **These never drag:** a tune the library doesn't have ("ID - ID", or a name alone). A
  greyed row whose track is gone. The rows in the "Choose track" and "Change track" dialogs. A press in a tune's time field.
- **In the hand:** the cover and the title, or "4 tracks".
- **Desktop, one drag for two places:** a playlist in Coral takes the tracks, another app takes the files (pull request 421).
- **Desktop, rows that change places** (playlist rows, Up next and More like this in Now playing) still do inside their list.
  Once the pointer is over the sidebar, wide or narrow, they can go to a playlist: the list drops its line and keeps its order,
  and the cover and title show from there on.
- **The playlist under the pointer:** an accent ring and the Tile fill.
- **Can't take tracks:** Favourites and Recently played go to .4 during a drag. Letting go on one of them shows a toast that
  says why, and nothing else. Passing over them shows nothing. Every other playlist in the sidebar takes tracks.
- **Offline:** the playlists go to .4 too, and none gets the ring. Over a playlist, Favourites or Recently
  played, the toast says why.
- **Long list:** it scrolls near its top and bottom 40px.
- **Narrow sidebar:** dragging over the Playlists icon opens the playlists beside it, until the drag ends.
- **Escape, or letting go elsewhere:** nothing changes.

The look of all this is built and on this branch. Nothing starts a drag yet.

## Copy (before → after)

One new line. Coral has no line for this case today:

- Web and Desktop, letting go on Favourites or Recently played: — → "Tracks can only go to playlists."

These lines get a new place or time:

- Desktop, offline, over a playlist: — → "You’re offline" / "You can change playlists when you’re back online."
- Desktop, "Can’t find this file." / "Can’t find these files.": at the start of the drag → when the pointer leaves the window.
- Web, offline, over a playlist: — → "Can’t reach the server."
- Web, an add that fails (also from the menu): — → the server's message, for example "Playlist or track not found." With no
  answer from the server: — → "Couldn’t reach the server." Desktop does this today.

## Web: the browser's own drag, as Queue and Up next

- `state/trackDrag.ts`: `startTrackDrag(e, tracks)` sets the atom, gives the browser the chip as the drag image and
  removes the link a title or cover carries. The end of the drag clears the atom.
- `ui/TrackRow.tsx`: a row can be dragged with a mouse or pen, unless it has the new `noDrag`. A press with Shift, Ctrl or ⌘ already stops a drag.
  Queue and Up next keep their own drag for the order.
- `ui/Tracklist.tsx`: `noDrag` on tunes without a `track` (their row has a made-up track with the tune's id, which the server
  refuses), on a row while its time is edited, and on the dialog's rows. Greyed rows are `GoneRow`, which has no drag.
- `pages/Queue.tsx`, `ui/NowPlaying.tsx`: `effectAllowed` becomes `copyMove`, else a playlist can't take the row.
- `ui/Player.tsx`: the title and the cover, with the playing track (the mix itself while a mix plays).
- `ui/TrackDrag.tsx`: a playlist row takes the drop through `addTracksToPlaylist`. Favourites and Recently played show their
  toast.
- `ui/Shell.tsx`: the Playlists icon opens the list. The sidebar's list scrolls near its edges. Checked: Chromium does
  that itself, Firefox doesn't.
- `lib/menus.tsx`: the toast when an add fails, with the `APIError`'s message. The API client already puts the server's
  message there, or "Couldn’t reach the server." when nothing answers.

- `index.css`, an old bug on main: with many playlists the sidebar's search field is squeezed to about 18px. It gets
  `flex: none` and is 36px again. The logo line above it can shrink too (40px to about 34px), so it gets the same. The
  account row is checked with them.

## Desktop: on top of pull request 421

421 (branch `feat/drag-files-out`) drags tracks into other apps as files, with Avalonia's `DragDrop`. Its `Views/FileDrag.cs`
becomes the one drag for both.

- **421 is in main when the build starts:** build on `FileDrag`, as below.
- **421 is still open** (it was when this was built): do not merge its branch. A small `Views/TrackDrag.cs` does the drag to playlists alone, with
  Avalonia's `DragDrop`, the marker, the same 8px and the same start rules. It has no files. What it needs from 421
  (the pick that stays on a press, `TracksToDrag`) is copied word for word, so the two are easy to join. Whichever merges
  second joins them into one drag.

With 421 in main these are done, so they are out of this task:

- A plain press on a picked row keeps the pick until the button is up.
- `TracksToDrag`: the picked tracks in list order, also rows of the Tracks page that are not loaded.
- No drag from greyed rows or the Queue's handles.
- The player bar gives the playing track, the mix itself while a mix plays.

What changes in `Views/FileDrag.cs`:

- **Start:** after 8px from track rows and the player bar, as now. Rows that change places start it outside the window, as
  now, and new: as soon as the pointer is over the sidebar or the narrow sidebar.
- **Data:** the files, and a marker that says these are Coral's tracks. The tracks stay in the shell. A playlist only takes a
  drag with the marker, so files from other apps do nothing there.
- **Without files:** today it only starts where Coral can show the files (`CanShowFiles`). It will start everywhere, for
  example with a server on another machine. Then only playlists take the tracks.
- **While the files are looked up:** the cover and title follow the pointer at once. Letting go on a playlist in that time
  adds the tracks.
- **A missing file:** the track can still go to a playlist. The toast shows when the pointer leaves the window.
- **New rows:** the known tunes of a mix (`TuneRowViewModel`). Playlists and other apps both take that tune's track. A press
  in the time field starts nothing.
- **In the window:** `DragOver` moves the chip, finds the playlist, opens the narrow sidebar's list and scrolls a long list.
  A drop on Favourites or Recently played shows the toast.
  `Drop` adds.

The rest:

- `Views/PlaylistView.axaml.cs` and `NowPlayingPanel.axaml.cs`, a bug on main found on the way: their clean-up for a lost
  pointer never ran, because Avalonia sends that event directly and they listened to it bubbling. A list now drops its line
  when the drag goes to the sidebar, and also when the system cuts a drag off.
- `ViewModels/TrackDrag.cs`: the dragged tracks and the drop, through `AddToPlaylist`.
- `Views/Controls/OfflineMarks.cs` (done): it no longer forces full opacity, so a style can grey a playlist.

Checked before 421, in Avalonia 11.3.23's source and with a throwaway test on the real main window and the `coral` server:

- Linux has no drop from other apps, but a drag inside the app works. Avalonia runs it itself there
  (`InProcessDragSource`), and the headless tests use the same code.
- An album row dropped on a playlist reached it and played nothing. Escape gave no drop. A click still played.
- A playlist row reached the sidebar and the playlist kept its order. A drag within the list still reordered.

## Docs

`docs/design/web/README.md`: "Dragging into other apps" from 421 and the rules above ("Drag to a playlist") become one part.

## Tests

- Web, new `e2e/track-drag.spec.ts` (tagged `@firefox`): one track, a pick in list order, title, cover, Undo, Queue and Up
  next rows, Escape (Chromium), letting go elsewhere, offline, Favourites and Recently played with
  their toast, a failed add, the narrow sidebar, scrolling. The search field is 36px and the logo line 40px with 18 playlists
  in a low window. A mix: a known
  tune drags, a tune by name and "ID - ID" don't, the time field still takes the mouse. A failed add shows the server's
  message for a 404 and "Couldn’t reach the server." without an answer. A click, double click, Shift and Ctrl still do what they did. Run with it: `picking`, `playlist`, `toast`, `resizable-bars`, `tracks`,
  `search`, `mixes`.
- Desktop, 421's `FileDragTests` get: a drop on a playlist (one track, a pick in list order, the player bar, a mix's known
  tune), Undo, Escape, letting go elsewhere, offline, Favourites and Recently played with their toast,
  the narrow sidebar, scrolling. A playlist row and an Up next row that
  reach the sidebar, and a reorder that still works. A greyed row that reorders and never reaches another playlist. No files,
  a slow file lookup, files from another app over a playlist, and a drag outside the window that still gives the files. Run
  with them (without 421 the same cases go in a new `TrackDragTests`, less the ones about files): `PickRows`, `PlaylistReorder`, `Offline`, `ResizableBars`, `Tablet`, the mix and the Up next tests.
- `TrackDragViewTests` (on this branch) draws the desktop states with real music.
- The pull request's checks run the whole suites.
- By hand on real machines, before merge: files into another app and tracks to a playlist, on Windows and macOS, and a pen on
  Windows. This box has neither.

## Merge

Not before 2.1.0-beta.3 is out.

## Open questions

- **Favourites:** a drop there could add to favourites. The plan leaves it out, since the task asks for playlists.
- **macOS:** Avalonia puts the system's documents icon at the pointer in every drag, and offers no way to change it. The chip
  shows next to it.
- **Pen on Windows:** Windows runs the drag from the mouse button's state. If a pen can't start or end it, pen drags on
  Windows need Coral's pointer drag, about 30 lines more.

## Size

About 335 lines of app code, without tests and without 421's own: web 135 (70 are on this branch), desktop 200 (90 are on
this branch). With 421 still open, desktop is about the same: no files, and about 20 lines copied from 421.
