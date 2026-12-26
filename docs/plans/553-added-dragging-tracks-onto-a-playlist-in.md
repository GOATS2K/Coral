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
  (as "Play this track" in its menu). While a mix plays, the player bar shows the tune of the moment, and that tune drags.
- **These never drag:** a tune the library doesn't have ("ID - ID", or a name alone), in the list and in the player bar. A
  greyed row whose track is gone. The rows in the "Choose track" and "Change track" dialogs. A press in a tune's time field.
- **In the hand:** the cover and the title, or "4 tracks".
- **The playlist under the pointer:** an accent ring and the Tile fill.
- **Can't take tracks:** Favourites and Recently played go to .4 during a drag. Every other playlist in the sidebar takes tracks.
- **Offline:** the playlists go to .4 too, and none gets the ring. Over a playlist, the toast says why.
- **Long list:** it scrolls near its top and bottom 40px.
- **Narrow sidebar:** dragging over the Playlists icon opens the playlists beside it, until the drag ends.
- **Escape, or letting go elsewhere:** nothing changes.

The look of all this is built and on this branch. Nothing starts a drag yet.

## Copy (before → after)

No new words. These lines get a new place:

- Desktop, offline, over a playlist: — → "You’re offline" / "You can change playlists when you’re back online."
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
- `ui/Player.tsx`: the title and the cover, with the tune's track while a mix plays.
- `ui/TrackDrag.tsx`: a playlist row takes the drop through `addTracksToPlaylist`.
- `ui/Shell.tsx`: the Playlists icon opens the list. The sidebar's list scrolls near its edges. Checked: Chromium does
  that itself, Firefox doesn't.
- `lib/menus.tsx`: the toast when an add fails, with the `APIError`'s message. The API client already puts the server's
  message there, or "Couldn’t reach the server." when nothing answers.

## Desktop: Avalonia's DragDrop

As the user asked: the later task adds the audio files to the same drag. This task puts no files in it.

Checked in Avalonia 11.3.23's source, and with a throwaway test on the real main window and the `coral` server:

- Linux has no drop from other apps, but a drag inside the app works. Avalonia runs it itself there
  (`InProcessDragSource`), and the headless tests use the same code.
- An album row dropped on a playlist reached it and played nothing. Escape gave no drop. A click still played.
- A playlist row reached the sidebar and the playlist kept its order. A drag within the list still reordered.

How:

- `Views/TrackDrag.cs` (new), one for the window. It starts `DragDrop.DoDragDropAsync` after 4px on a row, the title or
  the cover. The data is a marker; the tracks stay in the shell. `DragOver` moves the chip and finds the playlist.
  `Drop` adds.
- Rows that reorder (a playlist, Up next) keep Coral's pointer drag inside their list. Once the pointer is 20px left of
  the list, `TrackDrag` takes over, and the list drops its line. The Queue's handles only reorder; the rest of a Queue
  row drags to a playlist.
- What a row gives: a `TrackRowViewModel` its track, a `TuneRowViewModel` its tune's track. With `Gone` set, or without a
  library track, `TrackDrag` never starts, also when a greyed playlist row is pulled left of its list. That row still
  reorders as now.
- `Views/MainWindow.axaml.cs`: a plain press on a picked row clears the pick today, so a pick could never be dragged. It
  will clear on release, unless a drag began. A press on any other row clears it as now.
- `ViewModels/TrackDrag.cs`: the dragged tracks and the drop, through `AddToPlaylist`. The Tracks page loads picked rows
  that have no data yet, as the pick's menu does.
- `Views/Controls/OfflineMarks.cs` (done): it no longer forces full opacity, so a style can grey a playlist.

## Docs

`docs/design/web/README.md`: a "Drag to a playlist" part with the rules above.

## Tests

- Web, new `e2e/track-drag.spec.ts` (tagged `@firefox`): one track, a pick in list order, title, cover, Undo, Queue and Up
  next rows, Escape (Chromium), letting go elsewhere, offline, a failed add, the narrow sidebar, scrolling. A mix: a known
  tune drags, a tune by name and "ID - ID" don't, the time field still takes the mouse. A failed add shows the server's
  message for a 404 and "Couldn’t reach the server." without an answer. A click, double click, Shift and Ctrl still do what they did. Run with it: `picking`, `playlist`, `toast`, `resizable-bars`, `tracks`,
  `search`, `mixes`.
- Desktop, new `TrackDragTests`: the same cases, plus a reorder, a press on a picked row, and a greyed row that
  reorders and never reaches another playlist. Run with it: `PickRows`,
  `PlaylistReorder`, `Offline`, `ResizableBars`, `Tablet`, the mix and the Up next tests.
- `TrackDragViewTests` (on this branch) draws the desktop states with real music.
- The pull request's checks run the whole suites.
- By hand on real machines, before merge: a pen on Windows, and macOS. This box has neither.

## Open questions

- **Favourites:** a drop there could add to favourites. The plan leaves it out, since the task asks for playlists.
- **macOS:** Avalonia puts the system's documents icon at the pointer in every drag, and offers no way to change it. The chip
  shows next to it.
- **Pen on Windows:** Windows runs the drag from the mouse button's state. If a pen can't start or end it, pen drags on
  Windows need Coral's pointer drag, about 30 lines more.

## Size

About 345 lines of app code, without tests: web 130 (70 are on this branch), desktop 215 (90 are on this branch).

## Next tasks

- #555, or the one after 554: the same desktop drag gives other apps the audio files.
