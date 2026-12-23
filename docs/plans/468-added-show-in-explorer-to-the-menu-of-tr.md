# 468: Show in Explorer in the track and album menus (Coral.Desktop)

## Goal

A tester sees a cover that looks wrong and wants the music file behind it. The track menu and the album menu get
"Show in Explorer" (macOS: "Show in Finder", Linux: "Show in folder"). It opens the file's folder with the file
selected. It shows only when the music is on this computer. File paths go only to an admin.

## What there is now

- `Services/FileReveal.cs` shows a file selected, but only for the log. Windows: `explorer.exe /select,"path"` as one
  argument string. macOS: `open -R path`. Linux: `xdg-open <folder>`, no selection.
- `ThisComputer.FileOf(trackId)` gives a track's path for the built-in server, in process (no HTTP). The player uses it.
- `ShellViewModel._serverIsLocal` says the server is on this computer (the built-in server, a server on the same data
  folder, or a URL that points back here). It hides Download today. `IsAdmin` is known after sign-in.
- Menus are built in `ViewModels/Menus.cs`: `TrackMenu` (album, playlist, search, Tracks, Favourites, queue rows and
  Up next), `PlayerBarMenu` (the playing track) and `AlbumMenu` (cards, rows and the album page ···).
- Admin endpoints use `[AdminOnly]` (as `MusicFoldersController`, where admins already see the server's folders).

## What changes

### 1. Where the path comes from

- **Built-in server** (`ThisComputer.IsEmbedded`): `ThisComputer.FileOf`. No endpoint, no token, no path over HTTP.
- **Standalone server on this computer** (`_serverIsLocal`, not built in): one small endpoint,
  `GET /api/tracks/{trackId}/file` → `TrackFileDto { Path }`, `[AdminOnly]`, 404 for an unknown track.
  Rebuild writes `openapi.json`; then `bun generate-client` (Coral.Web) and `generate-models.py` (Desktop's
  `Models.g.cs`). `VERSION` 2.1.0 → 2.2.0 (an addition).
- Desktop: one method, `ShellViewModel.FileOf(trackId)`, picks the source.

### 2. When the item shows

`CanShowFiles = Api is not null && !Offline && (built-in server || (_serverIsLocal && IsAdmin))`.
A server on another computer, or a user who isn't an admin on a standalone server: no item.

### 3. The menus

- `TrackMenu`: in the last group, after "Track details": "Show in Explorer" with `Icons.Folder`.
- `PlayerBarMenu`: the same item after "Track details".
- `AlbumMenu`: a last group (separator, the item), before "Analyse again". It loads the album (`Api.Album`,
  `SortedAlbumTracks`) and shows the first track's file, so the album's folder opens with that track selected. With
  tracks in several folders, that is the first track's folder.
- The label comes from `FileReveal.MenuLabel`, by OS.
- Click: get the path, then `File.Exists` away from the UI thread (a sleeping network drive can take seconds), then
  reveal.
  - File missing, album missing, 403 or 404: the toast "Can’t find this file." No Explorer window.
  - The file manager fails: the toast "Can’t open the folder."
  - Server unreachable: `GoOffline()`, as other actions do.

### 4. `FileReveal`

It stays the one wrapper the app calls. "Show log" gets the same fixes. `Show` returns whether it worked.

- **Windows**: `SHParseDisplayName` + `SHOpenFolderAndSelectItems` (shell32) in a small wrapper class, per the code
  rules (`[LibraryImport]`, header names, `ILFree` in a `SafeHandle`). The path goes in as one string, so commas,
  spaces and Japanese letters need no quoting. If it fails, it opens the folder with `explorer.exe "<folder>"`.
  The call takes seconds to return, so it runs on its own background thread in COM's single-threaded apartment (the
  shell needs it), and the click awaits it. The UI stays free.
- **One at a time**: while a reveal is under way, another click does nothing.
- **macOS**: `open -R <path>` with `ArgumentList`, as today.
- **Linux**: D-Bus `org.freedesktop.FileManager1.ShowItems` with a `file://` URI that percent-encodes each byte of
  the path (`#`, `%`, `?`, spaces and Japanese letters survive). With no file manager on the bus: `xdg-open <folder>`.

### Copy (before → after)

- — → "Show in Explorer" (Windows menu item)
- — → "Show in Finder" (macOS menu item)
- — → "Show in folder" (Linux menu item)
- — → "Can’t find this file." (toast: a missing file or album, a 403 or 404)
- — → "Can’t open the folder." (toast: the file manager failed)

## Files

- `src/server/Coral.Api/Controllers/TracksController.cs`: the endpoint.
- `src/lib/Coral.Dto/Models/TrackFileDto.cs` (new), and the path query in Coral.Services.
- Generated: `src/server/Coral.Api/openapi.json`, `src/clients/Coral.Web/src/api/schema.d.ts`,
  `src/clients/Coral.Desktop/Api/Models.g.cs`. `VERSION`: 2.2.0.
- `src/clients/Coral.Desktop/Api/CoralApi.cs`: `TrackFile`.
- `src/clients/Coral.Desktop/ViewModels/Menus.cs` and `ShellViewModel.cs`: the item, `CanShowFiles`, `FileOf`, the click.
- `src/clients/Coral.Desktop/Services/FileReveal.cs`: per-OS reveal, label, result.
- `src/clients/Coral.Desktop/Services/WindowsShell.cs` (new): the shell32 wrapper.
- Tests in `tests/lib/Coral.Api.Tests`, `tests/clients/Coral.Desktop.Tests` and `tests/clients/Coral.Desktop.EmbeddedTests` (the built-in server gives the real file). No workflow changes.

## How I will test it

- **Endpoint**: 200 with the path for an admin, 403 for a user who isn't an admin, 404 for an unknown track.
- **Menus** (`MenuTests`): the item is in the track menu of album, playlist, search and queue rows, in the player bar
  menu and in the album menu with the built-in server, and with a local standalone server for an admin. It is
  missing with a server elsewhere, for a user who isn't an admin on a standalone server, and offline. The label per OS.
- **Click**: the built-in server uses `FileOf` and calls no endpoint. A missing file, a 403 and a 404 show
  "Can’t find this file." and never call the reveal (a seam on `FileReveal`). An album reveals its first sorted track.
  A failing reveal shows "Can’t open the folder."
- **Slow reveal**: a reveal that blocks runs on its own thread (STA on Windows), the click returns to the caller,
  and a second click starts no other one.
- **Names**: real files in a temp folder with spaces, commas, quotes, `#`, `%`, Japanese letters and a path over 260
  characters. The Linux `file://` URI decodes back to the exact path.
- **The app, before and after**: the headless view test against a scratch API on 127.0.0.1
  (`.kiruna/scratch-api.sh`, real music, so it counts as this computer) draws the track menu, the player bar menu and
  the album menu. The before shots (coral service) are taken.

## Open

- Explorer itself on a real Windows computer: the coordinating agent checks it by hand before the merge. Checked once
  on Windows 11 with nine odd names: all selected. A path of 342 characters returns true and selects nothing. That is
  accepted. To check again: the call from its own thread.
