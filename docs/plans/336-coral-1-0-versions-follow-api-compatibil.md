# 336: Coral 1.0: versions follow API compatibility, apps check the server, the server checks for updates

## Goal

Coral's version number says what an app can expect from a server. The server goes to 1.0.0. CI stops a pull request
whose API change doesn't match the bump in VERSION. The server checks GitHub once a day for a newer release, and
Coral.Web's Settings › About shows when one is out. Desktop and iOS follow in their own tasks.

## The rules (new docs/versioning.md)

A short page with the user's rules as given in the task:
- Server, Web, Desktop: major.minor.patch from VERSION. Major: breaking API change (endpoint or field removed or
  renamed, or its meaning changed). Minor: the API gains something. Patch: server fixes. Web and Desktop always
  have the server's exact version.
- Apps that ship on their own (iOS): major.minor.app-change plus the platform's build number, shown "1.4.2 (37)".
  major.minor is the server version the app needs; only the server raises it.
- Compatibility: an app on X.Y works with a server on X.Z when Z >= Y. Patch and app-change never matter.
- How CI checks it (below), and how to release (change VERSION in a PR, merge, push the matching tag: as today).

## What changes

### 1. VERSION 1.0.0

`VERSION` becomes `1.0.0`. Directory.Build.props, vite.config.ts and create-release.yml already read it. Tests that
read the file (`TheServersBuild_IsTheVersionFile`) keep passing; tests with a literal "0.2.0" are fixtures and stay.

### 2. CI: the API change must match the version bump

New script `.github/scripts/check-api-version.sh`, run by a new step in the `build` job of `dotnet.yml`, after
"Check openapi.json is up to date" (so it compares the file the build wrote).

- **Tool: oasdiff** (github.com/oasdiff/oasdiff, Apache-2.0), pinned to v1.46.0. The step downloads the release
  tarball from GitHub and checks its sha256 (pinned in the script). No GitHub Action is added. The PR description
  names it.
- The base is the newest tag matching `v[0-9]*` (`git tag --sort=-v:refname`). The checkout needs
  `fetch-depth: 0` (or `fetch-tags: true`) for that. The base spec is read with `git show <tag>:src/server/Coral.Api/openapi.json`.
- It passes with a notice when there is no tag, or the tag has no openapi.json at that path. Today the tags are
  v0.1.0, v0.2.0 and v0.2.1 (2023), none with the file, so the check passes until the first 1.x release is tagged.
- How oasdiff classifies (read in its docs and checked on Coral's own spec history):
  - `oasdiff breaking --fail-on ERR` reports definite breaking changes (ERR) and maybe-breaking ones (WARN).
    `oasdiff changelog` reports those plus non-breaking changes (INFO), for example `endpoint-added` and
    `response-optional-property-added`. Summary and description edits are not in the changelog.
  - Tried on Coral's commits: adding `bpm` to the track DTOs is 23 INFO changes, the ratings endpoints are 3 INFO
    `endpoint-added`. Reversed, the removed endpoints are 3 ERR `api-path-removed-without-deprecation`.
  - A removed optional response field is INFO by default (`response-optional-property-removed`). By the user's rules
    a removed or renamed field is breaking, so `.github/oasdiff-levels.txt` raises it to `err`
    (`--severity-levels`). A rename shows as removed + added, so it is caught too.
  - A new enum value in a response (`response-property-enum-value-added`) is ERR by default. That fits Coral:
    Desktop and iOS decode the hub's enums strictly, so a new value breaks them.
- The rule, with `base` = the tag's version and `head` = VERSION:
  - any ERR or WARN change: head's major must be higher than base's, or the step fails.
  - any INFO change (and nothing above): head's major.minor must be higher than base's.
  - no change: passes at any version.
- On failure it prints the oasdiff changes and one `::error::` line, for example
  "The API has a breaking change since v1.0.0. Raise the major version in VERSION (2.0.0)."

### 3. Compatibility as a shared rule, with a helper

- `src/lib/Coral.Configuration/CoralVersion.cs`: `record CoralVersion(int Major, int Minor, int Patch)` with
  `TryParse` ("1.2.3", "v1.2.3"; a "-beta" or "+sha" suffix is dropped), `IsNewerThan` and
  `Supports(CoralVersion app)` (same major, server minor >= app minor). Coral.Configuration is the project Desktop
  already links (`BuildInfo.cs`), so Desktop can use the same file later.
- `src/clients/Coral.Web/src/lib/version.ts`: `isNewer(latest, current)` for the About row. Web needs no
  compatibility notice (it always matches its server).
- docs/versioning.md states the rule so iOS (Swift) follows it.

### 4. Update check on the server

- `IReleaseSource` (Coral.Api/Updates, next to its worker; Coral.Api has IHttpClientFactory, so no package is added): `Task<string?> LatestVersion(CancellationToken)`. The one implementation,
  `GitHubReleaseSource`, reads `GET https://api.github.com/repos/GOATS2K/Coral/releases/latest` (no token;
  `User-Agent: Coral/<version>`, `Accept: application/vnd.github+json`) and returns `tag_name` without its `v`.
  That endpoint skips drafts and pre-releases. A 404 (no releases) answers null. A proxy (Constellation) later is a
  second implementation.
- `UpdateCheck` (singleton) holds the newest version as one immutable value, swapped in one step
  (`Volatile.Write`). Only `UpdateCheckWorker` writes it. `VersionController` reads it. No lock.
- `UpdateCheckWorker : BackgroundService`: when enabled, checks 1 minute after start, then every 24 h
  (`PeriodicTimer` with the injected `TimeProvider`). A failure is logged as a warning and sets the value to null,
  as the task says. It never throws out of the loop.
- When it runs: `UpdateCheck.IsOn(bool releaseBuild, IHostEnvironment env, UpdateCheckSettings settings)`:
  - a Release build (`#if DEBUG` in Coral.Api gives `releaseBuild`), and
  - not the Development environment, and
  - `ServerConfiguration.UpdateCheck.Enabled` (new `UpdateCheckSettings`, default `true`; config.json
    `"UpdateCheck": { "Enabled": false }` or `CORAL_UpdateCheck__Enabled=false`). A missing section binds the
    default, so no config migration is needed.
  - The worker logs once at start whether the check is on and why it is off.
- Desktop's embedded server is built Release and runs in Production, so it checks too. That gives Desktop the same
  `latest` later. Desktop's UI is not changed.
- `.kiruna/areas.yml`: the `coral` service (main's published image) gets `CORAL_UpdateCheck__Enabled: "false"`, so
  agent boxes never call GitHub. Scratch servers (`dotnet run`, Debug, Development) and tests are off by the rule.
- `ServerVersionDto` gains `string? Latest` ("the newest release, null when unknown or the check is off").
  The endpoint stays as it is otherwise.

### 5. Coral.Web Settings › About (design on this branch)

When `latest` is newer than the server's version, a separate line shows under the About card:
"Server update available: 1.1.0". It uses the card footer style (`.set-footer`, 13/18, 8 under the card) in the
brand text colour. The App and Server rows stay as they are. No link, no button, no badge. Shown to every signed-in
user. Same at narrow widths.

The design code is on this branch: `AboutGroup` takes `update`, and `?latest=1.1.0` fakes it (to be removed when
wired). The style is `.set-footer.update` in `index.css`.

Wiring: `serverVersion` keeps the version text and adds `update` when `isNewer(latest, version)`. Loading and errors
keep today's states with no update line. docs/design/web/README.md's About line gets the update line.

#### Copy (before → after)

- — → "Server update available: 1.1.0" (the newest release; the user chose this text, colon included)

### 6. Generated files

Build Coral.Api (writes openapi.json with `latest`), then `bun generate-client` (schema.d.ts) and
`python3 -I src/clients/Coral.Desktop/Api/generate-models.py` (Models.g.cs: CI checks it matches; Desktop code is
not changed).

## Files

- `VERSION`, `docs/versioning.md` (new), `docs/design/web/README.md`, `CLAUDE.md` (one line pointing to versioning.md)
- `.github/workflows/dotnet.yml`, `.github/scripts/check-api-version.sh` (new), `.github/oasdiff-levels.txt` (new)
- `.kiruna/areas.yml`
- `src/lib/Coral.Configuration/CoralVersion.cs` (new), `Models/ServerConfiguration.cs`
- `src/server/Coral.Api/Updates/IReleaseSource.cs`, `GitHubReleaseSource.cs`, `UpdateCheck.cs` (new)
- `src/server/Coral.Api/Workers/UpdateCheckWorker.cs` (new), `CoralServer.cs`, `Controllers/VersionController.cs`
- `src/lib/Coral.Dto/Models/ServerVersionDto.cs`, `src/server/Coral.Api/openapi.json`
- `src/clients/Coral.Web/src/api/schema.d.ts`, `src/lib/version.ts`, `src/pages/Settings.tsx`, `src/index.css`
- `src/clients/Coral.Desktop/Api/Models.g.cs` (generated only)
- Tests: `tests/lib/Coral.Api.Tests/VersionControllerTests.cs`, new `UpdateCheckTests.cs` and `CoralVersionTests.cs`,
  `tests/clients/Coral.Web.Tests/version.test.ts`, `src/clients/Coral.Web/e2e/mock-api.ts` and a new e2e spec

## Tests

- `CoralVersionTests`: parse ("1.2.3", "v1.2.3", "1.2.3-beta.1", junk → false), `IsNewerThan`, `Supports`
  (1.3 app on 1.3.0 / 1.5.2 server yes; on 1.2.9 or 2.0.0 no).
- `UpdateCheckTests` with a fake `IReleaseSource`: newer, same and older release (Latest is the release; the web
  decides "newer"), a failure (exception: logged, Latest becomes null, also after an earlier success), off in Development,
  off in a Debug build, off by the setting (the source is never called).
- `GitHubReleaseSource` with a fake `HttpMessageHandler`: parses `tag_name`, 404 → null, bad JSON → throws.
- `VersionControllerTests`: `latest` comes from `UpdateCheck`.
- Web unit test (`bun run test`): `isNewer`.
- e2e: `mock-api.ts` `serverVersion` gains `latest: null`; a new spec sets `latest: '1.1.0'` and expects
  "Server update available: 1.1.0" under About, and none for the same version. Phone and desktop.
- The CI script: run it locally against fake tags in a scratch clone (no change; addition with only a patch bump
  fails; addition with a minor bump passes; removed field with a minor bump fails; no tag passes).
- `dotnet test`, `bunx eslint .`, `bun run e2e`.

## Open questions (with what I'll do)

- Failure while a version is known: `latest` becomes null, as the task says. The other choice is to keep the last
  known version until the next check succeeds.
- WARN-level changes (maybe-breaking) need a major bump, as ERR. Strict, but safe for the compatibility promise.
- The update line shows to every user, admins and others. It could show to admins only.
- No link to the release notes. A later task could add the release's URL to the DTO.
- The check passes until a tag with openapi.json exists (first 1.0.0 release).
- Found while building: `ServerConfiguration` is the body of `PUT /api/Configuration`, and the schema filter marks
  every non-nullable property required. So a new settings section (here `updateCheck`) is a "new required request
  property", which oasdiff rates breaking. At runtime a missing section binds its default. This PR passes (no 1.x
  tag yet), but after 1.0.0 every new config section would need a major bump. A follow-up could mark config
  sections optional in the schema.
