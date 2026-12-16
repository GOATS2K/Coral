# 305: Settings shows the server's and the app's version (About)

## Goal

Settings answers "Which version do I run, and is it the newest I merged?" for Coral.Web and Coral.Desktop. It shows
the app's and the server's version, each with its short commit and date, as text the user can select and copy.

Today the number alone can't answer it: Coral.Api says 0.2.0 whatever the commit, Coral.Web's `package.json` says
0.0.0, and Coral.Desktop sets no version. Coral.iOS, update checks and release notes are not in this task.

## Design (approved: About group)

The user approved the About group. The footer layout is dropped, on web and desktop.

After the App group and before Sign out: the header "About", then a card with two 52px rows, "App" and "Server".
The labels are 15/600 with no icons, as the Account page's Username / Role card. The value is 15px secondary,
tabular, at the right: `0.2.0 · 4e4eeea · 16 Dec 2026`. The UI is on this branch with fake values (web:
`?server=offline|old` and `?app=nocommit` pick a state); wiring replaces them.

Details:
- The version text can be selected and copied (web: `user-select: text`; desktop: `SelectableTextBlock`). No copy
  button and no toast.
- The app and the server can be at different commits. Both show, side by side, with no warning: a web app from a
  dev server or a desktop app is often at another commit than the server, and that's normal.
- Desktop shows the server it is connected to in the Account row already (`host · role`), so the Server row needs
  no host. With the server Coral.Desktop runs itself (later), the same call reads that server.
- Narrow web (<768): the same card in the 16px-padded column. The longest value (`0.2.0 · 39acfc7 · 15 Dec 2026`)
  fits on one line at 390.

States:
| State | Server value |
|---|---|
| Loading | empty (the row keeps its height) |
| Server can't be reached | Offline |
| Older server, no version endpoint (404) | Older version |
| Any other error | Unknown |
| Server built without git | `0.2.0` |
| App built without git | App value `0.2.0` |

The date is always "d MMM yyyy" with an English short month ("16 Dec 2026", "3 Sep 2026"), the same on web and desktop.

### Copy (before → after)

- — → "About" (group header)
- — → "App" (row label)
- — → "Server" (row label)
- — → "0.2.0 · 4e4eeea · 16 Dec 2026" (value: version · short commit · date)
- — → "Offline"
- — → "Older version"
- — → "Unknown"

The README's Settings section gets the About group and these states.

## What changes

### One version number

- New `VERSION` file at the repo root, one line: `0.2.0`.
- New root `Directory.Build.props` sets `<Version>` from it for every .NET project
  (`$([System.IO.File]::ReadAllText(...).Trim())`). `<Version>0.2.0</Version>` leaves `Coral.Api.csproj`.
- `vite.config.ts` reads the same file. `package.json`'s `0.0.0` stays (it's private and unused).
- `vite.config.ts` finds it at `../../../VERSION` (from `src/clients/Coral.Web`), and `vite build` fails with a
  clear error when the file is missing, so an image can't ship without a version.
- The Dockerfile's frontend stage keeps the repo's layout, so the same relative path works in the image:
  `WORKDIR /src/src/clients/Coral.Web`, `COPY VERSION /src/VERSION`, then Coral.Web's files as today. The backend
  stage's `COPY --from=frontend-build` reads `/src/src/clients/Coral.Web/dist/`. The backend stage already copies
  the whole repo to `/src`, so `VERSION` and `Directory.Build.props` land at `/src` there.
- **Releases** (`.github/workflows/create-release.yml`): `VERSION` wins. The publish step drops its
  `-p:Version`, `-p:FileVersion` and `-p:AssemblyFileVersion` overrides, so the server and the web app it bundles
  read the same file. A new step before publish fails the release with a clear error when the tag without its `v`
  (for example `0.3.0` from `v0.3.0`) differs from `VERSION`. To release, change `VERSION` in a pull request, merge
  it, then push the matching tag. The release is a git checkout, so its commit and date come from git as in any
  `dotnet publish`.

### Commit and date at build time

The date is the commit's date (`git log -1 --format=%cI`). Assumption: the user's "build date" is meant as "how new
is this build". The commit date answers that, is the same for every build of one commit, and exists on Vite's dev
server, which builds nothing. See open questions.

- **.NET (`dotnet build`, `dotnet publish`, Coral.Api and Coral.Desktop):** a root `Directory.Build.targets`
  whose target runs only for Coral.Api and Coral.Desktop. No `build/` folder: `.dockerignore` drops `**/build`.
  - Commit: the SDK already puts the commit into `AssemblyInformationalVersion` (`0.2.0+<sha>`, Source Link reads
    `.git`). A `-p:SourceRevisionId=<sha>` overrides it.
  - Date: a target before `GetAssemblyAttributes` runs `git log -1 --format=%cI` (`ContinueOnError`, exit code
    ignored) unless `CoralCommitDate` is given, and adds `[AssemblyMetadata("CoralCommitDate", ...)]`.
  - No git and no properties: the version alone. The build never fails on git.
- **Reading it:** `BuildInfo` (version, commit?, date?) in `src/lib/Coral.Configuration/BuildInfo.cs`, made from an
  assembly's informational version and metadata, with a `Parse` that tests can call. Coral.Desktop doesn't reference
  the server libraries, so it links that one file (`<Compile Include="..." Link="..."/>`).
- **Server image trigger:** `server-image.yml` builds only on pushes to its listed paths. Add `VERSION`,
  `Directory.Build.props` and `Directory.Build.targets`, so a commit that only changes the version builds a new image.
- **Server image** (`.github/workflows/server-image.yml`, `Dockerfile`; `.git` is in `.dockerignore`): the workflow
  computes the date with `git log -1 --format=%cI` after checkout and passes `CORAL_COMMIT=${{ github.sha }}` and
  `CORAL_COMMIT_DATE` as build args. The Dockerfile declares the two `ARG`s just before `bun run build` and just
  before `dotnet publish` (so the restore and test layers stay cached), sets them as env for Vite, and passes
  `-p:SourceRevisionId=$CORAL_COMMIT -p:CoralCommitDate=$CORAL_COMMIT_DATE` to publish. A local `docker build`
  without the args shows the version alone.
- **`vite build`:** a small Vite plugin in `vite.config.ts` reads `VERSION`, then `CORAL_COMMIT` /
  `CORAL_COMMIT_DATE` from the env, else git (`git rev-parse HEAD`, `git log -1 --format=%cI`, errors ignored), and
  defines `__CORAL_BUILD__` (`{ version, commit?, date? }`).
- **Vite's dev server:** the same plugin adds a middleware `GET /__coral/build` that reads `VERSION` and runs git on
  every request, in
  Coral.Web's folder (works in a git worktree). In dev the Settings page fetches it, so a script that checks out a
  new commit while the dev server runs shows the new commit the next time Settings opens. `__CORAL_BUILD__` is only
  the fallback when the fetch fails.

### The server's version over the API

- `ServerVersionDto { string Version; string? Commit; DateTimeOffset? Date }` in Coral.Dto. Commit is the full sha;
  the clients show the first 7 characters.
- `VersionController`: `GET /api/version`, `[Authorize]` (signed-in users only, 401 with `ApiError` otherwise),
  operation id `ServerVersion`. It answers from `BuildInfo` of Coral.Api's assembly (registered as a singleton, so
  tests can give their own).
- Rebuild writes `openapi.json`; `bun generate-client` writes `src/api/schema.d.ts`. Coral.Desktop's `Models.g.cs`
  gets the `ServerVersionDto` record exactly as `generate-models.py` writes it. A full run of the script also adds
  types that `ArtistNames.cs` and `RemoteModels.cs` already define by hand, and the build fails, so only this record
  goes in.

### Coral.Web

- `src/lib/version.ts` (no Jotai or DOM imports, so the bun unit tests can import it): `versionText(v)` and the date
  format.
- `Settings.tsx`: the About group (on this branch). App from `/__coral/build` in dev, else `__CORAL_BUILD__`. Server from
  `GET /api/version` (404 → "Older version", network error → "Offline", other → "Unknown"). The preview's URL
  switches and fake values go.
- `index.css`: the About styles already on this branch.
- #298 (PR #187) adds `useServer` and changes `Settings.tsx` and the loading hooks. When it is on main, merge main and
  load `GET /api/version` with `useServer`. It was not on main when this was built (main at fbb91a51), so the Server
  row uses `useLoad` until then.

### Coral.Desktop

- `ICoralApi.ServerVersion()` in `CoralApi.cs` (`GET api/version`).
- `SettingsPageViewModel`: `AppVersion` from `BuildInfo` of its own assembly, `ServerVersion` loaded with the rest
  of the page, failures mapped as on the web (`CoralApiException.Unreachable` → "Offline", 404 → "Older version").
  A failure here doesn't fail the page. The fake values go.
- `SettingsView.axaml` / `Styles.axaml`: the About group already on this branch.

## Files

- New: `VERSION`, `Directory.Build.props`, `Directory.Build.targets`,
  `src/lib/Coral.Configuration/BuildInfo.cs`, `src/lib/Coral.Dto/Models/ServerVersionDto.cs`,
  `src/server/Coral.Api/Controllers/VersionController.cs`, `src/clients/Coral.Web/src/lib/version.ts`.
- New tests: `tests/lib/Coral.Api.Tests/VersionControllerTests.cs`, `src/clients/Coral.Web/e2e/settings.spec.ts`,
  `tests/clients/Coral.Web.Tests/version.test.ts`, `tests/clients/Coral.Desktop.Tests/SettingsVersionTests.cs`,
  `tests/clients/Coral.Desktop.Tests/SettingsAboutViewTests.cs` (the real view, light, dark and an older server)
  (and `Fakes.cs`: `Make.Api()` answers `ServerVersion()`).
- Changed: `src/server/Coral.Api/Coral.Api.csproj`, `src/server/Coral.Api/CoralServer.cs` (register `BuildInfo`),
  `src/server/Coral.Api/openapi.json` (generated), `Dockerfile`, `.github/workflows/server-image.yml`,
  `.github/workflows/create-release.yml`,
  `src/clients/Coral.Web/vite.config.ts`, `src/clients/Coral.Web/src/env.d.ts`,
  `src/clients/Coral.Web/src/api/schema.d.ts` (generated), `src/clients/Coral.Web/src/pages/Settings.tsx`,
  `src/clients/Coral.Web/src/index.css`, `src/clients/Coral.Web/e2e/mock-api.ts`,
  `src/clients/Coral.Desktop/Coral.Desktop.csproj`, `src/clients/Coral.Desktop/Api/CoralApi.cs`,
  `src/clients/Coral.Desktop/Api/Models.g.cs` (generated), `src/clients/Coral.Desktop/ViewModels/Settings.cs`,
  `src/clients/Coral.Desktop/Views/SettingsView.axaml`, `src/clients/Coral.Desktop/Views/Styles.axaml`,
  `docs/design/web/README.md` (Settings).

## Tests

No sleeps: assertions that retry (Playwright) and awaited loads (xUnit).

- **Coral.Api.Tests:** `BuildInfo.Parse("0.2.0+<sha>", "<date>")` gives version, commit and date; `Parse("0.2.0",
  null)` gives the version alone. `VersionController` returns the DTO with a commit and without one. The
  controller has `[Authorize]`.
- **Coral.Web e2e** (`e2e/settings.spec.ts`, mocked, phone and desktop): `/api/version` with a commit shows
  `0.2.0 · 39acfc7 · 15 Dec 2026` on the Server row; without a commit shows `0.2.0`; a 404 shows "Older version". The
  App row shows the version from `VERSION`.
- **Coral.Web unit test** (`tests/clients/Coral.Web.Tests`): `versionText` with and without commit and date, and
  the month names.
- **Coral.Desktop.Tests:** `SettingsPageViewModel` with a stubbed `ServerVersion()`: with a commit, without one,
  404 → "Older version", unreachable → "Offline", and the rest of the page still loads. `AppVersion` matches the
  assembly's `BuildInfo`.
- By hand: `dotnet build` in a checkout and in a copy without `.git` (version alone); `vite build` with and without
  the env; the dev server, then `git checkout` another commit and reopen Settings; the real API on a scratch server.

## Open questions

Both were answered with the default when the plan was approved:
1. **Date:** the commit's date.
2. **Uncommitted changes:** no mark after the commit.
