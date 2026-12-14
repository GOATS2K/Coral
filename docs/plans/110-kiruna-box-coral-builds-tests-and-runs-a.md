# 110: kiruna box: Coral builds, tests and runs a scratch server without workarounds

## Goal

In Coral's kiruna box (`.kiruna/Dockerfile.agent`), `dotnet build` writes openapi.json, every test project passes,
a scratch Coral.Api starts with its own data folder, `dotnet ef migrations add/remove` works, python3 is there and
kiruna's renderer can screenshot the Vite dev server. No local patches, `unshare`, hand-edited openapi.json or
`__VITE_ADDITIONAL_SERVER_ALLOWED_HOSTS`. Existing Docker installs behave exactly as today.

## Causes found

1. **/config and /data.** The box has `/.dockerenv`. `ApplicationConfiguration.DataDirectoryOverride`
   (`src/lib/Coral.Configuration/Configuration.cs`) is `!RunningInDocker && CORAL_Paths__Data`, so in Docker the
   config dir is always `/config`, which uid 1000 can't create. `GetConfiguration()` throws before the env var is
   ever read. `PathSettings.GetDefaultDataDirectory()` gives `/data` for a new config.json.
2. **Swagger.** `SwaggerDocumentGeneration` in `Coral.Api.csproj` runs `dotnet tool run swagger`
   (Swashbuckle.AspNetCore.Cli 9.0.4, net9) with `"rollForward": false` in
   `src/server/Coral.Api/.config/dotnet-tools.json`. The box only has the .NET 11 runtime, so it can't start.
3. **Artwork tests.** `ArtworkService` writes to `ApplicationConfiguration.ExtractedArtwork` and `Thumbnails`.
   In the box those resolve under `/config` / `/data` (cause 1), so the 8-9 artwork tests in
   `IndexerServiceTests` fail. Not a codec or native lib. (Packages aren't installed in this planning step, so I
   confirm this when I run the tests.)
4. **EF.** The only tool manifest is in `src/server/Coral.Api/.config`, so `dotnet ef` from the repo root finds
   nothing; it also pins dotnet-ef 9.0.8 while EF Core is 11.0.0. `CoralDbContextFactory` uses
   `ApplicationConfiguration.SqliteDbPath`, which hits cause 1.
5. **python3** is not in the apt line.
6. **Vite** `server.allowedHosts` doesn't include the renderer's host.

## Changes

1. **Configuration** (`src/lib/Coral.Configuration/Configuration.cs`): drop the `!RunningInDocker` from
   `DataDirectoryOverride`. A set `CORAL_Paths__Data` then wins everywhere: config.json goes in that folder (as it
   already does outside Docker) and data too. With no env var, Docker still uses `/config` + `/data` and nothing
   else changes. The production `Dockerfile` and `docker-compose.yml` don't set `CORAL_Paths__Data` (checked), so
   existing installs are untouched. I pull the decision into a small pure function
   (`ConfigurationDirectoryFor(override, runningInDocker, userConfigDir)` or similar) so tests can cover both cases
   without a real `/.dockerenv`.
2. **Swagger**: move the tool manifest to the repo root, `.config/dotnet-tools.json` (the build's
   `dotnet tool restore` / `dotnet tool run` in `Coral.Api` walk up and find it), and set the Swashbuckle CLI's
   `"rollForward": true` there, so it runs on .NET 11 on every machine, not just the box. If that turns out not to
   work, fallback: `EnvironmentVariables="DOTNET_ROLL_FORWARD=Major"` on the Exec, or `ENV DOTNET_ROLL_FORWARD=Major`
   in the image.
3. **Artwork tests**: a `[ModuleInitializer]` in Coral.Services.Tests sets `CORAL_Paths__Data` to a fresh temp
   folder when it isn't set, so tests never touch `/data` or a developer's real Coral folder.
   `TranscoderServiceTests` stays opt-in: its skip check uses the value from before the initializer.
4. **EF**: dotnet-ef 11.0.0 in the root manifest (same major as EF Core). `.kiruna/setup-server.sh` runs
   `dotnet tool restore` at the root. `CoralDbContextFactory` reads its path through `ApplicationConfiguration`, so
   with change 1 it uses `$CORAL_Paths__Data/coral.db`. `migrations add/remove` never opens the file anyway.
5. **python3**: add `python3` to the apt line in `.kiruna/Dockerfile.agent`, if it adds 30 MB or less (Debian's
   python3 + stdlib is about 25-30 MB installed). I check the installed size from the package metadata. If it's
   bigger, I leave it out and say so in the PR.
6. **Vite** (`src/clients/Coral.Web/vite.config.ts`): `server.allowedHosts: ['kiruna-render']` when
   `process.env.KIRUNA === '1'`, else Vite's default.
7. **CLAUDE.md**: only the parts that change. The tool manifest is now at the root, `dotnet ef` comes from
   `dotnet tool restore`, and a scratch server is `CORAL_Paths__Data=<dir> dotnet run ... --urls http://127.0.0.1:<port>`.

## Files

- `src/lib/Coral.Configuration/Configuration.cs` (maybe `Models/PathSettings.cs`)
- `.config/dotnet-tools.json` (new; moved from `src/server/Coral.Api/.config/dotnet-tools.json`)
- `src/server/Coral.Api/Coral.Api.csproj` (only if the Exec needs the env var)
- `src/lib/Coral.Database/CoralDbContextFactory.cs` (only if change 1 isn't enough)
- `tests/lib/Coral.Services.Tests/` (module initializer, configuration tests, transcoder skip check)
- `.kiruna/Dockerfile.agent`, `.kiruna/setup-server.sh`
- `src/clients/Coral.Web/vite.config.ts`
- `CLAUDE.md`

## Testing (in the box)

- Unit tests for the configuration rule: in Docker without the env var: `/config` and `/data`, as today. In Docker
  with it: its folder for both. Outside Docker: unchanged.
- `dotnet build`: openapi.json regenerated, `git diff` empty.
- `dotnet test` on every test project under `tests/lib` (and `tests/clients` if it runs here): all pass, including
  `ReadDirectory_NeptuneDiscovery_IndexesEmbeddedArtwork` and the other artwork tests.
- Scratch server: `CORAL_Paths__Data=$(mktemp -d) dotnet run --project src/server/Coral.Api --urls
  http://127.0.0.1:<free port>`, then `curl /health`. No file is written under `/config` or `/data`.
- `dotnet ef migrations add Scratch110 --project src/lib/Coral.Database --startup-project src/server/Coral.Api`,
  then `dotnet ef migrations remove`, then a clean `git status`.
- Vite: `KIRUNA=1 bun dev` against the scratch server, then a `kiruna-render` screenshot that isn't "Blocked request".
- Image (python3) is checked by `agent-image.yml` in CI on the PR. Boxes have no docker.

## Open questions

- With no env var, the box still sends `GetConfiguration()` to `/config`, so `dotnet ef` needs `CORAL_Paths__Data`
  set. My plan documents that instead of setting `ENV CORAL_Paths__Data` in the image (a shared folder for every box
  process would mask the "own folder" rule). Say if you want the image ENV instead.
- Is moving the tool manifest to the repo root OK? Needed so `dotnet ef` works from the root as the task asks.
- Swashbuckle CLI roll-forward vs. upgrading Swashbuckle to a release built for a newer .NET: I keep 9.0.4 and roll
  forward (smallest change).
