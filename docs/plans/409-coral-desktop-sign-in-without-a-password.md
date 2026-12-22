# 409. Coral.Desktop: sign in without a password on the local network

## Goal
Desktop signs in without a password when the server allows it (local network or Tailscale), with the same
behaviour as iOS (task 378, PR #241). The page looks the same. Desktop only: no server, Coral.Web or Coral.iOS change.

## What exists
- Server: `GET api/Auth/status` answers `requiresSetup` and `localSignInAvailable`. `POST api/Auth/local`
  (`LocalLoginRequest { Device, DeviceId }`) answers a `LoginResponse`, 403 when refused, 409 before setup.
  Both models are already in `Api/Models.g.cs` (`AuthStatusResponse.LocalSignInAvailable`, `LocalLoginRequest`).
- iOS (`Coral/UI/SignInView.swift`, `CoralAPI.localSignInAvailable`/`localLogin`, `AppModel.signIn`):
  - asks 400 ms after Server last changed, cancels the ask when Server changes again;
  - available = the status answered, `!requiresSetup && localSignInAvailable`; any failure = not available;
  - local sign-in = available and Username and Password both empty; Sign in is enabled when Server is filled and
    (local sign-in, or both Username and Password filled);
  - 403 on a local sign-in: available goes false, Password gets the error ring, "Enter your username and password".
- Desktop: `SignInViewModel` calls the static `CoralApi.Login` (status, then `api/Auth/login`). `ShellViewModel`
  fills `SignIn.Server` in `Start()` (saved session or last server) and keeps it on `SignOut()`. Nothing signs in
  on its own except the DEBUG-only `CORAL_DEV_SERVER` path, which stays as it is.

## Changes

### `Api/CoralApi.cs`
1. `public static async Task<bool> LocalSignInAvailable(Uri server, HttpMessageHandler? handler = null, CancellationToken ct = default)`:
   GET `api/Auth/status`; true only for `!RequiresSetup && LocalSignInAvailable`. Any `CoralApiException`
   (unreachable, error status, unreadable answer) is false. Cancellation still throws, so the caller can drop it.
2. `public static async Task<LoginResponse> LocalLogin(Uri server, Guid? deviceId, HttpMessageHandler? handler = null, CancellationToken ct = default)`:
   POST `api/Auth/local` with `LocalLoginRequest { Device = native DeviceInfo (same as Login), DeviceId }`.
   A 409 throws the same `NeedsSetup` exception as `Login`. A 403 keeps its status (Forbidden).
   The device part of the body is shared with `Login` through a small private helper.

### `ViewModels/SignInViewModel.cs`
3. New state: `[ObservableProperty] bool _localAvailable` (notifies `SubmitCommand`), and
   `bool IsLocalSignIn => LocalAvailable && Username.Trim().Length == 0 && Password.Length == 0`.
4. `CanSubmit` = Server filled and (`IsLocalSignIn` or Username and Password both filled).
5. The ask: `OnServerChanged` (already there; clears `ServerProblem`) also calls `CheckLocal()`.
   `CheckLocal()` sets `LocalAvailable = false`, cancels the earlier ask (its `CancellationTokenSource`), bumps an
   `int _asked` version, and starts `AskLocal(server, version, token)`: wait `AskDelay` (400 ms), call
   `CoralApi.LocalSignInAvailable`, and set `LocalAvailable` only when the version is still the current one and the
   token isn't cancelled. So an old answer for a changed address is dropped. Everything runs on the UI thread
   (property setters and awaits resume there); there is no lock, only the version checked on read.
   An address that `CoralApi.Normalize` rejects is not asked.
6. `Submit`: when `IsLocalSignIn`, call `CoralApi.LocalLogin(server, null)`; otherwise `CoralApi.Login` as today.
   Errors are handled as today, plus:
   - 403 on a local sign-in: `LocalAvailable = false`, `PasswordProblem = true`, message
     "Enter your username and password" (the iOS line). Sign in then needs both fields, as on iOS.
   - 409 on a local sign-in: the existing not-set-up line with the link (via `NeedsSetup`).
7. Test seams, internal: `internal HttpMessageHandler? Handler { get; set; }` passed to both static calls, and
   `internal TimeSpan AskDelay { get; set; } = 400 ms`. No new constructor parameters for `ShellViewModel`.

### `ViewModels/ShellViewModel.cs`
8. "Ask when the page opens with Server filled": `Start()` already sets `SignIn.Server`, which starts the ask.
   When a saved session opens at once, the ask is dropped: after the delay, `AskLocal` returns when
   `shell.IsSignedIn` is true. No change in `Start()`.
9. `SignOut()`: after `Api = null`, call `SignIn.CheckLocal()` so the button reflects the server now. Nothing
   submits. The next sign-in happens only when the user presses Sign in.

### `Views/SignInView.axaml`
No change. Same fields, same button, same layout. The button is enabled with only Server filled when local
sign-in is available.

### `docs/design/web/README.md`, "Desktop sign-in"
10. Add: "- When the server allows local sign-in, Sign in works with only the server address." (the iOS line).
    Add the refused line to the desktop list: "- A refused local sign-in rings Password and shows “Enter your
    username and password”."

## Copy (before → after)
- — → "Enter your username and password" (under the group, when the server refuses a local sign-in; same as iOS)
- Design rules: — → "When the server allows local sign-in, Sign in works with only the server address."
- Design rules: — → "A refused local sign-in rings Password and shows “Enter your username and password”."
No other line changes.

## Tests (`tests/clients/Coral.Desktop.Tests/SignInLocalTests.cs`)
View-model tests on `ViewShell.Create()` (signed out: `shell.SignOut()` first, or `Api = null`), with a fake
`HttpMessageHandler` that answers `api/Auth/status`, `api/Auth/local` and `api/Auth/login` and records the calls,
and `AskDelay` = 0 (one test keeps a delay to check the debounce).
- **Allowed:** status `localSignInAvailable: true` → only Server filled enables Sign in; Submit posts
  `api/Auth/local` (not login) and the shell is signed in.
- **Both fields filled while allowed:** Submit posts `api/Auth/login`.
- **One field filled while allowed:** Sign in disabled.
- **Not allowed:** `false` → Sign in stays disabled with only Server; works with both fields as today.
- **Refused:** status allows, `api/Auth/local` answers 403 → Password ring, "Enter your username and password",
  `LocalAvailable` false, Sign in disabled until both fields are filled.
- **Unreachable:** the handler throws `HttpRequestException` → not available, no message shown, page as today.
- **Not set up:** status `requiresSetup: true` → not available; and a local POST answering 409 → the not-set-up
  line with the link.
- **Old answer:** the first address's answer is held open, Server changes, the second answers false, then the
  first answers true → `LocalAvailable` stays false. Also typing fast asks only once (debounce).
- **Sign out:** signed in, then `SignOut()` with an allowing server → the page shows, Sign in is enabled, no
  request to `api/Auth/local` is made and the shell stays signed out.
- **Real server** (skips without `KIRUNA_SERVICE_CORAL_URL`): Server = the coral URL, both fields empty, wait for
  `LocalAvailable`, Submit → signed in as the owner.
- Existing `CoralApi.Login` users and the not-set-up / wrong-password paths keep their tests passing.

## Screenshots
Before (main, `git worktree`) and after, dark and light, from a headless view test of the sign-in page
(`CORAL_VIEW_OUT`): Server filled with the coral URL, fields empty. After: the Sign in button is enabled; the
layout is the same. Also after: the refused state. Shots go on the task, not in the repo.

## Open questions / assumptions
- The task quotes "Please enter your username and password", but iOS shows "Enter your username and password".
  I use the iOS line: the task says "the same message as iOS", and the copy rule prefers the shorter line.
- iOS adds a VoiceOver hint on the button ("Signs in without a password on this network"). I leave it out to keep
  the page the same. Say if Desktop should have it as the button's help text.
- After a refused local sign-in, the page asks again only when Server changes or after Sign out (as iOS).
