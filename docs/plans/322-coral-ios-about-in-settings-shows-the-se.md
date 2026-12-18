# 322: Coral.iOS: About in Settings shows the server's and the app's version

## Goal

Coral.iOS gets the About group that #305 (PR #193) added to Coral.Web and Coral.Desktop. Settings shows the app's
and the server's version, each as "0.2.0 · 4e4eeea · 16 Dec 2026" (version, short commit, the commit's date). Same
endpoint (`GET /api/Version`, operation `ServerVersion`), same copy, same states.

## Design (approved)

On this branch with fake values (`AboutSection` in `Coral/UI/SettingsView.swift`, `#Preview`s at the end of the
file). Rendered on the simulator, light and dark.

- After the App section, before Sign out: the section header "About" (as "Server" and "App"), then one card with two
  52pt rows, "App" and "Server". No icons and no chevrons. It reuses the Account page's `SettingsValueRow`: the
  title in body, the value at the right in body and the value colour, as iOS Settings › General › About.
- Values use monospaced digits. A long press on a value shows the system Copy menu (`.textSelection(.enabled)`).
  No copy button and no toast.
- At accessibility text sizes the value goes under the title (`SettingsValueRow` already does this).
- VoiceOver reads each row as one item: "Server, 0.2.0 · 4e4eeea · 16 Dec 2026".
- The app and the server can be at different commits. Both show, with no warning.

States of the Server row (as web and desktop):

| State | Server value |
|---|---|
| Loading | empty, the row keeps its 52pt |
| Both known | `0.2.0 · 4e4eeea · 16 Dec 2026` |
| Server can't be reached (`APIError.unreachable`, `.timedOut`) | Offline |
| Older server, no version endpoint (404, `APIError.notFound`) | Older version |
| Any other error | Unknown |
| Server built without git | `0.2.0` |

The App row: `0.2.0 · 10cfaac · 17 Dec 2026`, or `0.2.0` for a build without git.

The date is "d MMM yyyy" with an English short month on every locale, in the phone's time zone, as web and desktop.

### Copy (before → after)

- — → "About" (section header)
- — → "App" (row label)
- — → "Server" (row label)
- — → "0.2.0 · 4e4eeea · 16 Dec 2026" (value)
- — → "Offline"
- — → "Older version"
- — → "Unknown"

All seven are the lines #305 approved for web and desktop.

## What changes

### The app's version, commit and date at build time

The app's version is the repo's `VERSION` file, as for the server and the web app. `MARKETING_VERSION` in
`project.yml` (0.1.0, the App Store number) stays as it is (see open questions).

- `project.yml`: a post-build script on the Coral target, "Coral build info" (`scripts/build-info.sh`). The processed
  Info.plist is its input file, so Xcode runs it after writing the plist (without that it ran first and the keys
  were lost). It reads `$SRCROOT/../../../VERSION`,
  then the commit and the commit's date from `CORAL_COMMIT` / `CORAL_COMMIT_DATE` when set, else from git
  (`git rev-parse HEAD`, `git log -1 --format=%cI`, errors ignored). It writes `CoralVersion`, `CoralCommit` and
  `CoralCommitDate` into the built app's Info.plist (`$TARGET_BUILD_DIR/$INFOPLIST_PATH`) with PlistBuddy. It never
  fails the build: a missing `VERSION` or no git leaves the keys out. It writes only into the build folder.
- `Coral/App/BuildInfo.swift` (new): `BuildInfo(version, commit?, date?)` read from `Bundle.main`. With no
  `CoralVersion` key it falls back to `CFBundleShortVersionString`.

### The server's version

- `openapi/openapi-generator-config.yaml`: add `ServerVersion`. Run `scripts/generate-client.sh`, which adds
  `serverVersion()` and `Components.Schemas.ServerVersionDto` to `Coral/API/Generated`. Not edited by hand. The
  spec had moved on since the last run, so the regenerated files also gain `bpm` and `bpmSource` on track DTOs
  (optional, nothing reads them yet).
- `Coral/App/BuildInfo.swift` also holds the pure functions the tests call:
  - `versionText(_ b: BuildInfo) -> String`: version, the first 7 characters of the commit, the date, joined by
    " · "; empty parts drop out.
  - `versionDate(_ d: Date, timeZone:) -> String`: "16 Dec 2026" (`en_US_POSIX`, "d MMM yyyy").
  - `serverVersionText(_ r: Result<ServerVersionDto, APIError>) -> String`: the version text, or "Offline",
    "Older version", "Unknown".

### Settings

- `SettingsSheet`: `@State private var serverVersion: String?`. Its own `.task` loads `GET /api/Version` beside the
  other counts, so a slow answer holds up nothing, and sets the text from `serverVersionText`. A failure never fails the page. The App row reads
  `versionText(BuildInfo.main)`. The fake values and the comment go.
- `AboutSection` and the `SettingsValueRow` `copyable` flag stay as designed. The `#Preview`s stay (DEBUG only).

### Design rules

`docs/design/ios/README.md`, Settings: the About group after App, its rows and the states above.

## Files

- New: `src/clients/Coral.iOS/Coral/App/BuildInfo.swift`, `src/clients/Coral.iOS/CoralTests/AboutTests.swift`,
  `src/clients/Coral.iOS/scripts/build-info.sh`.
- UI test: `testAboutShowsVersions` in `src/clients/Coral.iOS/CoralUITests/CoralUITests.swift`.
- Changed: `src/clients/Coral.iOS/Coral/UI/SettingsView.swift` (UI already on this branch, then wiring),
  `src/clients/Coral.iOS/project.yml`, `src/clients/Coral.iOS/openapi/openapi-generator-config.yaml`,
  `src/clients/Coral.iOS/Coral/API/Generated/*` (generated), `docs/design/ios/README.md`,
  `src/clients/Coral.iOS/README.md` (one line on where the app's version comes from).

## Tests

- **Unit tests** (`CoralTests/AboutTests.swift`, XCTest, no network):
  - Both known: a DTO with version, commit and date gives "0.2.0 · 4e4eeea · 16 Dec 2026"; without commit and date
    gives "0.2.0".
  - Server not reachable: `.unreachable` and `.timedOut` give "Offline".
  - Server too old: `.notFound` gives "Older version"; `.server` gives "Unknown".
  - The date: an English month under a German locale, and the day in the given time zone.
  - `BuildInfo` from an Info.plist dictionary with and without the Coral keys.
- **Build**: `kiruna-xcodebuild … test` runs CoralTests; the built Info.plist has the three keys.
- **Real run** (`testAboutShowsVersions`, a debug session from `scripts/test-server.sh`): against the coral service
  the Server row matches "0.2.0 · <commit> · <date>" and the App row starts with the version. Then the same session
  pointed at a port with nothing on it (`CORAL_TEST_DEAD_SERVER`, default `http://127.0.0.1:9`): "Server, Offline".
  It skips without a debug session.
- "Older version" can't be reached with the coral service; the unit test covers it.

## Open questions

Both were answered with the default when the plan was approved:
1. **App Store version.** `MARKETING_VERSION` stays 0.1.0; the App row shows `VERSION`.
2. **Server row while offline.** Settings asks the server when it opens; a failure reads "Offline". No reload when
   the app comes back online while Settings is open.
