# 218: Desktop tasks get the Coral test server with real music

## Goal

Desktop tasks get the same `coral` scratch server as the server and web areas: real albums, covers and embeddings at
`$KIRUNA_SERVICE_CORAL_URL`. A desktop task can then draw the real views against it in the headless view tests and
save PNGs for `add_screenshot`. Fake data stays for unit tests and exact states.

## What I found

- `.kiruna/areas.yml`: the `*coral` anchor is used by `server` and `web`. `desktop` has no `services:`.
- The desktop app can't run with a screen in the box. The way to draw it is the Avalonia headless view tests in
  `tests/clients/Coral.Desktop.Tests` (`[AvaloniaFact]`, `window.CaptureRenderedFrame()`).
- `ViewShell.Create(api, ...)` already takes any `ICoralApi`. It defaults to the fake `Make.Api()`. A real
  `CoralApi(uri, new Tokens(access, refresh), ...)` can be passed in as is.
- The desktop client has no call for `POST /api/auth/local` (only `CoralApi.Login` with a password), and
  `Models.g.cs` has no `LocalLoginRequest`. The server answers local sign-in like login (`LoginResponse` with
  `accessToken` and `refreshToken` for a `Native` device).
- Existing opt-in real-server tests (`Snapshots`, `LiveServerTests`, `RemoteControlLiveTests`) use
  `CORAL_SNAPSHOT_SERVER` with a user and password, and return early when it is not set. They stay as they are.

## What changes

1. `.kiruna/areas.yml`: the desktop area gets `services: { coral: *coral }`. The header comment says server, web and
   desktop get `coral`.
2. New test helper `tests/clients/Coral.Desktop.Tests/RealServer.cs`:
   - `RealServer.Url`: `$KIRUNA_SERVICE_CORAL_URL` as a `Uri`, or null.
   - `RealServer.SignIn()`: posts `{"device":{"name":"Coral.Desktop.Tests","type":"Native","os":"Linux"}}` to
     `api/auth/local`, reads `LoginResponse`, returns a `CoralApi` with those tokens.
   - Used as `var ui = await ViewShell.Create(await RealServer.SignIn(), name: "real");`.
3. New test `tests/clients/Coral.Desktop.Tests/RealServerViewTests.cs` (in the `Snapshots` collection): when the
   variable is set, it signs in, shows Home, opens the first album, and when `CORAL_VIEW_OUT` is set saves
   `real-home.png` and `real-album.png`. It asserts the pages load without an error and the album has tracks. When the
   variable is not set it returns at once, like the other live tests, so CI and a normal `dotnet test` are unchanged.
   It is also the example a later task copies.
4. Docs:
   - `.kiruna/README.md`: the section title says server, web and desktop. A new **Desktop** bullet: run the view tests
     with the variable set, the helper, the filter command, where the PNGs land.
   - `CLAUDE.md`: line 214 (only server and web have the server) names desktop too. The Coral.Desktop screenshot line
     under Design rules mentions `RealServer.SignIn()`. One line on when to use which: fake data (`Make.Api()`) for
     unit tests and exact states that are hard to reach (errors, empty, offline); the real server for screenshots and
     for checking how a change looks and behaves with real covers, long titles, big albums and real recommendations.

Command a desktop task runs (written into the README):

```bash
CORAL_VIEW_OUT=/job/shots dotnet test tests/clients/Coral.Desktop.Tests --filter RealServerViewTests
```

## Files

- `.kiruna/areas.yml`
- `.kiruna/README.md`
- `CLAUDE.md`
- `tests/clients/Coral.Desktop.Tests/RealServer.cs` (new)
- `tests/clients/Coral.Desktop.Tests/RealServerViewTests.cs` (new)

No app code and no user-facing copy change.

## How I test it

This box has no `coral` service (areas.yml is read from main). So:

1. Make 3 to 4 small albums with ffmpeg in a temp folder: sine tones with tags, an embedded cover, one long album
   title and one album with many tracks.
2. Start a scratch Coral.Api on a free port with its own data folder (`--no-launch-profile`, Development,
   `CORAL_Paths__Data=$(mktemp -d)`). Register the first user, add the music folder, wait for the scan.
3. `bun .kiruna/check-coral-service.ts http://127.0.0.1:<port>` to check local sign-in and the albums.
4. Run `RealServerViewTests` with `KIRUNA_SERVICE_CORAL_URL` pointing at it and `CORAL_VIEW_OUT` set. Look at the
   PNGs and show them.
5. Run the whole desktop test project without the variable: same result as on main, the new test passes at once.
6. Stop the server and remove its data.

Embeddings may not be made on the scratch server, so recommendations may be empty there. That's fine for the helper.

## For the first desktop task after the merge

Check that `$KIRUNA_SERVICE_CORAL_URL` is set in the box, `bun .kiruna/check-coral-service.ts` passes, and
`RealServerViewTests` saves Home and an album with real covers. Check that the `coral` host name signs in from the
desktop box (`TrustedHostNames=coral`, as for web).

## Open questions

- Skip or pass: `[AvaloniaFact]` has no dynamic skip, so the test returns early and shows as passed, like the
  existing live tests. I assume that is fine.
- Name: I'll use `RealServer` to set it apart from the `CORAL_SNAPSHOT_*` live tests, which need a password.
- Play on: `ViewShell` doesn't connect the playback hub, so the real-server views have no Play on devices. I leave it
  that way.
