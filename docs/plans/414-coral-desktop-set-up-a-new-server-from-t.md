# 414 Coral.Desktop: set up a new server from the app

## Goal

When the server the user types isn't set up, Desktop runs the setup itself, with the same two steps as web:
"Create the admin account", then "Add your music". Done opens Home, signed in. Today Desktop sends the user to a
browser.

## What exists (checked in the code)

- `POST /api/Auth/register` answers a native device with a token pair (`AuthController.Register`: not a web client →
  `LoginResponse(token, deviceId, user, refreshToken)`), the same as login. It answers 403 (Forbid) once a user exists
  and the caller isn't signed in: that is "someone else finished the setup". A bad name is 400 with an `ApiError`.
- `GET /api/Auth/status` → `requiresSetup`. `GET/POST /api/music-folders` (the add answers `GpuOffer`, #410).
  `GET /api/Onboarding/system-info` → `os` (web's folder placeholder uses it). Desktop has `SystemInfoDto` in
  `Models.g.cs` but no call yet.
- Desktop: `SignInViewModel` (the local sign-in ask from #409, `NeedsSetup` → the browser link),
  `MusicFoldersPageViewModel` (folder rows, `Detail`, the scan watch, the GPU offer after Add),
  `ShellViewModel.OpenGpuOffer` (#410), `LocalServer.IsLocalAsync`, Home's "Add your music" for an empty library.

The server has everything this needs. No server, web or iOS change.

## Design (in this commit, for approval)

- **Sign-in page.** The local sign-in ask already reads `api/Auth/status`. When it says `requiresSetup`, a line under
  the group reads "This server isn’t set up yet." in the wash's secondary colour, and the button reads "Set up" and
  works with the server alone. A Sign in pressed before the ask answers ends up in the same place.
- **Setup view** (`Views/SetupView.axaml`): the sign-in page's ground (coral wash, dot grid, logo, "Coral") with a
  400px column, as the rules give for the setup steps. Steps indicator (active: 20×6 pill in `BrandNav`; other: a 6px
  dot in the new `StepDot` brush), the step title 22/28 bold, then the server address in 15 secondary.
  - Step 1: Username and Password in the sign-in field group (eye button), "Continue", then a plain "Change server"
    under it that goes back to the sign-in page. A refused name rings Username and shows the server's line.
  - Step 2: the folder rows (56 tall, path 17, count 13 tabular, "Scanning · n of m" while it scans), the add row
    (placeholder from the server's OS, text "Add" 17/600), then "Done". When the server runs on this computer a 32px
    folder button ("Choose folder") opens the system's folder picker. The picked folder is added at once.
  - The GPU offer opens over step 2, the same dialog as Settings › Music folders.
  - Server not answering (either step): "Can’t reach Coral", "The server isn’t answering. It may be starting up or
    offline." and "Try again" ("Trying…" while it runs) in the form's place. Web's copy.
- The sign-in field styles moved from `SignInView.axaml` into `Styles.axaml` (`Border.authGroup`), so setup shares
  them. The sign-in page renders pixel for pixel as on main.

### Copy (before → after)

- "This server isn’t set up yet. Finish setting it up in a browser at <address>." → "This server isn’t set up yet."
- `CoralApi`'s NeedsSetup error "This server isn’t set up yet. Finish setting it up in a browser." → "This server isn’t set up yet."
- — → "Set up" (sign-in button when the server isn't set up)
- — → "This server is set up. Sign in." (someone else finished the setup)
- — → "Create the admin account", "Add your music" (step titles)
- — → "Username", "Password", "Show password", "Problem with this field" (as on sign-in)
- — → "Continue", "Change server", "Add", "Done"
- — → "Choose folder" (folder button tooltip and picker title)
- — → "Creating the account" (screen-reader name of Continue's spinner, as sign-in's "Signing in")
- — → "Folder path" (screen-reader name of the add row's field)
- — → "C:\Music", "/Users/you/Music", "/srv/music", "/path/to/music" (placeholder by the server's OS)
- — → "Can’t reach Coral", "The server isn’t answering. It may be starting up or offline.", "Try again", "Trying…"
- Server errors (a bad name, a missing folder) show the server's own line, as Settings does.

## What changes (after approval)

### `Api/CoralApi.cs`
- `static Task<AuthStatusResponse> Status(Uri server, HttpMessageHandler?, CancellationToken)`: GET `api/Auth/status`.
  `LocalSignInAvailable` stays, built on it.
- `static Task<LoginResponse> Register(Uri server, string username, string password, HttpMessageHandler?, CancellationToken)`:
  POST `api/Auth/register` with the native `DeviceInfo` (the helper `Login` and `LocalLogin` share). 403 keeps its
  status (the caller reads it as "set up elsewhere").
- `ICoralApi.SystemInfo()`: GET `api/Onboarding/system-info` (not cached, like `api/music-folders`).
- The NeedsSetup message loses its browser sentence.

### `ViewModels/SignInViewModel.cs`
- The ask reads the status once and sets `LocalAvailable` and `ServerNeedsSetup` (same version check, same delay).
- Submit with `ServerNeedsSetup`, or a login that throws `NeedsSetup`, calls `shell.StartSetup(server, typed,
  username, password)`. The browser link (`SetupAddress`, `SetupUri`, `IsNotSetUp`, `ShowsMessage`) goes.
- `Note` holds "This server isn’t set up yet." or "This server is set up. Sign in.".

### `ViewModels/SetupViewModel.cs` (the design's view model, wired)
- `Continue`: `CoralApi.Register`. Then `shell.SignedIn(..., setup: true)`: the session is saved and the shell opens
  (Home loads behind the setup view, so a restart opens the app signed in and Home's "Add your music" covers the
  rest), and the view moves to step 2. 400 → Username ring and the server's line. 403 → `Setup = null`, the sign-in
  page with the username kept, the password cleared and the "set up" note. Unreachable → `Down`, password cleared.
- Step 2 load: `LocalServer.IsLocalAsync` → `CanPickFolder`; `SystemInfo().Os` → placeholder (the neutral one if it
  fails); `MusicFolders()` → rows (`MusicFoldersPageViewModel.Detail`).
- `Add`/`AddPicked`: `AddMusicFolder`, clear the field, reload the rows, watch while a scan runs (every 2 s, while
  this setup is open). A `GpuOffer` opens `Shell.OpenGpuOffer`, and the rows reload when it closes. Unreachable →
  `Down` with the typed path kept. Other errors → the line under the group.
- `TryAgain`, also every 10 s while `Down`: step 1 reads the status (still not set up → the form; set up → the
  sign-in page with the note); step 2 reloads the folders (they answer → the form).
- `Done`: `Setup = null`, then Home reloads (it shows the scan or the empty state). `ChangeServer`: `Setup = null`.
- No locks: one async flow per command on the UI thread; the 10 s retry and the scan watch stop when `Setup` changes
  (a version number, as the ask uses).

### `ViewModels/ShellViewModel.cs`, `Views/MainWindow.axaml`
- `Setup` (done in this commit), `ShowsSignIn`, `IsSettingUp`; `StartSetup`; `SignedIn` gets a flag that keeps the
  setup view up. `SignOut` clears `Setup`.

### Settings › Music folders
- Its placeholder also follows the server's OS from `SystemInfo()` (the rules already say so). The shared helper
  `FolderPlaceholder(DeviceOs?)` replaces `PlaceholderFor(bool local)`.

### `docs/design/web/README.md`
- "Desktop sign-in": replace the browser bullet with the "Set up" button and note. Add "Desktop setup": the 400px
  column, server address line, Change server, the folder button for a server on this computer, picking adds at once,
  the GPU offer over step 2, "Can’t reach Coral" with Try again every 10 s, set up elsewhere → sign-in page.

## Tests (`tests/clients/Coral.Desktop.Tests`)

- `SetupTests` (fake HTTP handler and `Make.Api()`):
  - the ask finds `requiresSetup`: note, "Set up", enabled with the server alone; Submit opens step 1 with the
    username kept; a login that hits NeedsSetup does the same.
  - step 1: register OK → session saved, shell signed in, step 2; a new shell on the same `SessionStore` starts
    signed in on Home with no setup. 400 → ring and line. 403 → sign-in page, note, username kept, password empty.
    Unreachable → `Down`, password empty, username kept; Try again with the server back → form; with the server
    set up meanwhile → sign-in page.
  - step 2, server on this computer (`127.0.0.1`): `CanPickFolder`, `AddPicked` adds the path. Server on another
    computer (`LocalServer.AssumeRemote`): no picker, placeholder from `SystemInfo` (Windows → `C:\Music`, Linux →
    `/srv/music`, failure → `/path/to/music`).
  - Add: rows reload and show Scanning; `GpuOffer` → the GPU dialog in `Modal`; unreachable → `Down` with the path
    kept; a server error → the line. Done → `Setup` null, Home.
- `SetupLiveTests`: the whole flow against a scratch Coral.Api with an empty data folder, at `CORAL_SETUP_SERVER`
  (skipped without it): status → register → add `tests/Content` → scan finishes → Done → Home has albums. Run here
  with a scratch server on a free port (`CORAL_Paths__Data=$(mktemp -d)`, `--no-launch-profile`, never 5031).
- `SetupViewTests` (in this commit): the screenshots, dark and light, folder rows from the coral server.
- The existing sign-in tests stay green (the not-set-up test changes to the new note).

## Decisions

- The design was approved as drawn: "Change server" stays, a picked folder is added at once, and the button reads
  "Set up" on a server that isn't set up.
- Task 424 (mouse side buttons and browser back/forward keys, `SideButton` in `ViewModels/Keys.cs`): they must do
  nothing while setup shows, also in step 2 when the shell is signed in. 424 was not on main when this was built, so
  424 would add the check. 424 then merged first, so this task adds `IsSettingUp` to `SideButton`, with a test.
- Tests: the shell's signed-in API takes a test HTTP handler (`ShellViewModel.ApiHandler`), so `SetupTests` runs
  both steps through the real `CoralApi` against a fake server.
