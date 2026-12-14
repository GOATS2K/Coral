# 174: dotnet build must not rewrite openapi.json with unrelated changes

Fixes the gap `dotnet-build-rewrites-openapi-json`, and the note:

> `dotnet build` rewrites src/server/Coral.Api/openapi.json with unrelated changes (for example
> /api/Plugin/load). If your change doesn't touch the API, run `git checkout` on that file before you commit.

## Goal

On a clean checkout of main, `dotnet build` leaves `src/server/Coral.Api/openapi.json` unchanged. CI fails
if the committed file and the generated file differ, so the file can't go stale again.

## What we found

The build is not the problem. The committed file is wrong.

- Two builds in a row give byte-identical files: the swagger step is deterministic.
- On main the build changes the file in two places:
  1. `/api/Plugin/load` and `/api/Plugin/unload` move to before `/api/recommendations/excluded-tracks`.
     Commit 0299eba4 added the excluded-tracks paths by hand ("the swagger step can't run in this box")
     and put them in the wrong place. Swashbuckle orders paths by controller name, so `Plugin` comes
     before `RecommendationExclusions`.
  2. `AuthSettings` gets `allowHttpCookies` (required, boolean). Commit c4e34db1 added
     `Auth:AllowHttpCookies` to the server but did not update openapi.json.
- Both come from hand edits and skipped regenerations, from when the swagger step could not run in
  agent boxes. The csproj now gives the swagger CLI a scratch data folder in a container
  (`SwaggerDataEnv`), so the step runs in a box (checked: it does).
- `src/clients/Coral.Web/src/api/schema.d.ts` is stale the same way: it has no `allowHttpCookies`.

## Changes

1. `src/server/Coral.Api/openapi.json`: commit the file as `dotnet build` writes it (the two changes above).
2. `src/clients/Coral.Web/src/api/schema.d.ts`: regenerate with `bun generate-client` (adds
   `allowHttpCookies`). This needs `bun install` in Coral.Web, run in the build step, not now.
3. `.github/workflows/dotnet.yml`: after Build, a step that runs
   `git diff --exit-code -- src/server/Coral.Api/openapi.json` and, on failure, prints:
   "openapi.json is out of date: commit the file dotnet build wrote; don't edit it by hand".
4. `CLAUDE.md`, OpenAPI Integration: one line: openapi.json is build output; commit it as the build writes
   it and never edit it by hand (the swagger step works in agent boxes).

No server code changes.

## Files

- `src/server/Coral.Api/openapi.json`
- `src/clients/Coral.Web/src/api/schema.d.ts`
- `.github/workflows/dotnet.yml`
- `CLAUDE.md`

## Testing

- `dotnet build src/server/Coral.Api -p:SkipEssentiaBuild=true -p:SkipFrontendBuild=true` on the branch:
  `git status` shows no change to openapi.json. Build twice, still no change.
- `bun generate-client` then `git diff --exit-code src/api/schema.d.ts`: no change.
- `bunx eslint .` in Coral.Web (schema.d.ts change only adds a field).
- Test the CI guard locally: edit openapi.json, run the step's command, check it exits 1 with the
  message; revert.
- `dotnet test tests/lib/Coral.Api.Tests` still passes.

## Open questions

- The iOS generated client (`src/clients/Coral.iOS/Coral/API/Generated`) is also built from openapi.json and
  may lack `allowHttpCookies`. Regenerating it needs `swift run` (not in this box) and is outside this
  task's area. Assumed: leave it for an iOS task. The field is a settings flag the iOS app does not use.
- A CI check in the `web` job that fails when schema.d.ts differs from openapi.json is a separate guard
  outside this task (it is about `dotnet build` rewriting openapi.json). Default: not added; schema.d.ts
  is only regenerated once here.
- The `dotnet.yml` guard uses `git diff`, so it only catches drift in CI, not on a dev machine. Assumed
  that is enough; a test that generates the spec in-process would be heavier for the same result.
