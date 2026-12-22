# 419 Coral.Desktop: play music on this computer with the built-in server

## Goal

A user installs Coral Desktop and plays the music on their computer with no separate server. On first start they pick
"Use this computer" or "Connect to a server". "Use this computer" runs Coral's built-in server inside the app
(`CoralHost.StartEmbedded`, #418), with no network port, asks for a music folder with the system's folder picker and
opens Home while it scans. Later starts open Home at once. When a Coral server already runs on the same data folder,
Desktop uses it with local sign-in and starts no server of its own.

Out of scope: other devices connecting to the built-in server, Coral.Web, Coral.iOS, the server's API.

## What exists (checked in the code)

- `CoralHost.StartEmbedded(EmbeddedCoralOptions)` → `EmbeddedCoral`: `Handler`, `BaseAddress` (TestServer,
  `http://localhost/`), `CreateWebSocketClient()`, `GetLocalFile(trackId)`, `SignInOwner(device, deviceId)`,
  `DisposeAsync()` (stops workers, closes the databases, frees the folder). It throws `DataFolderInUseException` when
  another Coral process holds `coral.lock`; `CoralHost.FindRunningServer(e)` then gives a standalone holder's checked
  address (`RunningCoral(BaseAddress, LocalSignInAvailable)`), or null (another built-in server, a server still
  starting, no answer).
- With no data folder given, the built-in and the standalone server use the same default folder
  (`LocalApplicationData/Coral`), so they share the library. `CORAL_Paths__Data` moves it for both.
- Desktop: `CoralApi(base, tokens, …, handler)` already takes an `HttpMessageHandler`; `ImageStore` has its own
  `HttpClient`; `SignalRPlaybackHub(server, token)` builds a `HubConnection` with default transports; the player asks
  `Player.LocalFile` (sync, downloads) before it asks the server for a stream. `LocalServer.IsLocal` turns off
  Downloads and offline mode for a server on this computer, and the shell shows the "Can’t reach …" card for it.
  Settings › Music folders and Home's "Add your music" exist; setup (#414) has the folder picker for a local server.
- Desktop doesn't reference `Coral.Api`. Coral.Api's natives: DuckDB has linux-x64/arm64, osx (universal),
  win-x64/arm64; ONNX Runtime 1.32 has every Desktop RID except **osx-x64**.

Nothing is missing on the server: no new endpoint, no server change.

## Design (in this commit, for approval)

The screenshots are on the task. Copy follows the copy rule.

- **First start** (`Views/WelcomeView.axaml`, `WelcomeViewModel`): the sign-in ground (wash, dot grid, logo, "Coral")
  with a 400px column and one glass group (`authGroup`) of two 72px rows: a 22px icon, the title 17/22 600, one 13/18
  line in the wash's secondary colour, a 16px chevron. Shown when nothing was chosen yet.
  - "Use this computer" / "Play the music in a folder on this computer."
  - "Connect to a server" / "Sign in to your Coral server." → today's sign-in page.
  - While the built-in server starts, the first row's chevron becomes the 18px spinner ("Starting Coral") and both
    rows are disabled. Then the system's folder picker opens ("Choose folder", as setup). A picked folder is added and
    Home opens with its scan. Cancel opens Home's empty library.
- **Sign-in page:** a plain "Use this computer" under Sign in (as setup's "Change server"), back to the choice.
- **Problems** replace the two rows, in the "Can’t reach Coral" layout (title 22/28, line 15 secondary, Try again,
  plain links under it):
  - folder in use by a Coral that can't be reached: "Coral is already open" / "Another Coral is using the music
    library on this computer. Close it and try again." Try again, "Connect to a server".
  - the built-in server doesn't start: "Coral can’t start" / "Coral can’t open the music library on this computer.
    The log has the details." Try again, "Show log", "Connect to a server".
- **Music folder gone** (the library is on this computer, `Directory.Exists` false): Home shows a notice in the
  offline card's look (56 tall, warning icon in the error colour, 15/600 text, "Music folders" button):
  "Can’t find the music folder /media/music." or "Can’t find 2 music folders.". In Music folders the row's count
  becomes "Can’t find this folder" in the error colour. Checked on open and every 30 s; it goes away when the folder
  is back.
- **Library on this computer:**
  - No Play on button in the player bar (no other device can connect). Play on stays when "Use this computer" found
    a Coral server on the data folder, since other devices can connect to that one.
  - Settings: the Account line reads "This computer · Admin". A new **Library** row under the account row (icon,
    value "This computer" or the server's host:port, ⌄) opens a menu "This computer" / "A Coral server" with the
    checkmark column. No Sessions row (only this computer can connect), no Streaming quality (tracks play from their
    files), no Sign out (local sign-in would sign straight in again). With a server: Library shows its address, and
    Sessions, Streaming quality and Sign out stay.
  - Account page: no "Change password" card while the user has no password (`UserDto.hasPassword` false). Setting a
    first password is the follow-up #418 names.
  - Music folders: the add row gets setup's 32px folder button ("Choose folder").
  - Home's empty library: "Choose the folder that has your music. Coral adds new files from it." and "Add a music
    folder" opens the folder picker.
- **The Coral server on the shared folder stops** while Desktop uses it: the normal "Can’t reach 127.0.0.1:5000." card
  with Try again. Decision: Desktop then **starts its built-in server by itself** as soon as the folder is free (each
  retry, every 10 s, runs the same start: find a holder → connect; folder free → start built in). No question to the
  user. When it took over, the card goes and Play on hides.

### Copy (before → after)

- — → "Use this computer", "Play the music in a folder on this computer."
- — → "Connect to a server", "Sign in to your Coral server."
- — → "Starting Coral" (screen-reader name of the spinner)
- — → "Coral is already open", "Another Coral is using the music library on this computer. Close it and try again."
- — → "Coral can’t start", "Coral can’t open the music library on this computer. The log has the details."
- — → "Try again", "Trying…", "Show log" (existing words)
- — → "Use this computer" (sign-in page link)
- — → "Library", "This computer", "A Coral server" (Settings row and menu)
- "<host> · Admin" → "This computer · Admin" (Account line, library on this computer)
- — → "Can’t find the music folder <path>.", "Can’t find <n> music folders.", "Music folders" (Home notice)
- — → "Can’t find this folder" (Music folders row)
- "Add the folder on the server that has your music. Coral adds new files from it." → "Choose the folder that has
  your music. Coral adds new files from it." (library on this computer only)
- — → "Choose folder" (Music folders button; setup's word)

## What changes (after approval)

### Project
- `Coral.Desktop.csproj` references `src/server/Coral.Api` (with `SkipEssentiaBuild`, `SkipFrontendBuild` for the
  reference; Coral.Api's swagger step stays as it is). No new package: Coral.Api's packages are already in the solution.
- **RIDs:** I build `dotnet publish -r` for all six. Expected: all build. On **osx-x64** ONNX Runtime has no native
  library, so the built-in server runs but sound analysis (key, BPM, mood, recommendations from embeddings) is
  unavailable there; the server already reports that as "analysis unavailable". If a RID fails to build, the plan's
  fallback is a build property that leaves `Coral.Api` out for it and the first start then shows only "Connect to a
  server". The PR lists the result per RID.
- Coral.Essentia.Cli is not shipped with Desktop in this task (as in the standalone server's `SkipEssentiaBuild`
  builds); analysis then waits for it. Open question below.

### `Services/ThisComputer.cs` (new): the one owner of the library on this computer
- `Start(CancellationToken)` → `LocalConnection`, either `Embedded(EmbeddedCoral)` or `Running(Uri, bool local)`:
  1. `CoralHost.StartEmbedded(new EmbeddedCoralOptions())` (default folder, or `CORAL_Paths__Data`).
  2. `DataFolderInUseException` → `FindRunningServer` → `Running(address)`; null → `InUse` problem.
  3. Any other exception → `StartFailed` (logged with the exception).
- One owner: start, retry and stop go through a `Channel<Command>` read by one loop; the current connection is an
  immutable record swapped in one step. No locks.
- `Stop()`: `EmbeddedCoral.DisposeAsync()`, called from `Program.Main` after the Avalonia lifetime returns, with a
  10 s limit (logged). So closing the app stops the server cleanly (workers, databases, `coral.lock`).
- `MissingFolders(api)`: `Directory.Exists` for each `MusicFolderDto.Path`.

### Everything through the handler
- A fixed base for the library on this computer, `http://this-computer.coral.invalid/` (`.invalid` never resolves),
  and a `ThisComputerHandler : DelegatingHandler` that **waits for the start** and then sends the request to
  `EmbeddedCoral.Handler`, or to the running server's address (rewriting scheme, host and port) over a
  `SocketsHttpHandler`. So the window opens Home at once and its requests wait for the server.
- `CoralApi` gets this handler (already a parameter). `LocalServer.IsLocal` is true for this base, so there are no
  Downloads and no offline mode.
- Covers: `ImageStore` sends URLs on that base through the same handler.
- Playback hub: `SignalRPlaybackHub` takes an optional `HttpMessageHandlerFactory` and `WebSocketFactory`. Embedded:
  the handler for long polling and server-sent events, and `EmbeddedCoral.CreateWebSocketClient()` for WebSockets
  (token in the query, as #418 tested). Running: the same handler and a `ClientWebSocket` to the real address.
- mpv: `Player` gets an async `FileOnThisComputer(trackId)`; for `Embedded` it is `EmbeddedCoral.GetLocalFile`. A
  path that exists plays as a file (`new Uri(path)`); otherwise the player asks for the stream as today.

### Shell, sign-in and preferences
- `Preferences.Library` (`ThisComputer` | `Server` | null). Null and no saved session → `Welcome`. `ThisComputer` →
  `Open` at once with the handler, then `SignInOwner(device, savedDeviceId)` (embedded) or
  `CoralApi.LocalLogin(address, savedDeviceId)` (running). The device id is kept in `Preferences.ThisComputerDevice`.
  Tokens are not saved for this computer: each start signs in again in-process.
- Running server with local sign-in off (403): the sign-in page with its address filled and the existing "Enter your
  username and password" line.
- Switching (Settings › Library): to a server → the saved server session if there is one, else the sign-in page; to
  this computer → the same start as first start, without the folder picker when the library has folders. Switching
  stops the built-in server and keeps everything (both libraries, the server session, the device ids).
- `OnThisComputer` (embedded) and `UsesThisComputer` (picked) on the shell drive the design above. `RemoteControl`
  doesn't connect a hub… it does: the hub is the server's playback hub, used for this computer's own state and
  history; only the Play on button hides.
- Can't reach while `Running`: the existing card; its retry (and every 10 s) calls `ThisComputer.Start` again.

### Docs
- `docs/design/web/README.md`, under "Desktop": a new "This computer" section with the first start, the problems,
  the missing folder, and what Settings, Account, Play on and Music folders show; "Desktop sign-in" gets the
  "Use this computer" link; Downloads' line already covers a server hosted by the app. The Play on line "Desktop
  hosting the server" changes to: the built-in server has no Play on; remotes can't see it.
- `CLAUDE.md`: Coral.Desktop's line says it runs the built-in server for "Use this computer".

## Files

- `src/clients/Coral.Desktop/`: `Coral.Desktop.csproj`, `Program.cs`, `App.axaml.cs`, `Services/ThisComputer.cs`
  (new), `Services/LocalServer.cs`, `Services/ImageStore.cs`, `Services/PreferencesStore.cs`,
  `Playback/PlaybackHub.cs`, `Playback/Player.cs`, `ViewModels/WelcomeViewModel.cs` (new), `ShellViewModel.cs`,
  `SignInViewModel.cs`, `Settings.cs`, `Pages.cs`, `States.cs`, `Views/WelcomeView.axaml` (new), `MainWindow.axaml`,
  `SignInView.axaml`, `SettingsView.axaml(.cs)`, `AccountView.axaml`, `HomeView.axaml(.cs)`,
  `MusicFoldersView.axaml(.cs)`, `PlayerBar.axaml`, `Styles.axaml`.
- `tests/clients/Coral.Desktop.Tests/`: `ServerModeViewTests.cs`, `ThisComputerViewTests.cs` (the designs, in this
  commit), unit tests.
- `tests/clients/Coral.Desktop.EmbeddedTests/` (new project, in the solution): the end-to-end tests below, in their
  own process (Coral's configuration is process-wide: one data folder per process).
- `docs/design/web/README.md`, `CLAUDE.md`.

## Tests

**Unit** (`Coral.Desktop.Tests`, fake API): the first start shows Welcome; "Connect to a server" shows sign-in; a saved
`ThisComputer` opens Home at once; the problems show their state; Settings hides Sessions, Streaming quality and Sign
out on this computer; Account hides the password card when `hasPassword` is false; the missing-folder notice and row;
the Library menu switches and deletes nothing (session file and both prefs stay); `ThisComputerHandler` waits for the
start and rewrites to a running server's address. The test process sets `CORAL_Paths__Data` to a temp folder in a
module initializer, so it never touches the real default folder.

**End to end** (`Coral.Desktop.EmbeddedTests`, Desktop's own `CoralApi`, `ImageStore`, `SignalRPlaybackHub` and
`Player` with a fake engine; data folder = a new temp folder; never 5031):
- First start: `ThisComputer.Start` on the empty folder → owner signed in, `hasPassword: false`.
- Add `tests/Content` through `AddMusicFolder`, wait for the scan, albums and covers load through the handler.
- Play a track: the player opens the file path `GetLocalFile` gives (the fake engine records the URI: a `file://` of
  a file in tests/Content); the play is logged (`RecentlyPlayed`).
- Playback hub: connects over each transport, the device shows in `Devices`, a state change comes back.
- Close and open again: `Stop()`, start again → same owner, albums and the play; no `coral.lock` holder left after
  stop (`DataFolderLock.Acquire` works).
- Folder in use: the test holds `DataFolderLock` on the folder → `InUse` problem, nothing written.
- No network port: on Linux, the process's listening sockets (`/proc/net/tcp*` inodes against `/proc/self/fd`) are
  the same before and after the start, a scan and a hub connection.
- Shared folder (a real standalone `Coral.Api` child on the same folder and a free port, as #418's tests run it):
  "Use this computer" connects to it with local sign-in and starts no server (no `embedded` server file); Play on
  shows. Kill the child → the can't-reach card → Desktop starts its built-in server and the library loads again.
  An `embedded` holder in another process (#418's runner) → `InUse`.

**By hand:** the real app on Linux (Xvfb) with `CORAL_DESKTOP_DATA` and `CORAL_Paths__Data` in two new temp folders,
no other server running: Use this computer → pick `tests/Content` → a track plays (mpv). Time to the window and to
Home's albums on first and later starts, before (sign-in against a server) and after, in the PR. Screenshots dark and
light on the task.

`dotnet test` for both Desktop test projects and the whole solution; `dotnet publish -r` for the six RIDs.

## Open questions

- **Sound analysis on Desktop** needs Coral.Essentia.Cli next to the app (and ONNX on osx-x64). I leave shipping it
  to a follow-up and say in the PR what the built-in server shows without it. OK?
- **Settings › Library** as a row with a menu (drawn) or a plain row "Connect to a server" / "Use this computer"
  under Sign out. I recommend the row with the menu: it also says which one is used.
- **Starting the built-in server by itself** when the shared server stops (drawn as the existing card, then it takes
  over). The other way is a button on the card. I recommend by itself: the user sees their library either way.
