# 378 Coral.iOS: local sign-in (built, on branch ios-local-sign-in)

## Goal

The iOS app signs in without a password on the local network or Tailscale, like Coral.Web and Coral.Desktop
(`POST /api/Auth/local`, `localSignInAvailable` in `GET /api/Auth/status`). The work is built on branch
`ios-local-sign-in` (921d7fa2, based on bf425a29). This task brings it onto today's main, adds a UI test against
a local server, gets a design check of SignInView, and opens a PR for the user to read before it merges.

## Where the branch stands against main

main is 831 commits past the branch's base. What that changes:

- **Generated client.** main's `Coral/API/Generated` already has `localSignInAvailable: Bool` (required) and the
  required `genres` and `sortIndex`. The branch's two call-site fixes (Models.swift Track init,
  OfflineLibrary.swift `genres: []`) are already on main. So most of the branch's 1,800-line generated diff is
  obsolete.
- **SignInView.swift** changed on main (copy rewritten to the copy rule, `signin-error` identifier). Small,
  readable conflict.
- **CoralAPI.swift, AppModel.swift**: the branch's additions should apply cleanly or with a small conflict.

## What changes

1. **Rebase** `ios-local-sign-in` on main into this task's branch. For conflicts in `Coral/API/Generated/*`,
   Models.swift and OfflineLibrary.swift, take main's version. Then add `LocalLogin` to
   `openapi/openapi-generator-config.yaml` (the branch's one-line change) and run `scripts/generate-client.sh`
   against main's `openapi.json`. The generated diff should then be only the `localLogin` operation and
   `LocalLoginRequest`.
2. **CoralAPI.swift** (from the branch): `localSignInAvailable(server:)` reads `/api/Auth/status`;
   `localLogin(server:deviceId:)` posts the device like `login` does.
3. **AppModel.signIn** (from the branch, adjusted): local sign-in when username and password are both empty, else
   password sign-in. Logs "local sign in" in AuthLog. It saves `localSignIn` in UserDefaults; after a local
   sign-in the sign-in screen leaves the username empty (it would otherwise show the owner's name and turn local
   sign-in off). `-uitest-reset` clears it.
4. **SignInView.swift** (from the branch, adjusted):
   - `.task(id: server)` asks the server once typing pauses (400 ms). When it allows local sign-in, Sign in is
     enabled with only the server address.
   - A refused local sign-in (403, a new `APIError.forbidden`) shows the error under the group on the password
     field. Other failures keep their own messages.
   - From the design check: `local` turns off as soon as the address changes; Sign in gets a VoiceOver hint then;
     a new error is announced to VoiceOver. The server field's return key stays Next: iOS does not change the key
     while the field is being typed in, so a Go key for local sign-in showed Next and signed in.
   - Small internal init that sets the starting server, `local` and `error`, so `#Preview` and ShotCases can show
     exact states. The app keeps using `SignInView()`.
   - `#Preview`s: empty; server typed and local sign-in available (Sign in enabled); local sign-in refused (error).
5. **docs/design/ios/README.md**, Sign in section: one new bullet and one new error line, both listed under Copy.

### Copy

- "Please enter your username and password" (branch) → "Enter your username and password". main already changed
  "Please enter a valid server address" to "Enter a valid server address", so this matches it.
- docs/design/ios/README.md, Sign in section, a new bullet after "The disabled Sign in text is at 58% opacity.":
  — → "When the server allows local sign-in, Sign in works with only the server address."
- docs/design/ios/README.md, the error list, a new line after "Username or password is incorrect":
  — → "Enter your username and password"
- VoiceOver hint on Sign in, only when local sign-in is on: — → "Signs in without a password on this network"
- No other copy changes.

## Files

- `src/clients/Coral.iOS/openapi/openapi-generator-config.yaml`
- `src/clients/Coral.iOS/Coral/API/Generated/*` (regenerated, not edited)
- `src/clients/Coral.iOS/Coral/API/CoralAPI.swift`
- `src/clients/Coral.iOS/Coral/App/AppModel.swift`
- `src/clients/Coral.iOS/Coral/UI/SignInView.swift`
- `src/clients/Coral.iOS/CoralUITests/CoralUITests.swift`
- `src/clients/Coral.iOS/CoralTests/Shots/ShotCases.swift`
- `.github/workflows/ios.yml` (add the new test to `SMOKE_TESTS`)
- `docs/design/ios/README.md`

## Tests

- **New UI test `testLocalSignIn`**: from the reset sign-in screen, type only the server address
  (`CORAL_TEST_SERVER`), wait until Sign in is enabled, tap it, wait for the hub (`waitForHub`). It runs against
  the coral service here (`$KIRUNA_SERVICE_CORAL_URL` answers `localSignInAvailable: true` on 127.0.0.1) and
  against CI's `ci-server.sh` server on localhost, which also allows it. Added to CI's smoke tests.
- `testWrongPasswordShowsError` still passes: a typed password uses password sign-in even when local sign-in is
  available.
- `testStaleTokenRefreshes` and the unit tests run unchanged.
- Build Debug and Release with kiruna-xcodebuild.
- **Screens**: ShotCases render of the three #Preview states with fake data. Simulator screenshots against the
  coral service with real music: the sign-in screen with the address typed and Sign in enabled, and the hub after
  signing in.
- **Design check**: no `design-guardian` agent is set up in this session. A review subagent checks SignInView and
  the screenshots against `docs/design/ios/README.md`, the copy rule and Apple's HIG.
- No performance change, so no Time Profiler numbers.

## Open questions

- Username typed, password empty: the branch signs in as the server's owner and ignores the username. Simpler and
  safer: use local sign-in only when both username and password are empty. I plan to do that unless you say no.
- The screen gives no hint that the password can stay empty. Sign in just turns on. The branch kept the layout
  as it is. I keep it, and the design check may ask for more.
- A refused local sign-in cannot happen against the coral service or CI's server (both allow it), so that state
  is checked in #Preview only, with no UI test.
- #383 (PR #236) splits CoralUITests.swift into class files and names smoke tests Class/test. It had not merged
  when this was built (origin/main b3e5cb20), so `testLocalSignIn` is in CoralUITests.swift and SMOKE_TESTS. If
  #383 merges first, the merge moves it to SignInUITests.swift and lists it as `SignInUITests/testLocalSignIn`.
  `scripts/ci-smoke-tests.sh` picks every smoke test for a change in Coral/UI, Coral/App or CoralUITests, so
  sign-in changes run it either way.
- The PR opens from this task's branch (kiruna opens it after review). `ios-local-sign-in` stays as it is on origin.
