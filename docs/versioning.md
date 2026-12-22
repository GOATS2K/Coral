# Versioning

Coral's version tells an app what it can expect from a server.

## Server, Web and Desktop

- The version is major.minor.patch. The `VERSION` file at the repo root sets it for the server, Coral.Web and
  Coral.Desktop (Directory.Build.props, vite.config.ts, create-release.yml).
- **Major** goes up on a breaking API change: an endpoint or field is removed or renamed, or its meaning changes.
- **Minor** goes up when the API gains something and nothing breaks.
- **Patch** is for server fixes.
- Web and Desktop always have the server's exact version.

## Apps that ship on their own (iOS)

- The version is major.minor.app-change, plus a build number in the platform's own build field.
- major.minor is the server version the app needs. Only the server raises them. An app never does on its own.
- app-change goes up for app-only features and fixes: 1.3.0, 1.3.1, 1.3.2.
- Apps show the build number after the version: "1.4.2 (37)".
- iOS works both out from git when it builds (`src/clients/Coral.iOS/scripts/build-info.sh`), so no pull request
  bumps them. app-change counts the first-parent commits since `VERSION` last changed that touch
  `src/clients/Coral.iOS`. The build number is the first-parent commit count. A shallow clone (CI) shows `VERSION`
  as it is, with no build number.
- A feature that needs new API ships on the server first. The app then moves to that major.minor.

## Compatibility

An app on X.Y works with a server on X.Z when Z >= Y. The server's patch and the app's app-change number never matter.

- The server answers its version at `GET /api/version` (`version`). Apps compare against it.
- `CoralVersion` (src/lib/Coral.Configuration/CoralVersion.cs) has the rule: `TryParse`, `IsNewerThan` and
  `Supports`. Coral.Web's `isNewer` is in src/clients/Coral.Web/src/lib/version.ts.

## The CI check

The `build` job in `.github/workflows/dotnet.yml` runs `.github/scripts/check-api-version.sh`. It compares
`src/server/Coral.Api/openapi.json` with the file at the newest release tag (`v1.2.3`), using
[oasdiff](https://github.com/oasdiff/oasdiff):
- A breaking change (oasdiff ERR or WARN) needs a higher major in `VERSION`.
- Any other API change (oasdiff INFO) needs a higher major or minor.
- Edits to summaries and descriptions are no API change.
- `.github/oasdiff-levels.txt` counts a removed optional response field as breaking.
- Pre-release tags (`v2.0.0-beta.1`) are skipped.
- With no release tag, or a tag without openapi.json, the check passes.

To run it locally: install oasdiff, then `.github/scripts/check-api-version.sh` (or `OASDIFF=<path>`). Its test:
`bash .github/scripts/check-api-version.test.sh`.

## Update check

Once a day the server reads the newest release of GOATS2K/Coral from GitHub and answers it as `latest` in
`GET /api/version` (null when unknown, when the check is off or after a failed check). It runs only in a Release build
outside the Development environment. Turn it off with `"UpdateCheck": { "Enabled": false }` in config.json or
`CORAL_UpdateCheck__Enabled=false`.

## Releasing

Change `VERSION` in a pull request and merge it. Then push the matching tag (`v1.1.0` for 1.1.0).
A tag with a suffix on the same version (`v1.1.0-beta.1`) is published as a GitHub pre-release. The apps never offer
a pre-release as an update.
