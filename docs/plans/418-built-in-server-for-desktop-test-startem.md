# 418: Built-in server for Desktop: tests, an owner without a password, a shared data folder

## What changes for sign-in

- **New owner without a password.** On first start, Coral Desktop's built-in server can create the owner with no
  password and sign in as them. These are C# calls inside the app. There is no new endpoint for this.
- **The owner's name** is the OS user name when the username rule accepts it as it is. Otherwise it is `admin`.
- **Password login never works for a user without a password**, whatever is typed.
- **The built-in server signs in as the folder's owner**, also when the standalone server made the owner with a
  password. Only code in the Desktop process can do this.
- **The first password through the API.** `POST /api/auth/changePassword` lets a signed-in user who has no password
  set one without a current password, **from any address**: this computer, the local network, or through a reverse
  proxy on this computer, in a Docker container or on another host. This is how a headless server is set up, as with
  other self-hosted services. It works once: after that, the current password is needed, from anywhere.
- **The local network risk.** Local sign-in lets anyone on the local network sign in as the owner. While the owner
  has no password, that person can also set the first password, then sign in with it from outside, and the owner
  can't change it without knowing it. This is the same window as first-run setup on other services: it is open only
  until the owner sets a password. To keep it in view: the server logs a warning on every start while the owner has
  no password, and logs the address that set the first password. `Auth:LocalNetworkSignIn` off closes it.
- **Clients can see who has no password.** `UserDto` gets `hasPassword`. `openapi.json` changes (additions only).
- Local sign-in (`POST /api/auth/local`) is unchanged. Desktop uses it to connect to a standalone server that
  already has the folder open.

## Goal

Coral Desktop will run the server inside the app (`CoralHost.StartEmbedded`), for this computer only. No network
port. Before an app calls it, this task makes the built-in server safe to use and lets it share its data with the
standalone server:

1. Tests that run a real built-in server on its own temporary folder with `tests/Content`.
2. An owner without a password, who can set a first password later through the API.
3. One data folder for both servers, used by one process at a time:
   - **Move to the API only**: a folder made by the built-in server opens in the standalone server with everything
     in it (library, playlists, history, the owner), and the other way round. No export, import or migration step.
   - **Both together**: when the standalone server already runs on the folder, `StartEmbedded` fails fast and tells
     the app the address of that server, so the app connects to it over HTTP.
   - **API started while Desktop runs**: the standalone server stops with a line that says Coral Desktop is using the
     folder.
   - A crash never leaves the folder blocked, and its old address is never used.
4. CLAUDE.md says what is true today.

No client UI changes. The clients' generated API types are regenerated (Web, Desktop). The standalone server behaves
as before, except that it stops at once with a clear line when another Coral process has its data folder.

## What exists

- `CoralServer.Build(options)` builds both servers. `Embedded = true` uses TestServer, no HTTPS redirect, no Swagger.
- `CoralHost.StartEmbedded(dataDirectory)` sets `CORAL_Paths__Data`, then reads `ApplicationConfiguration.AppData`
  to check it was not read before. That read loads the configuration, which **writes config.json** in an empty
  folder. Then it migrates and starts. In-process requests are marked as from loopback.
- `ApplicationConfiguration` is a process-wide `Lazy<IConfiguration>`: one data folder per process.
- With no data folder given, both servers use the same config.json (shared config folder) and the same data folder
  (`LocalApplicationData/Coral`). So they already share the database schema, the files and the JWT secret.
  A folder given with `CORAL_Paths__Data` keeps its own config.json inside it, for both servers alike.
- `POST /api/auth/local` signs in as the owner (first admin) without a password, from this machine or the LAN
  (`LocalSignInPolicy`, `Auth:LocalNetworkSignIn`). It answers 409 before any user exists. Users are made only by
  `POST /api/auth/register`, which needs a username and password.
- `User.PasswordHash` is a required string. `UserService.CreateUserAsync` makes the first user Admin.
- Nothing stops two servers on one data folder today. DuckDB's own file lock fails late, after SQLite migrations ran.
- `VERSION` is 2.0.0; the newest tag is v0.2.1. 2.0.0 is not released yet, so additions need no new bump
  (`docs/versioning.md`: the check compares with the newest tag, and the major is already higher).

## Changes

### 1. Data folder lock and the server file (`src/lib/Coral.Configuration`)

**The lock.** `DataFolderLock.Acquire(string dataFolder)` creates the folder if needed and opens
`<data>/coral.lock` with `FileShare.None`. It keeps the handle open for the server's lifetime.
- The OS drops the lock when the process ends, also on a crash or `kill -9`. Windows: an open handle with
  `FileShare.None`. Linux and macOS: .NET takes `flock(LOCK_EX | LOCK_NB)` for `FileShare.None`. I confirm this in
  the dotnet/runtime source before relying on it (`DOTNET_SYSTEM_IO_DISABLEFILELOCKING` turns it off).
- The lock file is never deleted, so there is no race between unlink and open.

**The server file.** Windows does not let others read a file opened with `FileShare.None`, so the address goes in a
second file, `<data>/coral.server.json`, written by the holder of the lock and readable while it runs:
```json
{ "kind": "standalone", "pid": 4242, "instanceId": "8f0c…", "startedAt": "2026-12-22T10:00:00Z",
  "addresses": ["http://127.0.0.1:5000", "https://localhost:5001"] }
```
- `kind` is `standalone` or `embedded`. A built-in server writes `addresses: []`: it has no port.
- `instanceId` is a new random id for each start. It proves which server answers (see below).
- Order for the holder: take the lock, **delete any old server file** (left by a crash), start, then write the new
  file with the addresses Kestrel really bound (`IServerAddressesFeature` after start, so port 0 gives the real port).
  It is written to a temp file and moved into place (`WriteOwnerOnly`). On a clean stop it is deleted, then the
  lock is released.
- **Addresses**: every bound address, in this order: loopback http, loopback https, then the rest. A wildcard host
  (`0.0.0.0`, `[::]`, `*`, `+`) becomes `127.0.0.1` (or `[::1]` for IPv6 only). A named host stays as it is.
- **An old file after a crash** is never trusted on its own: the server file is read only when the lock is held by
  someone. If the lock is free, the folder is not in use, and the new holder deletes the old file.

**The exception.** When the lock is held, `Acquire` throws `DataFolderInUseException` with:
- `Folder`;
- `Holder`: the server file as a record (`DataFolderHolder(Kind, Pid, InstanceId, StartedAt, Addresses)`), or
  null when there is none yet (a server that is still starting) or it can't be read.

**Where it is taken**, in `CoralServer.Build`, before anything writes:
- With a data folder override (`CORAL_Paths__Data`, which `StartEmbedded` sets): lock that folder first, before the
  configuration is loaded. So an in-use or empty folder gets no config.json, no migration, no writes.
- Without one (the default folder): load the configuration, then lock `Paths.Data`. If another server has this folder,
  its config.json already exists, so loading writes nothing.
- The lock and the server file are one singleton (`DataFolderOwner`), so `app.DisposeAsync()` removes the file and
  releases the lock after the workers stopped. The server file is written from an `IHostedService` /
  `ApplicationStarted` callback, once the addresses are known.

`StartEmbedded`: the "configuration was read before" check moves after the lock, and compares the path only when
the configuration was already loaded (a small `ApplicationConfiguration.IsLoaded`).

### 2. Both together: connect to the server that has the folder

- `CoralHost.FindRunningServer(DataFolderInUseException e, CancellationToken)` returns
  `RunningCoral(BaseAddress, LocalSignInAvailable)` for the standalone server on that folder, or null.
  - Null when `Holder` is null, its kind is `embedded`, or it has no addresses.
  - Else it tries each address in order: `GET /api/auth/status` with a 2 s timeout. The first answer whose
    `instanceId` equals the server file's `instanceId` wins. This proves the server that answers is the one on this
    folder, and not an old address that another program now uses.
  - https uses normal certificate checks. A server with only https and a certificate this computer does not trust
    gives null. The app can then show its own message.
- The app then signs in to that address with `POST /api/auth/local` over HTTP, as any client on this computer can.
  If the server turned local sign-in off (`Auth:LocalNetworkSignIn`), it answers 403 and the app asks for a password.
- `GET /api/auth/status` (`AuthStatusResponse`) gets `instanceId` (string): the random id of this server run. It says
  nothing about the folder. The built-in server answers it too. (Built: the plan named `GET /api/version`, but that
  needs a signed-in user. `GET /api/auth/status` is anonymous and already says whether local sign-in works.)

### 3. The standalone server when the folder is in use (`Program.cs`)

`Program.cs` catches `DataFolderInUseException`, prints one line and exits with code 1:
- holder kind `embedded`: "Coral Desktop is using the data folder {folder}. Close Coral Desktop and start again."
- otherwise: "Another Coral server is using the data folder {folder}. Stop it and start again."

### 4. Owner without a password

- **No new endpoint for the owner.** `EmbeddedCoral.SignInOwner(DeviceInfo device, Guid? deviceId = null,
  CancellationToken)` returns a `LoginResponse` (access token, refresh token, device id, user), the same shape
  `POST /api/auth/login` gives a native client. Only code in the Desktop process can call it. A standalone server
  has no `EmbeddedCoral`.
  - No users yet: create the owner (Admin) with **no password**, then sign in.
  - An owner exists (also one the standalone server made, with a password): sign in as the first admin, like
    `LocalLoginAsync`. Anyone who can run code as this OS user can already read the data folder and config.json's
    JWT secret, so this adds no access.
  - It skips `Auth:LocalNetworkSignIn`: that setting is about the network.
  - Two calls at once on first start: the unique username index makes the second insert fail; it then reads and
    signs in as the owner that exists.
- **Username**: `Environment.UserName` when it matches the username rule as it is (letters, numbers, dashes,
  underscores). Else (a space, a dot, an accent, empty) `admin`. Nothing is removed from it. A pure function,
  `OwnerName.From(string osUserName)`, so a test can give it a name with a space.
- **"No password"** is an empty `PasswordHash`. No migration. `User.HasPassword` (not mapped) names it.
  `UserService.ValidatePassword` returns `Failed` for an empty hash before it calls the hasher, so
  `POST /api/auth/login` never signs in a user without a password.

### 5. The first password through the API

`POST /api/auth/changePassword`, `ChangePasswordRequest.CurrentPassword` becomes optional (`string?`):
- **A user who has a password**: as today. `currentPassword` must match, from anywhere. Every other session ends.
- **A user who has no password**: `currentPassword` is ignored, and the new password is set, from any address.
  Proxy headers are not read. Other sessions stay signed in: no password was known before, so nothing is revoked.
- **Who can do this.** Any session signed in as a user who has no password. Users without a password exist only as
  the built-in server's owner, so in practice: the owner, or anyone who signed in as the owner through local sign-in
  (this computer, the local network, Tailscale, or a proxy whose address is in those ranges). The risk is the one
  under "What changes for sign-in". It ends when the owner sets a password.
- **Logs.** On start, while the owner has no password: warning "The owner {name} has no password. Anyone on the
  local network can set one." It names no screen: no app can set a first password yet. When it is set: information
  "The first password for {name} was set from {address}."
- An empty `newPassword` is refused (400), so no one can turn a password back into "no password".
- `EmbeddedCoral.SetOwnerPassword(password)` stays: the app can set it without HTTP, under the same rule
  (only when the owner has none).
- `UserDto.HasPassword` (bool, required). `GET /api/auth/me`, login and local sign-in answers carry it.
- **Missing: the apps' UI.** No app can set a first password yet (Desktop, Web and iOS have no screen for it). That
  is a follow-up task. Until then the owner sets it through the API, from any address that may use local sign-in:
  ```bash
  # Sign in as the owner without a password (this computer, the local network or Tailscale)
  token=$(curl -s -X POST http://<server>/api/auth/local -H 'Content-Type: application/json' \
    -d '{"device":{"name":"curl","type":"Native","os":"Linux"}}' | jq -r .accessToken)
  # Set the first password: no currentPassword while the owner has none
  curl -s -X POST http://<server>/api/auth/changePassword -H "Authorization: Bearer $token" \
    -H 'Content-Type: application/json' -d '{"newPassword":"<new password>"}'
  ```
  The PR says both: how to set it today, and that the UI is missing.

openapi.json: `hasPassword` on `UserDto`, `instanceId` on `AuthStatusResponse`, `currentPassword` no longer required,
and a description on `changePassword`. All additions. `VERSION` stays 2.0.0 (see "What exists"). I regenerate
`src/clients/Coral.Web/src/api/schema.d.ts` (`bun generate-client`) and Desktop's `Models.g.cs`
(`generate-models.py`). iOS's generator needs Swift on a Mac, so iOS types are not regenerated here; its decoder
ignores the new fields.

### 6. Small seams for tests

- `CoralServerOptions.ConfigureServices` (`Action<IServiceCollection>?`, null by default) and an overload
  `StartEmbedded(EmbeddedCoralOptions)` with `DataDirectory` and `ConfigureServices`. Tests use it to replace
  `IEmbeddingModelDownloader` with a stub, so CI does not download the embedding model on every run. (Built: the
  worker downloads the model as soon as it starts, so the seam is needed. The standalone child gets `HTTP_PROXY` and
  `HTTPS_PROXY` set to a closed port of 127.0.0.1, so its downloads fail at once.)
- SignalR works through TestServer on all three transports: long polling and server-sent events through `Handler`,
  and WebSockets through `EmbeddedCoral.CreateWebSocketClient()` in the client's `WebSocketFactory`. With WebSockets,
  the factory puts the token in the query (`access_token`), as the hub reads it there.

### 7. CLAUDE.md

- before: "**Coral.Desktop**: Avalonia desktop app that embeds the server"
- after: "**Coral.Desktop**: Avalonia desktop app. It connects to a Coral server over HTTP. `CoralHost.StartEmbedded`
  (src/server/Coral.Api/CoralHost.cs) can run the server inside the app, but Desktop does not call it yet."
- A test line under Testing for the new project.

## Copy

Lines a user can read (console, log, API errors):
- — → "Another Coral server is using the data folder {folder}." (exception message)
- — → "Coral Desktop is using the data folder {folder}. Close Coral Desktop and start again." (standalone console)
- — → "Another Coral server is using the data folder {folder}. Stop it and start again." (standalone console)
- — → "The owner {name} has no password. Anyone on the local network can set one." (server log, warning)
- — → "The first password for {name} was set from {address}." (server log)
- — → "Couldn't write coral.server.json. Coral Desktop can't find this server." (server log, warning)
- — → "A user with a password gives currentPassword. Other sessions then end. A user with no password sets the first one without currentPassword. This works once, from any address. Other sessions stay signed in." (changePassword description in openapi.json)
- — → "Enter a new password." (changePassword, empty new password, 400)
- "Current password is incorrect" stays as it is.

## Files

- `src/lib/Coral.Configuration/`: `DataFolderLock.cs` (new: the lock, the server file, `DataFolderHolder`,
  `DataFolderInUseException`); `Configuration.cs` (`IsLoaded`, the override path made public).
- `src/server/Coral.Api/`: `CoralServer.cs` (lock, server file, `ConfigureServices`), `CoralHost.cs` (order of
  checks, `SignInOwner`, `SetOwnerPassword`, `FindRunningServer`, options overload), `Program.cs` (in-use lines),
  `Controllers/AuthController.cs` (first password, `instanceId`), `ServerInstance.cs` (new), `openapi.json`
  (build output).
- `src/lib/Coral.Services/`: `AuthService.cs` (`OwnerLoginAsync`), `UserService.cs` (`CreateOwnerWithoutPasswordAsync`,
  `SetFirstPasswordAsync`, empty hash fails), `OwnerName.cs` (new).
- `src/lib/Coral.Database.Models/User.cs` (`HasPassword`, not mapped); `src/lib/Coral.Dto/Auth/AuthDtos.cs`
  (`UserDto.HasPassword`, `AuthStatusResponse.InstanceId`, optional `CurrentPassword`).
- Generated: `src/clients/Coral.Web/src/api/schema.d.ts`, `src/clients/Coral.Desktop/Api/Models.g.cs`. The fakes that
  build these types in `tests/clients/Coral.Desktop.Tests` and `src/clients/Coral.Web/e2e/mock-api.ts` send the new
  fields.
- `tests/lib/Coral.Api.EmbeddedTests/` (new test project) and `tests/lib/Coral.Api.EmbeddedTests.Runner/` (new
  console app), both added to the solution; unit tests in `tests/lib/Coral.Services.Tests` and
  `tests/lib/Coral.Api.Tests`.
- `CLAUDE.md`.

## Tests

**One data folder per process.** `dotnet test` runs each test assembly in its own process, so the new project gets
its own process-wide configuration. Its module initializer points `CORAL_Paths__Data` at a new empty temp folder A.
Parallel tests are off in this assembly, and no two servers run at once on one folder. Other test projects are not
affected. Tests that need a second folder run servers as child processes:
- the real standalone server: `dotnet Coral.Api.dll` with `CORAL_Paths__Data=<folder>` and
  `ASPNETCORE_URLS=http://127.0.0.1:0` (a free port, never 5031), `ASPNETCORE_ENVIRONMENT=Production`;
- the built-in server: `Coral.Api.EmbeddedTests.Runner <folder> <command>`, a small console app that calls
  `StartEmbedded`, signs in with `SignInOwner`, prints what it saw as JSON (albums, playlists, history, owner, or the
  in-use holder) and stops.

The new project references `Microsoft.AspNetCore.SignalR.Client` 11.0.1, the version Desktop already uses (already in
the NuGet cache; no new package for the solution).

An assembly fixture does the first start on folder A and the scan once, and records what it saw:
- **In use, empty folder**: hold `DataFolderLock` on A, call `StartEmbedded` → `DataFolderInUseException`; A holds
  only `coral.lock` (no config.json, no coral.db). Release.
- **First start**: `StartEmbedded` on empty A → coral.db exists with all migrations applied, `GET /api/health` and
  `GET /api/auth/status` (`requiresSetup: true`) answer through `Handler`.
- `SignInOwner` → a token; `GET /api/auth/me` answers the owner: Admin, the OS user name or `admin`,
  `hasPassword: false`.
- Add `tests/Content` as a music folder through the API, scan, wait until it ends, make a playlist with two tracks,
  record a play (`POST /api/history`), stop.

Built-in server tests (in-process, folder A, each starts and stops its own server):
- **Library**: albums list tests/Content's albums; `GetLocalFile` gives a path that exists, and its bytes match the
  file in tests/Content.
- **Stream**: the original-quality stream of a track through `Handler` gives the file's bytes and content type.
  (A transcoded stream needs ffmpeg; CI installs it, so I add one transcode check if it stays fast.)
- **Playback hub**: `HubConnectionBuilder` with `HttpMessageHandlerFactory = _ => Handler` and long polling:
  connect with the token, call a hub method, get its answer or event. Then the same with WebSockets
  (`WebSocketFactory` from TestServer) and server-sent events. The PR lists which transports work.
- **Owner**: `SignInOwner` twice gives the same user; `POST /api/auth/login` with that user and any password → 401.
- **Restart**: stop, start again on A → the albums, the playlist and the play are still there, and the owner signs in.
  After the stop: no `-wal`/`-shm` files left, coral.db and embeddings.db open with `FileShare.None`, DuckDB opens
  embeddings.db, `DataFolderLock.Acquire` succeeds, and there is no `coral.server.json`.
- **In use, built-in**: hold the lock, `StartEmbedded` → `DataFolderInUseException`, and no file in A changed (names,
  sizes, write times).
- **Server file of a built-in server**: while it runs, `coral.server.json` says `embedded`, this pid, no addresses.

Sharing the folder (child processes):
- **Built-in → standalone**: the standalone server on A answers the same albums, the playlist and the play history
  with the same ids. `POST /api/auth/local` signs in as the same owner (`hasPassword: false`).
- **Standalone → built-in**: the standalone server on a new folder B: register an owner with a password, add
  tests/Content, scan, a playlist, a play; stop. The runner on B: `SignInOwner` gives that owner
  (`hasPassword: true`), the same albums, playlist and history.
- **Both together**: the standalone server runs on A. In-process `StartEmbedded(A)` → `DataFolderInUseException`
  whose `Holder` is `standalone` with the child's real address; `FindRunningServer` gives that address;
  `POST /api/auth/local` there signs in as the owner; albums match. config.json was not written by the test process.
- **Wrong server at the address**: the test holds the lock on a folder C and writes a server file whose address is
  the standalone server on A, with another `instanceId` → `FindRunningServer` gives null.
- **Old address after a crash**: `kill -9` the standalone server on A → `coral.server.json` is still there with its
  address; `StartEmbedded(A)` starts (the lock is free), and the file now says `embedded` with this pid.
- **API started while Desktop runs**: the built-in server runs in-process on A; a standalone server on A exits with
  code 1 and the "Coral Desktop is using the data folder" line, before it touches coral.db. A second standalone on a
  folder a standalone server holds prints the "Another Coral server" line.
- **Crash releases the folder**: after `kill -9`, `DataFolderLock.Acquire` succeeds and a new standalone starts.

First password (standalone child, folder from "Built-in → standalone"):
- Signed in with local sign-in from 127.0.0.1, `changePassword` with no current password → 200, `hasPassword: true`,
  login with it works.
- Again with no current password → 400 "Current password is incorrect"; with the current one → 200.
- An empty new password → 400.
- From the local network: an Api.Tests controller test with `RemoteIpAddress` 192.168.1.20 and a user without a
  password → 200, and the log line names 192.168.1.20. (A real LAN client can't be made in CI.)
- Through a proxy in another place: the same with `RemoteIpAddress` 172.17.0.2 (a Docker bridge) → 200.
- After that, a second call with no current password from any address → 400.

Unit tests:
- `OwnerName.From`: "jp" → "jp", "John Smith" → "admin", "jp.glattetre" → "admin", "" → "admin", "José" → "admin",
  "DOMAIN\\jp" → "admin".
- The warning "The owner {name} has no password. Anyone on the local network can set one." on a start of the built-in server.
- Waiting for a scan: a scan stays active until its tracks are analysed, which never happens in these tests. The tests
  wait until every expected track is indexed and the album count stops changing.
- An empty hash fails `ValidatePassword` and `LoginAsync`.
- Server file addresses: `http://0.0.0.0:5000` → `http://127.0.0.1:5000`; `http://[::]:5000` → `http://[::1]:5000`;
  `http://+:80`, `https://localhost:5001` and `http://192.168.1.5:5000` ordered loopback http, loopback https, the rest.

Also: the whole `dotnet test`; a build of `src/server/Coral.Api`, and openapi.json changes only as listed;
`bunx eslint .` in Coral.Web after the type change; and the standalone server started by hand on a scratch folder
and a free port (sign-in, albums, stop).

Checked on one OS only: CI runs on Linux. The lock on macOS (flock) is checked by reading the .NET source, not by a
test. On Windows the user ran Coral.Api.EmbeddedTests natively at a7e2f75e: the lock (share mode), reading the server
file while the lock is held, and the crash cases pass there. Windows has no SIGTERM to send, so `StandaloneServer.Stop()`
is a kill there: a clean stop of the standalone server (exit code 0, coral.server.json removed) is tested on Linux only,
and `FolderOfTheBuiltInServer_OpensInTheStandaloneServer` checks it only off Windows. The PR says so.

## Open questions

Settled by the user (2026-12-22):
- `hasPassword` and `instanceId` stay required, as planned. The Desktop tests' fakes send them (Fakes.cs,
  NotPlayedYetTests.cs, SignInLocalTests.cs, SignInViewTests.cs), and so does Coral.Web's e2e mock API.
  `ServerVersionDto` is unchanged (`instanceId` is on `AuthStatusResponse`), so the version tests need nothing. A
  Desktop built from this branch can't read `GET /api/auth/me` or `/api/auth/status` from main's server: the box's
  coral service shows it in the Desktop real-server tests, which pass against `.kiruna/scratch-api.sh`.
- The first password can be set from any address, also through a reverse proxy, and only while the user has no
  password. No setup code and no extra setting.
- Local sign-in with `Auth:LocalNetworkSignIn` off stays closed, also from loopback. An owner without a password on
  such a server sets the password first, through the built-in server or with the setting on.

Still open:
- https with a certificate this computer does not trust: `FindRunningServer` does not accept it, even on loopback.
- Coral.Cli opens the same databases and does not take the lock. I leave it as is; it is a developer tool.
- An older Coral version without the lock on the same folder is not detected. Only versions with this change see
  each other.
