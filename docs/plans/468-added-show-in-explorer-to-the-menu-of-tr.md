# 468: Show in Explorer in the track and album menus (Coral.Desktop)

## Goal

A tester sees a cover that looks wrong and wants the music file behind it. The track menu and the album menu get
"Show in Explorer" (macOS: "Show in Finder", Linux: "Show in folder"). It opens the file's folder with the file
selected. It shows only when the music is on this computer. File paths never go to a client on another computer.

## What there is now

- `Services/FileReveal.cs` shows a file selected, but only for the log (Welcome and the shell's "Show log"). Windows:
  `explorer.exe /select,"path"` as one argument string. macOS: `open -R path`. Linux: `xdg-open <folder>`, no selection.
- `ThisComputer.FileOf(trackId)` gives a track's path, but only for the built-in server (in process,
  `EmbeddedCoral.GetLocalFile`). The player uses it to play files directly.
- `ShellViewModel._serverIsLocal` (from `LocalServer.IsLocal` / `IsLocalAsync`) already says "the server is on this
  computer": the built-in server, a Coral server on the same data folder, or a URL that points back here (localhost,
  this machine's name or one of its addresses). It hides Download today.
- Menus are built in `ViewModels/Menus.cs`: `TrackMenu` (album, playlist, search, Tracks, Favourites, queue rows and
  Up next all use it), `PlayerBarMenu` (the playing track), `AlbumMenu` (cards, rows and the album page ···).
- No API endpoint gives a file path.

## What changes

### 1. Server: one endpoint, answered only on this computer

`GET /api/tracks/{trackId}/file` → `TrackFileDto { Path }` (new DTO in Coral.Dto).

- Answers only when the request comes from the server's own computer: the connection's address (never a forwarded
  header) is loopback or one of the server's own network addresses, **and** the request has no `Forwarded`,
  `X-Forwarded-For` or `X-Real-IP` header. That second check stops a reverse proxy on the same machine from passing
  paths to the internet. Everything else gets 403 with `APIError`.
- The built-in server's in-process handler already marks its requests as loopback, so the same endpoint serves both
  the built-in server and a standalone server on this computer. One code path in Desktop; `ThisComputer.FileOf` stays
  for the player.
- Any signed-in user may call it (they are on the server's own computer).
- 404 for an unknown track.
- The check lives in a small helper next to `LocalNetwork` (`SameMachine.IsRequestFrom(HttpContext)` or similar),
  with unit tests.
- Rebuild writes `openapi.json`; then `bun generate-client` (Coral.Web) and `generate-models.py` (Desktop's
  `Models.g.cs`). `VERSION` 2.1.0 → 2.2.0 (an addition).

### 2. Desktop: the menu item

- `ICoralApi.TrackFile(Guid id)` in `Api/CoralApi.cs`.
- `ShellViewModel`: `FilesOnThisComputer => Api is not null && _serverIsLocal` (the same flag Downloads uses).
- `TrackMenu`: in the last group, after "Track details": "Show in Explorer" with `Icons.Folder`. Shown when
  `FilesOnThisComputer && !Offline`, hidden otherwise (as "Analyse again" is offline).
- `PlayerBarMenu`: the same item after "Track details".
- `AlbumMenu`: a last group (separator, "Show in Explorer"), before "Analyse again". It loads the album
  (`Api.Album`, `SortedAlbumTracks`) and shows the first track's file, so the album's folder opens with that track
  selected. With tracks in several folders, that is the first track's folder, as the task asks.
- Click: `TrackFile`, then `File.Exists` off the UI thread (a sleeping network drive can take seconds), then reveal.
  - File gone or drive off: a toast with the cover, and no Explorer window.
  - Server unreachable: `GoOffline()`, as other actions do. Other errors: the toast with the server's message.
- The label comes from one place (`FileReveal.MenuLabel`), by OS.

### 3. `FileReveal`: robust on every OS

It stays the one wrapper the app calls; the log's "Show log" gets the same fixes.

- **Windows**: `SHParseDisplayName` + `SHOpenFolderAndSelectItems` (shell32) in a small wrapper class, per the code
  rules (`[LibraryImport]`, header names, `ILFree` in a `SafeHandle`). This is the documented API behind "Open file
  location". It takes the path as one string, so commas, spaces, quotes in folder names and Japanese letters need no
  quoting. It reuses an open window of that folder. If it fails (some very long paths), it falls back to opening the
  folder with `explorer.exe "<folder>"`, and if that folder can't be opened either, the toast says so.
- **macOS**: `open -R <path>` with `ArgumentList` (no shell, no quoting), as today.
- **Linux**: D-Bus `org.freedesktop.FileManager1.ShowItems` (Files, Dolphin, Nemo, Caja and others) with a
  `file://` URI built by percent-encoding each byte of the path, so `#`, `%`, `?`, spaces and Japanese letters
  survive. Coral already uses Tmds.DBus.Protocol for MPRIS. No file manager on the bus: `xdg-open <folder>`.
- `Show` returns whether it worked, so the menu can show the toast.

### Copy (before → after)

- — → "Show in Explorer" (Windows menu item)
- — → "Show in Finder" (macOS menu item)
- — → "Show in folder" (Linux menu item)
- — → "Can’t find this file." (toast: the track's file is gone or its drive is off)
- — → "Can’t find this album’s files." (toast: the same for an album)
- — → "Can’t open the folder." (toast: the file manager didn't start)
- — → "Files show only on the server’s computer." (the endpoint's 403; Desktop never shows it, since it never asks then)

## Files

- `src/server/Coral.Api/Controllers/TracksController.cs`: the endpoint.
- `src/lib/Coral.Services/Helpers/SameMachine.cs` (new): the "from this computer, no proxy" check.
- `src/lib/Coral.Services` (LibraryService or a small query): the track's path.
- `src/lib/Coral.Dto/Models/TrackFileDto.cs` (new).
- `src/server/Coral.Api/openapi.json`, `src/clients/Coral.Web/src/api/schema.d.ts`,
  `src/clients/Coral.Desktop/Api/Models.g.cs`: generated. `VERSION`: 2.2.0.
- `src/clients/Coral.Desktop/Api/CoralApi.cs`: `TrackFile`.
- `src/clients/Coral.Desktop/ViewModels/Menus.cs`: the three menus and the click.
- `src/clients/Coral.Desktop/ViewModels/ShellViewModel.cs`: `FilesOnThisComputer`.
- `src/clients/Coral.Desktop/Services/FileReveal.cs`: per-OS reveal, label, result.
- `src/clients/Coral.Desktop/Services/WindowsShellReveal.cs` (new): the shell32 wrapper.
- `src/clients/Coral.Desktop/Services/PackageCheck.cs` and `.github/workflows/desktop.yml`: the Windows check below.
- Tests in `tests/lib/Coral.Api.Tests`, `tests/lib/Coral.Services.Tests`, `tests/clients/Coral.Desktop.Tests`,
  `tests/clients/Coral.Desktop.EmbeddedTests`.

## How I will test it

- **Server unit tests**: `SameMachine` for loopback v4/v6, an own address, a LAN address, a public address, and
  loopback with each forwarded header. Controller: 200 with the path, 403 from elsewhere, 404 unknown track.
- **Embedded test** (`Coral.Desktop.EmbeddedTests`): `TrackFile` through the real built-in server gives the real
  path of a track in `tests/Content`.
- **Desktop menu tests** (`MenuTests`): the item is in the track menu of album, playlist, search and queue rows, in
  the player bar menu and the album menu when the server is local; missing with a server elsewhere; missing offline.
  The label per OS.
- **Desktop click tests**: a missing file shows the toast and never calls the reveal (a seam on `FileReveal`); an
  album reveals its first sorted track.
- **Names**: real files in a temp folder with spaces, commas, quotes, `#`, `%`, Japanese letters and a path over 260
  characters. Linux: the `file://` URI decodes back to the exact path. Windows: see below.
- **Windows with real files** (desktop.yml's Check job runs on `windows-latest`): a new step in `--check-package`
  makes those files, reveals each, then reads the open Explorer windows (`Shell.Application` from PowerShell) and
  checks the window shows the right folder with the right file selected. If the runner has no desktop for Explorer,
  it checks that `SHParseDisplayName` accepts every name and says the window part was skipped.
- **macOS**: the same files through `open -R` in the Mac Check job (exit code 0).
- **The app, before and after**: the headless view test against a scratch API on 127.0.0.1
  (`.kiruna/scratch-api.sh`, real music, so it counts as this computer) draws the track menu, the player bar menu and
  the album menu, light and dark. Before shots (coral service) are already taken. A shot against the remote coral
  service shows the item missing.

## Open questions

1. A server in Docker on the same computer: its connections come from the Docker bridge, so it answers 403 and the
   item does nothing useful. I'll hide nothing extra for it: Desktop thinks it is local (localhost URL), so the item
   shows and the click says "Can’t find this file." Good enough?
2. Non-admin users signed in from the server's own computer also get the paths. I assume that's fine.
3. If the Windows CI runner can't open Explorer windows, the Windows check covers path parsing only, and a manual
   check on a real Windows machine is needed before release.
4. Album: I show the first track selected in the album's folder, rather than the folder with nothing selected.
