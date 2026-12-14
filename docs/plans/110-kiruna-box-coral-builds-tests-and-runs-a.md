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

1. **Configuration** (`src/lib/Coral.Configuration/Configuration.cs`): in Docker, `/config` stays the config
   folder whenever it exists, as today, even if `CORAL_Paths__Data` is set. Real installs always have it (the
   `Dockerfile` creates it and it's a volume), and config-plan.md shows compose files that set
   `CORAL_Paths__Data=/data` next to a `/config` volume. Those keep their config.json and JWT secret, so nobody is
   signed out. Only when there is no `/config` (the kiruna box) and `CORAL_Paths__Data` is set do config.json and
   data go in that folder, as they already do outside Docker. With neither, nothing changes. The rule becomes a
   small pure function, e.g. `ConfigurationDirectoryFor(dataOverride, runningInDocker, configVolumeExists,
   userConfigDir)`, so tests cover every case without a real `/.dockerenv`. I check whether `/config` exists, not
   whether it can be written: simple and predictable, and a read-only `/config` fails today anyway.
2. **Swagger**: move the tool manifest to the repo root, `.config/dotnet-tools.json` (the build's
   `dotnet tool restore` / `dotnet tool run` in `Coral.Api` walk up and find it), and set the Swashbuckle CLI's
   `"rollForward": true` there, so it runs on .NET 11 on every machine, not just the box. If that turns out not to
   work, fallback: `EnvironmentVariables="DOTNET_ROLL_FORWARD=Major"` on the Exec, or `ENV DOTNET_ROLL_FORWARD=Major`
   in the image.
   *Found while building:* once it starts, the swagger CLI loads the app, which reads its configuration and failed
   on `/config` too. The Exec gets `CORAL_Paths__Data=obj/.../swagger-data`, only in a container with no `/config`
   and no `CORAL_Paths__Data` (an MSBuild condition), so other machines build as before.
3. **Artwork tests**: `TestEnvironment.UseScratchDataFolder()` in Coral.TestProviders sets `CORAL_Paths__Data` to
   a new temp folder when it isn't set, and remembers whether the user had set it. Every test project that
   references Coral.TestProviders (Coral.Services.Tests, Coral.Dto.Tests, Coral.Encoders.Tests) calls it from a
   one-line `[ModuleInitializer]`, so it runs before any test reads `ApplicationConfiguration` (`DatabaseFixture`
   reads Thumbnails/ExtractedArtwork too). Tests never touch `/data` or a developer's real Coral folder.
   `TranscoderServiceTests` stays opt-in: its skip check uses whether the user set the variable.
   *Found while building:* with the scratch folder, 8 of the 9 failing tests pass. The 9th,
   `ScanLibrary_FileRenamedOnlyInCase_KeepsItsTrack_UnderTheNewSpelling`, then failed for another reason: the box's
   `/job` is a Mac folder shared over virtiofs, which refuses case-only renames (`mv` says "same file"). That test
   now makes its library in the temp folder, which can do case-only renames on every system.
   #110 owns the `TestEnvironment` helper. Task #107 adds `tests/lib/Coral.Api.Tests` (references Coral.TestProviders):
   whichever PR lands second adds the same one-line initializer there. If #107 is on main when I build, I add it.
4. **EF**: dotnet-ef 11.0.0 in the root manifest (same major as EF Core). `.kiruna/setup-server.sh` runs
   `dotnet tool restore` at the root. `CoralDbContextFactory` keeps `ApplicationConfiguration.SqliteDbPath`, so on a
   developer machine `dotnet ef database update` still hits the configured Coral database, and with fix 1 a set
   `CORAL_Paths__Data` is honoured. One fallback: when there is no usable config location (Docker without `/config`
   and no `CORAL_Paths__Data`, i.e. the kiruna box), the factory uses a scratch file in the temp folder
   (`<tmp>/coral-design-time/coral.db`) instead of calling `GetConfiguration()`, which would fail on `/config`.
   Coral.Configuration exposes that check (e.g. `ApplicationConfiguration.HasConfigurationLocation`) so the rule
   lives in one place. `migrations add/remove` never open the file, so they work there with no env var.
   The exact command from the task (`--project src/lib/Coral.Database`, no `--startup-project`) must
   work: Coral.Database already references EF Core Design. If EF refuses a class library as startup project, I add
   what it needs to Coral.Database's csproj, so the command still works as written.
5. **python3**: add `python3` to the apt line in `.kiruna/Dockerfile.agent`, if it adds 30 MB or less (Debian's
   python3 + stdlib is about 25-30 MB installed). I check the installed size from the package metadata. If it's
   bigger, I leave it out and say so in the PR.
   *Measured:* from the Ubuntu 26.04 package index, python3 and the packages the image doesn't already have come to
   27.8 MB installed. The same RUN drops the `__pycache__` folders the install writes, so it stays at that.
6. **Vite** (`src/clients/Coral.Web/vite.config.ts`): `server.allowedHosts: ['kiruna-render', hostname()]` when
   `process.env.KIRUNA === '1'`, else Vite's default.
   *Found while testing:* the renderer reaches the box by the box's own host name (e.g. `kiruna-satellite-run-1200`,
   different for each box), so `kiruna-render` alone still showed "Blocked request". `os.hostname()` covers it.
7. **CLAUDE.md**: only the parts that change. The tool manifest is now at the root, `dotnet ef` comes from
   `dotnet tool restore`, and a scratch server is `CORAL_Paths__Data=<dir> dotnet run ... --urls http://127.0.0.1:<port>`.

## Files

- `src/lib/Coral.Configuration/Configuration.cs` (maybe `Models/PathSettings.cs`)
- `.config/dotnet-tools.json` (new; moved from `src/server/Coral.Api/.config/dotnet-tools.json`)
- `src/lib/Coral.Database/CoralDbContextFactory.cs` (and its csproj, only if EF needs it)
- `tests/lib/Coral.TestProviders/` (TestEnvironment), a module initializer in each test project that uses it,
  configuration tests and the transcoder skip check in `tests/lib/Coral.Services.Tests/`
- `.kiruna/Dockerfile.agent`, `.kiruna/setup-server.sh`
- `src/clients/Coral.Web/vite.config.ts`
- `src/server/Coral.Api/Coral.Api.csproj` (scratch data folder for the swagger step)
- `tests/lib/Coral.Services.Tests/IndexerServiceTests.cs` (case-only rename test in the temp folder)
- `CLAUDE.md`

## Testing (in the box)

- Unit tests for the configuration rule: Docker, `/config` exists, no env var: `/config` + `/data`, as today.
  Docker, `/config` exists, `CORAL_Paths__Data` set: config.json stays in `/config`, data in that folder (no copy,
  same JWT secret). Docker, no `/config`, env var set: its folder for both. Outside Docker: unchanged.
- `dotnet build`: openapi.json regenerated, `git diff` empty.
- `dotnet test` on every test project under `tests/lib` (and `tests/clients` if it runs here): all pass, including
  `ReadDirectory_NeptuneDiscovery_IndexesEmbeddedArtwork` and the other artwork tests.
- Scratch server: `CORAL_Paths__Data=$(mktemp -d) dotnet run --project src/server/Coral.Api --urls
  http://127.0.0.1:<free port>`, then `curl /health`. No file is written under `/config` or `/data`.
- The exact command, with no env var set: `dotnet ef migrations add Scratch110 --project src/lib/Coral.Database`,
  then `dotnet ef migrations remove --project src/lib/Coral.Database`, then a clean `git status`. Nothing written
  under `/config`, `/data` or the user's Coral folder.
- Unit tests for the design-time factory: with the env var, its `coral.db`; Docker without `/config` and no env var,
  the temp folder; otherwise `ApplicationConfiguration.SqliteDbPath`, as today.
- Vite: `KIRUNA=1 bun dev` against the scratch server, then a `kiruna-render` screenshot that isn't "Blocked request".
- Image (python3) is checked by `agent-image.yml` in CI on the PR. Boxes have no docker.

## Open questions

- Is moving the tool manifest to the repo root OK? Needed so `dotnet ef` works from the root as the task asks.
- Swashbuckle CLI roll-forward vs. upgrading Swashbuckle to a release built for a newer .NET: I keep 9.0.4 and roll
  forward (smallest change).
