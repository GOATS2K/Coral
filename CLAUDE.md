# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project Overview

Coral is a self-hosted music streaming platform with:
- **Coral.Web**: React + Vite web client (see `src/clients/Coral.Web`)
- **Coral.iOS**: native SwiftUI iOS app (see `src/clients/Coral.iOS`)
- **Coral.Api**: C# ASP.NET Core backend API
- **Coral.Desktop**: Avalonia desktop app (see `src/clients/Coral.Desktop`). It connects to a Coral server over HTTP, or ("Use this computer") runs the server inside the app with `CoralHost.StartEmbedded` (src/server/Coral.Api/CoralHost.cs), with no network port (`Services/ThisComputer.cs`). When a standalone server already has the data folder, Desktop uses it with local sign-in

### Repository layout
- `src/server`: Coral.Api
- `src/lib`: Coral.Dto, Coral.Services, Coral.Inference, Coral.Database, Coral.Database.Models, Coral.Configuration, Coral.Encoders, Coral.Events, Coral.BulkExtensions
- `src/plugins`: Coral.PluginBase, Coral.PluginHost
- `src/clients`: Coral.Web, Coral.iOS, Coral.Desktop
- `src/tools`: Coral.Cli, libmpv-build
- `tests`: mirrors `src` (`tests/lib`, `tests/clients`); `tests/Content` holds the shared test media
- `docs`: `design` and `plans`

The backend uses SQLite for transactional data and DuckDB for vector embeddings and recommendations. Audio feature extraction for ML-based recommendations runs in the server, in C# with ONNX Runtime (`src/lib/Coral.Inference`). It uses an NVIDIA GPU (after a download the user agrees to) or Apple's CoreML when one works, else the CPU.

## Build & Development

### Backend (.NET)
```bash
# Restore dependencies, and the tools in .config/dotnet-tools.json (the swagger CLI the build uses, dotnet-ef)
dotnet restore
dotnet tool restore

# Build the solution
dotnet build

# Run the API server (starts on configured port, typically https://localhost:7214)
dotnet run --project src/server/Coral.Api

# The branch's API on a copy of the test library (coral-lib: real albums, covers, embeddings, key, BPM, mood).
# Agents use it for every screenshot or check of the branch's API. It prints the URL, a token and the stop command.
.kiruna/scratch-api.sh

# A scratch server with an empty data folder (first-run and empty-library states only; never 5031).
# --no-launch-profile: the launch profile also binds 5031 and starts `bun run dev` (SpaProxy), which blocks your own Vite.
ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://127.0.0.1:<free port> CORAL_Paths__Data=$(mktemp -d) dotnet run --project src/server/Coral.Api --no-launch-profile

# The API automatically runs database migrations on startup
```

### Web client (Coral.Web)
```bash
cd src/clients/Coral.Web

# Install dependencies
bun install

# Development server (Vite); proxies /api and /hubs to the API on 5031 and logs the target.
# CORAL_API points it at another server (agents: the URL .kiruna/scratch-api.sh prints, never 5031)
# With KIRUNA=1 (a kiruna box) it also accepts requests from the renderer (kiruna-render or the box's host name)
bun dev

# Generate API types from backend OpenAPI spec (src/api/schema.d.ts)
bun generate-client

# Lint
bunx eslint .
```

## Testing

```bash
# Run all tests
dotnet test

# Run tests with detailed output
dotnet test --verbosity normal

# Run specific test project
dotnet test tests/lib/Coral.Services.Tests
dotnet test tests/lib/Coral.Encoders.Tests
dotnet test tests/lib/Coral.Dto.Tests

# Desktop's API client, covers, playback hub and player against a real built-in server, and a standalone server on
# the same data folder (about 30 s). Its own process and data folder, never 5031.
dotnet test tests/clients/Coral.Desktop.EmbeddedTests

# The built-in server (CoralHost.StartEmbedded) and the standalone server on one data folder (about 40 s).
# It runs the real Coral.Api and Coral.Api.EmbeddedTests.Runner as child processes, on free ports of 127.0.0.1.
dotnet test tests/lib/Coral.Api.EmbeddedTests
```

One Coral process per data folder: the holder keeps `coral.lock` open and writes `coral.server.json` (its kind, pid,
instance id and addresses). A second server on the folder stops with `DataFolderInUseException`; the standalone
server prints a line and exits with code 1. Coral's configuration is process-wide, so a test process opens one data
folder; tests that need another folder start a child process.

Tests use xUnit with NSubstitute for mocking. The test projects include a Coral.TestProviders project for shared test utilities. Tests use in-memory SQLite for fast integration testing.

### No known test failures

The user's rule: there are no "known test failures". Every failing test gets fixed or removed.
- It counts on every system (Windows, macOS, Linux), and also when the test fails only now and then. CI runs the .NET tests on Linux only, so a green check doesn't show the others.
- "It also fails on main" is a reason to fix it, never an explanation to leave in a pull request.
- Ask first if the test is worth having (see below). If it isn't, remove it and say why in the pull request.
- Find the cause, then fix the code, the test, or the setup it needs. Don't skip the test, retry it or give it longer waits to make it pass.
- When the fix doesn't belong in your pull request, open its own right away and link it.

### Fewer tests, not more

The user's rule: rather remove tests, and be careful about what is tested, than add tests for rare edge cases.
- A test is worth having when a user would notice, or lose music or data, if what it checks broke.
- A bug fix gets one test, of what the user saw. Not one for each variant or timing.
- When a test fails now and then, first look for faster tests that cover the same thing. If there are any, remove the flaky test instead of fixing it, and say in the pull request what is no longer tested.
- Don't test what only a developer sees: exact log lines, constants, private steps. Pictures for a design review are made on request and don't run in CI.

### Browser tests and looking at pages (Playwright)

In Coral, agents use Playwright in place of kiruna-browse. kiruna-render stays for quick screenshots. Coral's agent image has Playwright's headless shell and Firefox, `playwright-cli` and Node. Its CLI config (`$PLAYWRIGHT_MCP_CONFIG`) opens the headless shell, and audio plays without a click.

Look at a page: start `bun dev` (it uses the coral service, or set `CORAL_API` to the URL `.kiruna/scratch-api.sh` prints), then:
```bash
playwright-cli open http://localhost:5173/albums   # prints the page; files go to .playwright-cli/
playwright-cli resize 1280 800                      # desktop size; the default is 1280x720
playwright-cli snapshot                             # the page as a tree with refs (e12, e83, ...)
playwright-cli click e83                            # click a ref from the snapshot
playwright-cli eval "document.title"
playwright-cli screenshot --filename=/tmp/albums.png
playwright-cli close
```

Write and run a test (`src/clients/Coral.Web/e2e/`, `playwright.config.ts`):
- Import `test` and `expect` from `./mock-api.ts`. It mocks the API with a fake library and a 4 s audio stream, and cuts off Play on (`/hubs`). An API call with no mock answers 404 and is named in the test output: add it to `routes` in `mock-api.ts`.
- Wait with assertions that retry (`expect(...).toBeVisible()`, `toHaveAttribute`, `expect.poll`). Never `waitForTimeout`.
- Every test runs on a phone (390x844) and a desktop (1280x800) size. Give a test about scrolling, focus, dragging, audio or sign-in `{ tag: '@firefox' }`: it also runs in Firefox (`bun run e2e --project=firefox`, about 90 s in a box). QA of a web change also looks at the page in Firefox: `playwright-cli open --browser=firefox <url>`.
- In src/clients/Coral.Web: `bun run e2e` (mocked, as in CI), `CORAL_E2E=coral bun run e2e` (the coral service's real music, in a box), `bun run e2e --project=phone -g playing` for one size and one test. All of them take about 8 minutes in a box, so run the ones your change touches first.
- CI runs them on pull requests that change Coral.Web (`.github/workflows/web-e2e.yml`).
- Coral.Web's `package.json` sets the versions of `@playwright/test` and `@playwright/cli`. Change `.kiruna/Dockerfile.agent`'s `PLAYWRIGHT_VERSION` and `PLAYWRIGHT_CLI_VERSION` with them. `bun .kiruna/check-playwright.ts` fails when they differ, when the two use different browser builds, or when the image lacks Chromium or Firefox.

## Architecture

### Backend Structure

**Service Layer Pattern**:
- `Coral.Api`: ASP.NET Core controllers and startup configuration
- `Coral.Services`: Business logic layer (IndexerService, LibraryService, PlaybackService, TranscoderService, InferenceService, SearchService)
- `Coral.Database`: Entity Framework Core DbContext and migrations
- `Coral.Database.Models`: Database entity models
- `Coral.Dto`: Data transfer objects and their Mapperly mappings (`Mapping/DtoMapper.cs`, generated at compile time)
- `Coral.Encoders`: Audio encoding/transcoding implementations with platform-specific encoder selection
- `Coral.Configuration`: Application configuration and directory management

**Key Services**:
- **IndexerService** (src/lib/Coral.Services/IndexerService.cs): Scans music libraries, indexes audio files, extracts metadata, manages track embeddings
- **TranscoderService** (src/lib/Coral.Services/TranscoderService.cs): Handles HLS transcoding for audio streaming
- **InferenceService** (src/lib/Coral.Services/InferenceService.cs): Analyses tracks with Coral.Inference for recommendations: embedding, key, BPM and mood
- **PlaybackService** (src/lib/Coral.Services/PlaybackService.cs): Manages playback sessions and HLS playlist generation
- **EncoderFactory** (src/lib/Coral.Encoders/EncoderFactory.cs): Platform-aware encoder instantiation for audio conversion

**Last.fm** (`src/lib/Coral.Services/LastFm`, `Workers/ScrobbleWorker.cs`): each user connects an account, and one worker sends the plays
that count, once each (`TrackPlay.Scrobble`). Releases are built with Coral's key; `LastFm` in config.json wins. Without a key Last.fm is off
and Settings hides it. Tests use `FakeLastFm`: never call the real one.

**Plugin System**:
- `Coral.PluginBase`: Plugin interfaces (IPlugin, IPluginService, IHostServiceProxy)
- `Coral.PluginHost`: Plugin loading and lifecycle management
- Plugins can register services and controllers dynamically at runtime

**Events System**:
- `Coral.Events`: Event emitters for cross-component communication (TrackPlaybackEventEmitter, MusicLibraryRegisteredEventEmitter)
- Services use channels for background processing (IEmbeddingChannel)

### Database

Dual-database architecture for optimal performance:
- **SQLite** (coral.db): Transactional data (tracks, albums, artists, playlists)
  - Connection configured in CoralDbContext (src/lib/Coral.Database/CoralDbContext.cs)
  - Default path: `~/AppData/Local/Coral/coral.db`
  - Migrations run automatically on application startup (src/server/Coral.Api/Program.cs:108)
- **DuckDB** (embeddings.db): Vector embeddings for recommendations (planned)
  - Default path: `~/AppData/Local/Coral/embeddings.db`
  - Will use VSS extension with HNSW indexing for cosine similarity search

### Audio Feature Extraction Pipeline

`src/lib/Coral.Inference` analyses audio in the server's process, with no Python and no C++ program:
- ffmpeg decodes the track, C# does Essentia's preprocessing, and ONNX Runtime runs the models
- It gives a 1280-dimensional embedding for recommendations, and the key, BPM and mood
- InferenceService runs it and downloads the models on first use; the embeddings are stored in DuckDB
- See `docs/plans/inference-onnx-csharp.md`
- It runs on the CPU, on an NVIDIA GPU with files the user downloads in Settings, or on CoreML on a Mac with Apple silicon (`OnnxSessions.cs`)

### Frontend Architecture

**Web client (Coral.Web)**:
- React + TypeScript, built with Vite and Bun
- React Router for navigation
- Plain CSS (`src/index.css`)
- Typed API client: `openapi-fetch` over types generated by `openapi-typescript` (`src/api`)
- Uses Jotai for state management (`src/state`)
- hls.js for playback (`src/player`); SignalR playback hub for Play on (`src/remote`)
- **Theme management**: Always use `themeAtom` from `src/state/atoms.ts` for color scheme instead of reading `prefers-color-scheme` directly

**React State Management Patterns:**
- **Prefer Jotai atoms for app-wide state**: Player state, theme, any state shared across components or that persists across navigation
- **Use `useState` for component-local UI state**: Hover states, drag states, form inputs that don't need to be shared
- **Minimize `useRef` usage**: Only for DOM references, timers/intervals, or mutable values that shouldn't trigger re-renders
- **Be consistent**: If already using Jotai for a domain (like player), continue using it rather than mixing in refs or local state

### Audio Streaming

HLS (HTTP Live Streaming) pipeline:
- Audio files transcoded to HLS segments on-demand
- Segments stored in ApplicationConfiguration.HLSDirectory
- Static file serving at /hls endpoint (src/server/Coral.Api/Program.cs:78-90)
- Custom content-type provider for .m3u8 and .m4s files
- No caching on HLS chunks for proper streaming behavior

## OpenAPI Integration

Coral.Web generates TypeScript types from the backend OpenAPI spec:

1. Backend exposes OpenAPI at `/swagger` in development
2. OpenAPI JSON written to `src/server/Coral.Api/openapi.json`
3. Coral.Web's `generate-client` script reads this file and writes `src/api/schema.d.ts`
4. Run `bun generate-client` in src/clients/Coral.Web after API changes

`openapi.json` is build output: commit it exactly as `dotnet build` writes it and never edit it by hand (the swagger step runs in agent boxes too). CI fails when the committed file differs from the build's.

The backend uses custom operation IDs based on controller method names for cleaner client code.

Versions follow API compatibility (`docs/versioning.md`): CI fails a PR whose openapi.json change since the last `v*` tag needs a higher major (breaking) or minor (addition) in `VERSION`.

## Design rules

Read the app's design rules before you change any UI.
- **Coral.Web and Coral.Desktop** (big screen): `docs/design/web/README.md`.
- **Coral.iOS**: `docs/design/ios/README.md`.
- **Copy**: the copy rule in `docs/design/web/README.md` applies to every app.
- **New UI is designed in code first**: a screen, state or dialog the design rules do not cover is designed first in code on its kiruna task (requireDesigns). The agent builds it with the real styles and fake data, shows screenshots, and the user approves before the rest is built. Never invent UI.
- **Screenshots with fake data**, for those designs and to compare what you built with the rules:
  - Coral.Web: run `bun dev` against the scratch server (`$KIRUNA_SERVICE_CORAL_URL`) or the branch's API from `.kiruna/scratch-api.sh`, and shoot it with `kiruna-render` or `kiruna-browse`.
  - Coral.iOS: a `#Preview` with fake data, rendered on the simulator.
  - Coral.Desktop: a headless render in `tests/clients/Coral.Desktop.Tests`: start from `ViewShell.Create()` (its fake API) and save `window.CaptureRenderedFrame()` as a PNG (the view tests do this when `CORAL_VIEW_OUT` is set). For real music, pass `await RealServer.SignIn()` (the `coral` server) to `ViewShell.Create`, as `RealServerViewTests` does.
- Design images and boards never go in the repo. Screenshots live on the kiruna task.

## Code rules

- **Coral.iOS**: read `docs/ios-code-rules.md` before you change code in `src/clients/Coral.iOS` (views, state, concurrency, storage, network, audio, logging, tests).

- **C# that calls the operating system** (Win32, COM, Objective-C, X11, libmpv):
  - Write C#, not C. No `unsafe`, `fixed`, `stackalloc` or raw pointers unless there is no other way. If there is none, a comment above it says why.
  - Call it by name: `[LibraryImport]` or `[DllImport]` for functions, a `[ComImport]` interface for COM. Never take a function by its number from a table, and no function pointers (`delegate* unmanaged`) where a named import works.
  - Use the system the way it and .NET mean it to be used: import the function the library exports and let .NET load the library. No `NativeLibrary.GetExport`, `GetProcAddress` or `dlsym` for a function that can be imported. Look something up at run time only when it may be missing (an older system, an optional library) or is an exported value, which C# can’t import. Say which in a comment.
  - Before writing any of it, look for a normal API in .NET, Avalonia or a package Coral already has.
  - Constants and structs have the names from the system's own header, and a comment names the header.
  - `unsafe` that has to be there goes on the one method that needs it, never on the class. No pointers to pointers.
  - Don't mix it with normal code. Write a wrapper first: one small class that holds the imports, structs, constants and handles, and offers normal C# (methods, records, `IDisposable` or a `SafeHandle`). The rest of the app only calls the wrapper. `Mpv` (with the imports in `LibMpv`) is that for `MpvEngine`, and `ThumbnailToolbar` for `WindowsTaskbar`.
  - If a line needs a comment to say what it calls, rewrite the line.
  - `MacMediaSession` is older than these rules. Don't copy its style.

- **Coral.Desktop, actions that can fail:** a click runs through `Shell.Guarded` or `Shell.PlayFromServer`, work nobody waits for through `.Forget()`. Both log the whole exception. Anything else says `// Can't fail: <why>` in one line. No empty catch. What still gets through reaches `ErrorNet` (a toast, and the app goes on). That is always a bug: a test in which it catches something fails (`ErrorNetCheck`).

## Before a pull request goes to the user

- Whoever hands it over reads the whole diff first, also when another agent wrote it. Green tests don't replace that.
- Read it as the user will: would they ask "what is this?" at any line? Then rewrite it, or explain in the pull request why it must be so.
- Don't tell the user a pull request is ready to merge when you haven't read its code.

## Development Workflow

1. **Backend Changes**: After modifying controllers or DTOs, rebuild to regenerate OpenAPI spec, then run `bun generate-client` in src/clients/Coral.Web and `python3 -I src/clients/Coral.Desktop/Api/generate-models.py`, and commit `Models.g.cs` as the script writes it (never edit it by hand; CI checks it). Types Desktop writes by hand are listed in the script's `HAND_WRITTEN`.
2. **Database Changes**: Create migrations with `dotnet ef migrations add <name> --project src/lib/Coral.Database`, they apply automatically on next API startup
3. **New Audio Encoders**: Implement IEncoder with EncoderFrontendAttribute, factory will auto-discover based on platform
4. **New Plugins**: Implement IPlugin interface, place in plugin directory, PluginInitializer worker loads on startup
5. **Audio Feature Extraction**: `src/lib/Coral.Inference` handles all audio analysis, run by InferenceService in the server's process
6. **Pull request titles**: every PR title follows `docs/pr-titles.md`, because release notes are built from them. PRs people who use Coral would not notice get the label `internal`.
7. **Commit messages**: every commit must follow Conventional Commits, `type(scope): description`, for example `fix(indexer): skip empty files`. PR titles do not use the prefix. The details are in `docs/pr-titles.md`.

## Platform Notes

- **macOS/Linux/Windows**: Encoder availability varies by platform (see EncoderFactory)
- **.NET 11** required for backend
- **Bun** recommended for Coral.Web development

## Notes to Claude
- When you are repeatedly struggling with fixing the same bug, take a step back, evaluate your implementation from top to bottom and focus on any architectural issues that may be the cause - rather than applying quick band-aid fixes.
- When bugs re-appear, immediately start adding logging to the problematic areas of the codebase.
- Follow the KISS principle whereever possible.
- When analyzing libraries, clone the repository to a temporary directory and read the source code from there.
- Use `console.info` instead of `console.log` for logging.
- Prefer using bunx to npx.
- Do not make assumptions about library behaviors, always verify your assumptions by reading its source code.
- Always use record types instead of tuples in C#.
- Always use eslint for linting the codebase, do not use `tsc` for type-checks. Use `bunx eslint`.
- Always use the APIError type when returning API errors.
- Controllers get their services through the constructor, never with `[FromServices]` on an action.
- Use `System.Threading.Channels` for queues in C# (background work, job queues, producer/consumer). Don't hand-roll queues with lists, locks and semaphores.
- No locks in async code (`lock`, `Monitor`, a `SemaphoreSlim` used as a mutex): give the state one owner (a loop fed by a Channel) or swap immutable state atomically.
- kiruna agents in the server, web, desktop and ios areas have a scratch Coral with real music (albums with embeddings and covers) at `$KIRUNA_SERVICE_CORAL_URL` (`http://coral:5000` in a box, `http://127.0.0.1:<port>` for iOS tasks on the Mac). Sign in with `POST /api/auth/local` (no password); `bun dev` uses it when `CORAL_API` isn't set, and `bun .kiruna/check-coral-service.ts` checks it. It runs main's server. For screenshots and checks of the branch's own API, run `.kiruna/scratch-api.sh` (see Build & Development) and point `bun dev` at it with `CORAL_API`. Desktop tasks reach it from the headless view tests with `RealServer.SignIn()`. iOS tasks run `src/clients/Coral.iOS/scripts/test-server.sh`: it signs in and prints the `kiruna-simctl` line that opens the app signed in and the `--test-env` options for the UI tests. iOS uses `scripts/ci-server.sh` (tone albums) only to reproduce CI's smoke tests. Use fake data for unit tests and exact states that are hard to reach; use the real server for screenshots and to check how a change looks and behaves. See `.kiruna/README.md`. Never use 5031.

## Notes from tasks

- The swagger build step runs everywhere (the csproj always gives it a scratch data folder under obj/, in the agent box and in a Mac host task), so `dotnet build src/server/Coral.Api -p:SkipFrontendBuild=true` writes openapi.json. Don't build with SkipSwaggerGen or edit openapi.json by hand; commit the file the build writes.
- Coral.Desktop view renders with CORAL_VIEW_OUT are not all stable: the TrackRadioViewTests PNGs (radio-menu*, radio-offline*, radio-unavailable*, radio-no-similar*) change between two runs of the same build. For a pixel-for-pixel before/after check, use HiddenTracksViewTests and PlaylistMoreLikeThisViewTests, which are stable.
- To shoot Coral.Web states that are hard to reach (offline card, Play on toasts), import the real module from the Vite dev server in a kiruna-browse eval, for example `eval import('/src/state/net.ts').then(m=>m.setOffline(true))`. It shares the app's Jotai store. Only one `bun dev` can run per checkout (Vite's command lock), so stop it before you start another one against a different CORAL_API.
- In Coral.Desktop view tests the offline card shows only when the API's Base is on this computer (embedded mode); with Make.Api()'s default Base the shell shows the Offline pill instead. Set api.Base.Returns(new Uri("http://127.0.0.1:5036/")) to draw the card. FavouritesPageViewModel also needs FavoriteTracks/Albums/Artists stubbed, or its empty line never shows.
- To shoot Coral.Web's first-run setup and "no music" Home, start a scratch Coral.Api with an empty data folder (CORAL_Paths__Data=$(mktemp -d), dotnet run --no-launch-profile -p:SkipFrontendBuild=true) and point bun dev at it with CORAL_API. For "Can't reach Coral" with the development card, set CORAL_API to a port with nothing on it. Stop servers by PID: pkill -f with a pattern that is also in your own command line kills your shell.
- A scratch Coral.Api with an empty data folder needs a first user before POST /api/auth/local works (it answers 409 "Set up Coral first"): POST /api/auth/register with a username, password and device, then POST /api/onboarding/register?path=<repo>/tests/Content with the token. Use this only for first-run and empty-library states. Everything else uses `.kiruna/scratch-api.sh`.
- For Coral.Desktop before/after shots, write the view test first, then `git worktree add /tmp/main-wt main`, copy the test file in, build and run it there with CORAL_VIEW_OUT=before, and run it on the branch with CORAL_VIEW_OUT=after. Each worktree has its own obj/, so the two builds don't clash. Don't run two `dotnet build`s in the same checkout at once.
- In Coral.Web e2e tests at the phone size, a menu opened by clicking a button that Playwright first scrolls into view (Settings rows, a row's ···) can close at once: the scroll event reaches MenuHost after the menu opened, and a scroll closes an open menu. Open such menus in an `expect(async () => { ... }).toPass()` that clicks again until the menu item is visible (see e2e/key-bpm.spec.ts).
- The test library from `.kiruna/scratch-api.sh` already has key, BPM, mood and embeddings. For a fresh analysis run, re-analyse an album on the script's copy with POST /api/albums/{id}/analyse (it runs in the server, so the script's is fine) and wait until GET /api/sound-analysis says `analysing: false`.
- In Coral.Web e2e tests, page.clock.install() leaves the fake clock running in real time between steps, so on a busy machine timers fire and positions move between two test lines. Pause it (page.clock.pauseAt a time a few seconds ahead) before counting a timeout, and take samples only after the step they check.
- The agent box sets DOTNET_USE_POLLING_FILE_WATCHER=true, so reloadOnChange compares file write times every 4 s, and two quick writes can share one write time. A test that waits for a config reload should first age the old file (File.SetLastWriteTimeUtc an hour back), as ConfigurationWriteTests does.
- Coral.Web's e2e tests can check audio sample by sample: e2e/capture.ts records the player's audio element through an AudioWorklet (startCapture/finishCapture) and compares it with reference files (compare, compareAround). e2e/fixtures/make-gapless.sh makes the FLAC fixtures, and gapless.spec.ts shows how to use them.
- With CORAL_E2E=coral, e2e/app.spec.ts "the page loads" fails on main too: the real library's Home logs one 404 ("Failed to load resource"), and the test expects no console errors. It is not caused by a branch.
- For exact times in Coral.Web e2e tests (seconds heard, a pause at 3.1 s), wait inside one page.evaluate until audio.currentTime reaches the time, then call the engine in the same evaluate (engineAt in e2e/plays.spec.ts). Polling from the test and then sending a command is often 0.5 s or more late.
- In Coral.iOS, a Live Activity requested with a staleDate already in the past never shows, so a stale demo needs a staleDate a few seconds ahead.
- iOS background download UI tests (`BackgroundDownloadsUITests`) work with any album: `HeldDownloads` holds the files until the test lets them go. The simulator keeps Coral running 45 s and more after Home, so tests can't wait for suspension; testAlbumFinishesAfterCoralIsClosed covers Coral not running.
- config.json: a setting added to or removed from `ServerConfiguration` needs a new config version: raise `CurrentVersion`, add a `ConfigMigrator` that only adds the missing keys with the model's defaults, and add the names to `SettingsPerVersion` in `tests/lib/Coral.Services.Tests/ConfigMigrationTests.cs` (the test fails until you do).
