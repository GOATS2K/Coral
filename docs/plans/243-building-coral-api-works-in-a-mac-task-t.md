# 243: Building Coral.Api works in a Mac task: the swagger step gets a scratch data folder there too

Fixes the gap `host-swagger-gen-no-data-dir`, and the note from #237:

> On the Mac host (no /.dockerenv), building Coral.Api for the iOS UI tests needs -p:SkipSwaggerGen=true: the
> swagger step fails with "SQLite error 14: unable to open database file". Only do this when the task does not
> change the API.

## Goal

`dotnet build src/server/Coral.Api` runs the swagger step on any machine (agent box, Mac host task, dev machine,
CI) without touching the user's real Coral config or data. No task needs `-p:SkipSwaggerGen=true` to build.

## What we found

- `SwaggerDocumentGeneration` in `src/server/Coral.Api/Coral.Api.csproj` runs `dotnet tool run swagger tofile`.
  The swagger CLI loads the app, so `CoralServer.Build` runs: `ApplicationConfiguration.GetConfiguration()`
  creates or reads `config.json`, and `EnsureDirectoriesAreCreated()` creates the data folders.
- The csproj gives the CLI a scratch data folder (`CORAL_Paths__Data=obj/.../swagger-data`) only when
  `Exists('/.dockerenv') And !Exists('/config')` (added in #110 for agent boxes).
- On a Mac there is no `/.dockerenv`, so the CLI uses the shared config (`~/.config/Coral/config.json`) and the
  default data folder (`~/Library/Application Support/Coral`). In a Mac task the host sandbox does not let the
  build write there, so SQLite can't open `coral.db` (error 14). On a normal dev Mac it works, but the build
  reads and writes the developer's real Coral install, which it should not do either.

## Changes

1. `src/server/Coral.Api/Coral.Api.csproj`: the swagger Exec always gets
   `CORAL_Paths__Data=$(ProjectDir)$(IntermediateOutputPath)swagger-data`. The condition on `/.dockerenv`,
   `/config` and an existing `CORAL_Paths__Data` goes away. The comment says why: the CLI loads the app, which
   must never use the real install's config or data. The folder is under `obj/`, so it is ignored by git and
   removed by `dotnet clean`.
2. `src/clients/Coral.iOS/scripts/ci-server.sh`: the comment's example build drops `-p:SkipSwaggerGen=true` and
   says CI adds the flag only to build faster.
3. `CLAUDE.md`, "Notes from tasks": the swagger note says the step gets a scratch data folder on every machine
   (box and Mac host), so no task builds with `SkipSwaggerGen`.

No C# code changes. CI stays as it is: `ios.yml` and `create-release.yml` keep `SkipSwaggerGen`. The GitHub macOS
runner has a writable home folder, so its build would pass without the fix and prove nothing.

Two builds at the same time in one checkout share the scratch folder under `obj/`. That is fine: they share
`obj/` anyway.

## Files

- `src/server/Coral.Api/Coral.Api.csproj`
- `src/clients/Coral.iOS/scripts/ci-server.sh` (comment)
- `CLAUDE.md`
- `src/clients/Coral.iOS/CoralUITests/CoralUITests.swift` (CI fix, see below)

## CI fix on this PR

The iOS `ui-smoke` job failed on this PR in `testDownloadAlbum`. The job builds with `SkipSwaggerGen`, so this
change can't cause it. The test's Back tap found an off-screen copy of the button (hit point {-1,-1}) and did
nothing. The test now taps Back through `tapButton`, which waits for a copy it can tap. A `byLabel` option matches
the system Back button, whose identifier is `chevron.left`.

## Testing

- In the box: `dotnet build src/server/Coral.Api -p:SkipEssentiaBuild=true -p:SkipFrontendBuild=true`.
  It passes, `git status` shows no change to `openapi.json`, and
  `obj/Debug/net11.0/swagger-data/config.json` exists with `Paths.Data` pointing at that folder.
- The box has `/.dockerenv`, so it can't fake a Mac. Instead: build with `CORAL_Paths__Data=/tmp/other` set in
  the shell (HOME left alone), then check nothing was written to `/tmp/other` or `/config`. That shows the
  Exec's own folder wins, with no condition left that depends on the machine.
- `dotnet test tests/lib/Coral.Api.Tests` still passes.
- The Mac case can't be checked in this box, and GitHub's macOS runner does not have the sandbox. The proof is the
  next Mac host task (for example the next iOS task): it builds Coral.Api without `SkipSwaggerGen` and the
  swagger step passes. The PR names `host-swagger-gen-no-data-dir` (note 164, from #237) as fixed and says the
  Mac case is not checked yet.

## Open questions

- If `~/.config/Coral/config.json` exists, `EnsureConfigurationCreated` copies it into the scratch folder (it
  only reads it). Assumed fine: reading is allowed in the Mac sandbox, and `File.Exists` is false where it is not.
  The copy does not change the OpenAPI output.
- Assumed the scratch folder overrides a `CORAL_Paths__Data` already set in the shell. A build should never write
  into a running server's data folder.
