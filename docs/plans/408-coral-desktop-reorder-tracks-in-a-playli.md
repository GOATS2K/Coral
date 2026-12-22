# 408: Coral.Desktop reorders tracks in a playlist

## Goal

The user drags a track to another place in one of their playlists on Desktop. The new order shows at once and is
saved on the server. iOS already does this (`Playlists.move(_:in:to:)`); the server has
`PUT /api/playlists/{playlistId}/tracks/{playlistTrackId}/position` with `{ position }` (0-based, returns the playlist).
No server change.

## Decisions

- **Whole-row drag**, as the Up next panel does: press on a playlist row with the mouse or pen and move 4 px. A
  handle (the Queue page's drag glyph, 18 px, secondary) shows on hover, as a hint. It sits at the right end of the
  title column, 16 left of the duration (and the Key and BPM cells). The duration stays where it is in every state:
  the first design put the handle after the duration, and the row's trailing slot (its 12 px gap, then the handle)
  pushed the duration left. Titles keep 36 px free at their end for the handle. Touch never
  starts a drag. Right-click still opens the menu, a click still plays (a drag captures the pointer, so letting go
  never plays).
- **While dragging**: the row keeps the Row hover fill and its handle. A 2 px accent drop line (`Page.AccentFill`, r1)
  marks the gap the pointer is nearest (row midpoints). Near the top or bottom 40 px of the page's scroller, the page
  scrolls (the Up next panel's edge scroll). Letting go outside the list cancels.
- **Keyboard**: on a focused playlist row, Alt+↑ and Alt+↓ move it one place. Focus stays on the moved row.
- **Only the playlist's own rows.** More like this rows never drag, and nothing drops into More like this.
- **Move the entry**: the call names the `playlistTrackId` (`TrackRowViewModel.PlaylistTrackId`), so a track that is
  in the list twice moves the right copy.
- **Offline** (server on another machine, `Shell.Offline`): the handle shows at .4 on hover. A drag or Alt+↑/↓ does
  not move anything and shows the offline toast. Embedded mode is never offline.
- **Save**: the page moves the row at once, then sends the move. Moves are sent one after another (each waits for the
  one before; no lock, the page owns the order on the UI thread). The server's answer is shown when no newer move is
  waiting. If a save fails, pending moves are dropped, the order the server last confirmed comes back, and a toast
  says so.
- **Queue**: unchanged. iOS's `move` only changes the playlist, never the queue, so Desktop does the same. A queue
  started from this playlist keeps its order; the next Play on the page uses the new order. The playing row stays
  marked.
- **Favourites: left out.** `PUT /api/favorites/tracks/{playlistTrackId}/reorder` exists and works on the user's Liked
  Songs entries, but its body is a bare `int` (not `{ position }`), it answers with no body, and no app calls it.
  Desktop's Favourites shows tracks by `Position`, so it could reorder later with the same view code. Said in the PR.

## Copy (before → after)

- Handle tooltip: — → "Drag to reorder" (the Queue page's line)
- Failed save toast: — → "Couldn’t move <title>"
- Offline toast: — → "You’re offline" / "You can change playlists when you’re back online."
- Playlist row accessible description: "… Actions: Shift+F10" → "… Actions: Shift+F10. Move: Alt+Up or Alt+Down."

## Changes

- `Api/CoralApi.cs`: `Task<PlaylistDto> MovePlaylistTrack(Guid playlistId, Guid playlistTrackId, int position, CancellationToken ct)`
  on `ICoralApi` and `CoralApi` (PUT with `SetPlaylistTrackPositionRequest`, already in `Models.g.cs`).
- `ViewModels/LibraryPages.cs` (`PlaylistPageViewModel`):
  - keep the entries (`PlaylistTrackDto`) beside `_tracks`, and the last order the server sent;
  - `bool CanReorder => !Shell.Offline`;
  - `Move(int from, int to)`: offline → toast; same place or out of range → nothing; else `Tracks.Move`, `_tracks`
    and entries updated, rows play from their current index (the closure reads the row's place at click time), then
    the save as above. Failure: restore, `Shell.Failed(e)` (an unreachable server still goes offline), toast.
- `ViewModels/Rows.cs`: nothing new beyond what the index lookup needs (Index is fixed today; the play closure stops
  using it).
- `ViewModels/Downloading.cs`: `ShowOfflinePlaylistChange()` with the offline toast.
- `Views/TrackCoverRow.axaml(.cs)` (designed): a `Handle` slot at the title column's right end. A row with a handle
  keeps 36 px free after its title. Rows without one draw as before.
- `Views/PlaylistView.axaml` (designed): the row's handle in `Handle`, the `Rows` list and the `DropLine` in one
  panel.
- `Views/PlaylistView.axaml.cs`: drag (press, threshold, capture, drop slot, edge scroll on the page's ScrollViewer,
  `dragging` class on the row) and Alt+↑/↓, modelled on `NowPlayingPanel.axaml.cs`.
- `Views/Styles.axaml` (designed): `Button.tr.dragging` keeps the hover fill and the handle.
- `Views/Controls/Converters.cs` / `TrackCoverRow.axaml`: the move hint in a playlist row's description.
- `docs/design/web/README.md`, "Playlist page": a **Reorder** block for both apps (drag, handle on hover, drop line,
  edge scroll, keyboard, offline, failure toast, queue unchanged, More like this never reorders).

## Tests

`tests/clients/Coral.Desktop.Tests`:
- `PlaylistReorderTests` (fake API, NSubstitute): move up, move down, to the first place, to the last place, the same
  track twice (the call carries the second entry's id), a failed save (old order back, toast shown), offline (no call,
  offline toast), moves sent in order, the queue untouched while the playlist plays.
- The same file drives the real view headless: a mouse drag moves a row and shows the drop line, letting go never
  plays, a click still plays, a More like this row doesn't drag, a drag near the bottom edge scrolls the page, offline
  a drag shows the toast, and Alt+↑ / Alt+↓ move the focused row and keep focus. The row's description ends with the
  move keys.
- `PlaylistReorderViewTests` renders the design states to `CORAL_VIEW_OUT` against the `coral` server.
- `PlaylistReorderLiveTests` (`RealServer.SignIn()`, returns without the server): make a playlist with one track twice,
  move entries, reload the page, the order is kept; deletes the playlist after.
- Screenshots in dark and light on the task from `PlaylistReorderViewTests`.

## Open questions

- The task says "double-click to play". Desktop playlist rows play on one click today; this keeps that.
- Alt+↑/↓ is my pick for the keyboard move (no other Desktop shortcut uses it). Say if you want another key.
