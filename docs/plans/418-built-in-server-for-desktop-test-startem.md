# 418: Built-in server for Desktop: tests, an owner without a password, a data folder in use

## Goal

Coral Desktop will run the server inside the app (`CoralHost.StartEmbedded`), for this computer only. No network
port. Before an app calls it, this task makes the embedded host safe to use:

1. Tests that run a real embedded server on its own temporary folder with `tests/Content`.
2. An owner without a password: the app creates the owner on first start and signs in as them, in-process only.
3. A clear, fast error when another Coral server has the data folder open, for the embedded and the standalone
   server. A crash never leaves the folder blocked.
4. CLAUDE.md says what is true today.

No client changes. The standalone server behaves as before, except that a second server on a data folder already
in use now stops at once with a clear message. `openapi.json` does not change: no endpoint or DTO changes.

## What exists

- `CoralServer.Build(options)` builds both servers. `Embedded = true` uses TestServer, no HTTPS redirect, no Swagger.
- `CoralHost.StartEmbedded(dataDirectory)` sets `CORAL_Paths__Data`, then reads `ApplicationConfiguration.AppData`
  to check it was not read before. That read loads the configuration, which **writes config.json** in an empty
  folder. Then it migrates and starts. In-process requests are marked as from loopback.
- `ApplicationConfiguration` is a process-wide `Lazy<IConfiguration>`: one data folder per process.
- `POST /api/auth/local` already signs in as the owner (first admin) without a password, from this machine or the
  LAN (`LocalSignInPolicy`, `Auth:LocalNetworkSignIn`). It answers 409 before any user exists. Users are made only
  by `POST /api/auth/register`, which needs a username and password.
- `User.PasswordHash` is a required string. `UserService.CreateUserAsync` makes the first user Admin.
- Nothing stops two servers on one data folder today. DuckDB's own file lock fails late, after SQLite migrations ran.

## Changes

### 1. Data folder lock (`src/lib/Coral.Configuration/DataFolderLock.cs`, new)

- `DataFolderLock.Acquire(string dataFolder)` creates the folder if needed and opens `<data>/coral.lock` with
  `FileShare.None`. It returns an `IDisposable` that keeps the handle open for the server's lifetime.
- If the file is held, it throws `DataFolderInUseException` (new, in Coral.Configuration) with a `Folder` property.
- The OS drops the lock when the process ends, also on a crash or `kill -9`. Windows: an open handle with
  `FileShare.None`. Linux and macOS: .NET takes `flock(LOCK_EX | LOCK_NB)` for `FileShare.None`. I will confirm this
  in the dotnet/runtime source before relying on it (`DOTNET_SYSTEM_IO_DISABLEFILELOCKING` turns it off).
  The file is never deleted, so there is no race between unlink and open.
- Where it is taken, in `CoralServer.Build`, before anything writes:
  - If a data folder override is set (`CORAL_Paths__Data`, which `StartEmbedded` sets), lock that folder first,
    before the configuration is loaded. So an in-use or empty folder gets no config.json, no migration, no writes.
  - Otherwise (the default folder) load the configuration, then lock `Paths.Data`. If another server has this folder,
    its config.json already exists, so loading writes nothing.
  - The lock is registered as a singleton, so `app.DisposeAsync()` releases it after the workers stopped.
- `StartEmbedded`: the "configuration was read before" check moves after the lock, and it only compares the
  path when the configuration was already loaded (needs a small `ApplicationConfiguration.IsLoaded`).
- `Program.cs` (standalone): catches `DataFolderInUseException`, prints one line, exits with code 1.

### 2. Owner without a password

Design:
- **No new endpoint.** The owner is created and signed in by C# methods on `EmbeddedCoral`. Only code inside the
  Desktop process can call them. A standalone server has no `EmbeddedCoral`, so nothing changes on the network.
- `EmbeddedCoral.SignInOwner(DeviceInfo device, Guid? deviceId = null, CancellationToken)` returns a `LoginResponse`
  (access token, refresh token, device id, user), the same shape as `POST /api/auth/login` gives a native client.
  - No users yet: create the owner (Admin) with **no password**, then sign in.
  - An owner exists: sign in as the first admin, like `LocalLoginAsync`, with or without a password. Anyone who can
    run code as this OS user can already read the data folder and config.json's JWT secret, so this adds no access.
  - It skips `Auth:LocalNetworkSignIn`: that setting is about the network. Requests made with the token go through
    the handler and the full auth pipeline as before.
  - Two calls at once on first start: the unique username index makes the second insert fail; it then reads and
    signs in as the owner that exists.
- **"No password"** is an empty `PasswordHash`. No migration and no DTO change. `User.HasPassword` (not mapped)
  names it. `UserService.ValidatePassword` returns `Failed` for an empty hash before it calls the hasher, so
  `POST /api/auth/login` never signs in a user without a password, whatever is typed.
- **Username**: the OS user name (`Environment.UserName`) with characters outside the username rule removed;
  `owner` if that leaves nothing. It can be renamed later.
- **Set a password later**: `UserService.SetPasswordAsync(userId, newPassword)` sets it only for a user who has
  none, and `EmbeddedCoral.SetOwnerPassword(password)` calls it. After that, normal login and `changePassword` work.
  `POST /api/auth/changePassword` stays as it is (it needs the current password), so the network sees no change.
- On a standalone server that later opens this folder, the owner signs in with `POST /api/auth/local` from this
  machine (as any owner can today), or sets a password first.

### 3. Small seams for tests

- `CoralServerOptions.ConfigureServices` (`Action<IServiceCollection>?`, null by default) and an overload
  `StartEmbedded(EmbeddedCoralOptions)` with `DataDirectory` and `ConfigureServices`. Tests use it to replace
  `IEmbeddingModelDownloader` with a stub, so CI does not download the embedding model on every run.
  Only if the real worker downloads during the tests; I check this first and drop the seam if it is not needed.
- If SignalR over WebSockets works through TestServer, `EmbeddedCoral` gets `WebSocketClient` (from
  `TestServer.CreateWebSocketClient()`), for the client's `WebSocketFactory`. Otherwise Desktop uses long polling
  through `Handler`, and the PR says so.

### 4. CLAUDE.md

- before: "**Coral.Desktop**: Avalonia desktop app that embeds the server"
- after: "**Coral.Desktop**: Avalonia desktop app. It connects to a Coral server over HTTP. `CoralHost.StartEmbedded`
  (src/server/Coral.Api/CoralHost.cs) can run the server inside the app, but Desktop does not call it yet."
- A test line under Testing for the new project.

## Copy

Log and console lines a user can read:
- — → "Another Coral server uses the data folder {folder}." (exception message)
- — → "Another Coral server uses the data folder {folder}. Stop it and start Coral again." (standalone console)

## Files

- `src/lib/Coral.Configuration/DataFolderLock.cs`, `DataFolderInUseException.cs` (new); `Configuration.cs`
  (`IsLoaded`, the override path made public).
- `src/server/Coral.Api/CoralServer.cs` (lock, `ConfigureServices`), `CoralHost.cs` (order of checks,
  `SignInOwner`, `SetOwnerPassword`, options overload), `Program.cs` (in-use message).
- `src/lib/Coral.Services/AuthService.cs`, `UserService.cs` (passwordless owner, `SetPasswordAsync`, empty hash fails);
  `src/lib/Coral.Database.Models/User.cs` (`HasPassword`, not mapped).
- `tests/lib/Coral.Api.EmbeddedTests/` (new project, added to the solution); a unit test for the empty hash in
  `tests/lib/Coral.Services.Tests`.
- `CLAUDE.md`.

## Tests

New project `tests/lib/Coral.Api.EmbeddedTests`. `dotnet test` runs each test assembly in its own process, so this
one gets its own process-wide configuration. Its module initializer points `CORAL_Paths__Data` at a new empty temp
folder. Parallel tests are off in this assembly, and no two embedded servers run at once in it. Other test projects
are not affected. It references `Microsoft.AspNetCore.SignalR.Client` 11.0.1, the version Desktop already uses
(already in the NuGet cache; no new package for the solution).

An assembly fixture does the first start and the scan once, and records what it saw:
- **In use, empty folder**: hold `DataFolderLock` on the folder, call `StartEmbedded` → `DataFolderInUseException`;
  the folder holds only `coral.lock` (no config.json, no coral.db). Release.
- **First start**: `StartEmbedded` on the empty folder → coral.db exists with all migrations applied,
  `GET /api/health` and `GET /api/auth/status` (`requiresSetup: true`) answer through `Handler`.
- `SignInOwner` → a token; `GET /api/auth/me` with it answers the owner (Admin).
- Add `tests/Content` as a music folder through the API, start a scan, wait until it ends, stop the server.

Tests, each starting and stopping its own embedded server on the same folder:
- **Library**: `GET` albums lists the albums of tests/Content; for a track, `GetLocalFile` gives a path that exists
  and opens, and its bytes match the file in tests/Content.
- **Stream**: the original-quality stream of a track through `Handler` gives the file's bytes and content type.
  (A transcoded stream needs ffmpeg; CI installs it, so I add one transcode check if it stays fast.)
- **Playback hub**: `HubConnectionBuilder` with `HttpMessageHandlerFactory = _ => Handler` and long polling:
  connect with the token, call a hub method, get its answer or event. Then the same with WebSockets
  (`WebSocketFactory` from TestServer) and server-sent events. The PR lists which transports work.
- **Owner**: `SignInOwner` twice gives the same user; `POST /api/auth/login` with that user and any password → 401;
  `SetOwnerPassword` → login with it works; `SetOwnerPassword` again → refused; `POST /api/auth/local` still works.
- **Restart**: stop, start again on the folder → the albums are still there and the owner signs in. After the last
  stop: no `-wal`/`-shm` files left, coral.db and embeddings.db open with `FileShare.None`, DuckDB opens
  embeddings.db, and `DataFolderLock.Acquire` succeeds.
- **In use, embedded**: hold the lock, `StartEmbedded` → `DataFolderInUseException`, and no file in the folder
  changed (names, sizes, write times).
- **Standalone and crash** (child processes): run the real `Coral.Api.dll` with `dotnet`, its own second temp folder
  (`CORAL_Paths__Data`) and `ASPNETCORE_URLS=http://127.0.0.1:0` (a free port, never 5031):
  - while it runs, `DataFolderLock.Acquire` on its folder throws, and a second standalone on the folder exits with
    code 1 and the in-use line, before it touches coral.db;
  - `kill -9` the first one: `Acquire` succeeds, and a new standalone starts on the folder.

Unit test in Coral.Services.Tests: a user with an empty hash fails `ValidatePassword` and `LoginAsync`.

Also: the whole `dotnet test`, a build of `src/server/Coral.Api` that leaves `openapi.json` unchanged, and the
standalone server started by hand on a scratch folder and free port (sign-in, albums, stop).

Checked on one OS only: CI runs on Linux. The lock on macOS (flock) and Windows (share mode), and lock release after a
crash there, are checked by reading the .NET source, not by a test. The PR says so.

## Open questions

- Should `POST /api/auth/changePassword` later accept an empty current password for an owner who has none, so a
  standalone server or the web app can set the first password? I leave it out (no network change) for the task that
  adds connecting other devices.
- Coral.Cli opens the same databases and does not take the lock. I leave it as is; it is a developer tool.
- An older Coral version without the lock on the same folder is not detected. Only versions with this change see
  each other.
- The owner's username from the OS user name: fine, or always `owner`?
