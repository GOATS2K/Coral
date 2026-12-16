# 273: Playwright in Coral's agent image, and a first browser test for Coral.Web

## Goal

Agents working on Coral use real Playwright with the browser inside their own box, in place of kiruna-browse
(the user's decision of 2026-12-16, from kiruna's plan 262). Coral is the first repository to get it, so this task
also proves what plan 262 only worked out on paper, on amd64 and arm64.

- `.kiruna/Dockerfile.agent` gets Playwright's headless shell (the small Chromium) and its system libraries, Node,
  the Playwright command line tool (`@playwright/cli`) and actionlint.
- Coral.Web gets a first small set of `@playwright/test` tests: phone and desktop size; the page loads, the library
  shows albums, playing starts. Mocked API in CI; the `coral` service in a box.
- A CI job runs them on pull requests that change Coral.Web.
- CLAUDE.md gets a short section on looking at a page with the CLI and on writing and running a test.

kiruna-render stays. kiruna's agents are still told to use kiruna-browse until kiruna's own task is live; Coral's
note in CLAUDE.md wins for Coral.

Plan 262 lives in kiruna's repository, which this box can't read (404 without a token). This plan works from the
task text and from reading Playwright 1.66.0 and `@playwright/cli` 0.1.26 themselves.

## What I found

- **Versions today**: `@playwright/test` 1.66.0, `@playwright/cli` 0.1.26. The CLI depends on
  `playwright-core@1.66.0-alpha-2026-12-10`, a different package version from 1.66.0. Its `browsers.json` names the
  same Chromium build (revision 1259, Chrome 160.0.8195.19, both `chromium` and `chromium-headless-shell`), so one
  browser folder serves both. That can drift on a later bump, so the check below compares the revisions too.
- **Node**: both packages need Node 20 or newer (`engines`, `#!/usr/bin/env node`). The image has Bun only. The test
  runner forks workers and the CLI starts a background daemon; neither is supported on Bun. So the image gets Node
  from Ubuntu's own `nodejs` package (apt, signed; the base image is Ubuntu 26.04). GitHub's runners already have Node.
- **Which browser the CLI opens**: with no config the CLI picks channel `chrome` (branded Google Chrome), which has
  no Linux arm64 build and isn't installed. `--browser=chromium` maps to `chrome-for-testing`, the full Chromium. Only
  a config with `"browserName": "chromium"` and no channel makes it launch `chromium-headless-shell` when headless.
  The CLI reads that config from `PLAYWRIGHT_MCP_CONFIG` (or `.playwright/cli.config.json` in the working folder, or
  `$HOME/.playwright/cli.config.json`). kiruna mounts HOME, so the image sets `PLAYWRIGHT_MCP_CONFIG`.
- **Sandbox**: for Chromium without a channel on Linux, Playwright turns Chromium's sandbox off by itself, so it runs
  as uid 1000 with no user namespaces.
- **Platform support**: Playwright 1.66 has downloads and `--with-deps` package lists for `ubuntu26.04-x64` and
  `ubuntu26.04-arm64`.
- **Image size before**: `ghcr.io/goats2k/coral-agent:latest` is 611 MB (amd64) and 599 MB (arm64) compressed in the
  registry. The CI build prints the size after, compressed and on disk, next to `latest` pulled on the same runner.
- **Playing in the web app**: the audio element is `new Audio()`, outside the DOM. The player shows the position from
  the element's `timeupdate`: the desktop bar has a Seek slider with `aria-valuetext` "m:ss of m:ss"; the phone mini
  player has a `.progress` bar whose width grows. Both move only when audio really plays, so they prove playing
  started with no fixed wait.
- **Streams**: the app asks `GET /api/stream/tracks/{id}` for a link, then plays HLS through hls.js (fMP4).
- **Test location**: `bun test` (the existing unit tests in `tests/clients/Coral.Web.Tests`) picks up `*.spec.ts`
  files, and a test file outside `src/clients/Coral.Web` can't resolve `@playwright/test` from its `node_modules`. So
  the browser tests live in `src/clients/Coral.Web/e2e/`.
- **The `web` job in dotnet.yml** builds and lints Coral.Web on every pull request. The new job is separate, with a
  path filter.

## What changes

### 1. The agent image (`.kiruna/Dockerfile.agent`)

- `nodejs` added to the apt line.
- `ARG PLAYWRIGHT_VERSION=1.66.0` and `ARG PLAYWRIGHT_CLI_VERSION=0.1.26`. Coral.Web's `package.json` decides both
  (exact versions, no `^`); these ARGs mirror it and the check fails when they differ.
- Install into `/opt/playwright` with `bun add playwright@$PLAYWRIGHT_VERSION @playwright/cli@$PLAYWRIGHT_CLI_VERSION`
  (no npm needed), link `playwright-cli` into `/usr/local/bin`.
- `PLAYWRIGHT_BROWSERS_PATH=/opt/ms-playwright`, then
  `playwright install --with-deps --only-shell chromium` as root (headless shell and the apt libraries it misses),
  `chmod -R a+rX`, apt lists removed.
- `/opt/playwright/cli.config.json` and `ENV PLAYWRIGHT_MCP_CONFIG` pointing at it:
  `{"browser": {"browserName": "chromium", "launchOptions": {"args": ["--autoplay-policy=no-user-gesture-required"]}}}`.
- actionlint 1.7.12 from its GitHub release, checked with `sha256sum -c`:
  amd64 `8aca8db96f1b94770f1b0d72b6dddcb1ebb8123cb3712530b08cc387b349a3d8`,
  arm64 `325e971b6ba9bfa504672e29be93c24981eeb1c07576d730e9f7c8805afff0c6`.
- The header comment lists the new tools.

### 2. The version check (`.kiruna/check-playwright.ts`, run with Bun)

Fails when:
- `@playwright/test` or `@playwright/cli` in Coral.Web's `package.json` isn't an exact version;
- the Dockerfile's `PLAYWRIGHT_VERSION` / `PLAYWRIGHT_CLI_VERSION` defaults differ from them;
- (when `node_modules` is there) the Chromium revision in `playwright-core/browsers.json` under `@playwright/test`
  differs from the one under `@playwright/cli`.

Runs in `agent-image.yml` and in the new web test workflow.

### 3. `agent-image.yml`

- The build and smoke test become a matrix on native runners: `ubuntu-latest` (amd64) and `ubuntu-24.04-arm`
  (arm64, free for public repos, already used by `server-image.yml`). No QEMU for the check, so the browser really runs
  on arm64.
- The smoke test, as uid 1000 with a fresh HOME, adds: `node --version`, `actionlint --version`,
  `playwright-cli --version`, and a small script (`.kiruna/smoke-playwright.mjs`, mounted read-only) that launches the
  headless shell with the autoplay flag, plays a short generated WAV in an `<audio>` with no click and waits for
  `currentTime > 0`, and checks `MediaSource.isTypeSupported` for AAC and FLAC in MP4 (what Coral's streams use).
  Then `playwright-cli open about:blank`, `playwright-cli eval`, `playwright-cli close`, to prove the CLI finds the
  headless shell with no download.
- A step prints the image size (on disk, and `docker save | gzip`) next to `latest` pulled on the same runner.
- Push (main only) stays one multi-platform build, with the matrix builds' GitHub Actions cache as `cache-from`, so it
  reuses their layers.
- Token rights, in line with task #271 (every workflow names its token's rights): the workflow's top level gets
  `permissions: contents: read`; the matrix build and smoke jobs need only that. `packages: write` goes on the push
  job alone. #271 also changes `agent-image.yml`, so I rebase onto it once it is on main and keep its wording.
- Path filter also gets `.kiruna/check-playwright.ts`, `.kiruna/smoke-playwright.mjs` and Coral.Web's `package.json`
  (a version bump rebuilds the image).

### 4. Coral.Web's tests

- `package.json`: `@playwright/test` `1.66.0` and `@playwright/cli` `0.1.26` as devDependencies (exact), script
  `"e2e": "playwright test"`. `bun.lock` updated.
- `playwright.config.ts`:
  - `testDir: 'e2e'`, `fullyParallel`, `forbidOnly` in CI, `retries: 0`, reporter `list` (plus `html` on CI, kept as
    an artifact on failure), trace `retain-on-failure`.
  - Projects `phone` (390×844, `isMobile`, `hasTouch`) and `desktop` (1280×800), both Chromium headless shell with
    `--autoplay-policy=no-user-gesture-required`.
  - `webServer`: `bun run dev --port <PW_PORT, default 5190> --strictPort --host 127.0.0.1`, reused locally.
    Mocked mode sets `CORAL_API` to a closed port, so nothing reaches a real server. Coral mode (`CORAL_E2E=coral`)
    sets `KIRUNA=1` and leaves `CORAL_API` unset, so Vite proxies to `$KIRUNA_SERVICE_CORAL_URL` and signs in by
    itself.
- `e2e/mock-api.ts`: a Playwright fixture that, in mocked mode, routes `/api/**` and `/hubs/**`:
  - `Auth/status` (signed in), `Auth/me`, `albums/all`, `albums/recently-added`, the empty Home rows, `playlists`,
    `recommendations/excluded-tracks`, `albums/{id}`, `artists/{id}`, `albums/{id}/recommendations`,
    `tracks/{id}/recommendations`, `history/plays`;
  - `stream/tracks/{id}` answers with a link to a committed HLS fixture, served from `e2e/fixtures/stream/`;
  - fake data typed with `components['schemas']` from `src/api/schema.d.ts`, so an API change that breaks the shapes
    fails lint;
  - any other `/api` call answers 404 and is listed in the test output, so a missing mock is easy to see;
  - routes match on the URL path: a glob like `**/api/**` also catches Vite's own `/src/api/` modules.
- `/hubs` (Play on) is cut off in both modes. Against the coral service, every run signs in as the same user, so the
  hub joined the page to earlier runs' sessions and the page mirrored their player (built: found in the first coral
  run, where "playing starts" took 10 to 20 s and passed on a stale position).
- `e2e/fixtures/stream/`: a 4 s AAC fMP4 HLS stream (a playlist, an init segment, two segments; about 40 KB), made by
  `e2e/fixtures/make-stream.sh` with ffmpeg (a sine tone), so it can be made again.
- `e2e/app.spec.ts`, three tests, each in both projects:
  1. **Page loads**: open `/`, the shell shows (the Home title), no console errors.
  2. **Library shows albums**: open `/albums`, at least one album card; in mocked mode the fake album titles.
  3. **Playing starts**: open the first album, press its Play button, wait until the player shows a position past
     0:00 (desktop: the Seek slider's `aria-valuetext`; phone: the mini player's progress width above 0). All waits
     are web-first assertions or `expect.poll`; no `waitForTimeout`.
- `eslint.config.js`: Node globals for `playwright.config.ts` and `e2e/`; `tsconfig.node.json` includes them.
- `.gitignore`: `test-results/`, `playwright-report/`, `.playwright-cli/`.

### 5. CI (`.github/workflows/web-e2e.yml`)

- On `pull_request` with paths `src/clients/Coral.Web/**`, `.github/workflows/web-e2e.yml` and
  `.kiruna/check-playwright.ts`. `ubuntu-latest` (free for public repos).
- `permissions: contents: read` (task #271: every workflow names its token's rights).
- Steps: checkout, setup-bun (1.4.5, as the image), `bun install --frozen-lockfile`, `bun .kiruna/check-playwright.ts`,
  cache `~/.cache/ms-playwright` keyed on the Playwright version, `bunx playwright install --with-deps --only-shell
  chromium`, `bunx playwright test`, upload `playwright-report/` on failure.

### 6. CLAUDE.md

A short "Browser tests and looking at pages (Playwright)" section:
- Look at a page: start `bun dev` (scratch server or coral service), then `playwright-cli open http://localhost:5173`,
  `playwright-cli snapshot`, `click <ref>`, `screenshot`, `close`. The image's config makes it use the headless shell
  with autoplay on.
- Write a test in `src/clients/Coral.Web/e2e/`, add any API it calls to `e2e/mock-api.ts`, use web-first assertions,
  no fixed waits.
- Run: `bun run e2e` (mocked), `CORAL_E2E=coral bun run e2e` (real music in a box), `--project=phone` for one size.
- For Coral, this replaces kiruna-browse. kiruna-render stays for screenshots of files.
- The version lives in Coral.Web's `package.json`; bump the Dockerfile ARGs with it (the check says so).

No user-facing copy changes.

## Files

- `.kiruna/Dockerfile.agent` (changed)
- `.kiruna/check-playwright.ts`, `.kiruna/smoke-playwright.mjs` (new)
- `.github/workflows/agent-image.yml` (changed), `.github/workflows/web-e2e.yml` (new)
- `src/clients/Coral.Web/package.json`, `bun.lock`, `eslint.config.js`, `tsconfig.node.json` (changed)
- `src/clients/Coral.Web/playwright.config.ts`, `e2e/app.spec.ts`, `e2e/mock-api.ts`, `e2e/fixtures/make-stream.sh`,
  `e2e/fixtures/stream/*` (new)
- `.gitignore`, `CLAUDE.md`, `.kiruna/README.md` (one line on Playwright in the image) (changed)

## How I will test it

- `bun .kiruna/check-playwright.ts` passes, and fails after changing one version by hand.
- `bunx eslint .` in Coral.Web is clean.
- The tests in this box, mocked and against `coral`, both projects; I say how long they take (target: under 30 s for
  all six, dev server start included).
- Make the "playing starts" test fail on purpose (stream link 404) to see that it fails fast with a clear message.
- actionlint (downloaded to /tmp with the same checksum) on both workflows.
- The Dockerfile and the matrix smoke test can only run in GitHub Actions: this box has no Docker. They run on the
  pull request; I read the result with `kiruna-ci` once kiruna has pushed, and report the size before and after and
  the arm64 result.

## Built

- The headless shell plays audio with no click even without `--autoplay-policy=no-user-gesture-required`. The flag
  is set anyway (the task asks for it, and the full browser needs it).
- Without the CLI config, `playwright-cli open` fails (it looks for Google Chrome). With it, it runs the headless shell.
- Ubuntu 26.04's `nodejs` is 22.22.

## Open questions

1. **Running the browser in this box.** The box rules say not to install a browser or Playwright, and the current
   image has none. To run the new tests here before the new image exists, I want to run `bunx playwright install
   --only-shell chromium` into `/tmp`. The box runs as uid 1000 and lacks at least `libnss3`, so I'd also unpack the
   missing Ubuntu `.deb`s into `/tmp` and point `LD_LIBRARY_PATH` at them, for this box only. If that fails, the
   tests are proven only in CI. My plan: do that, since this task is about Playwright.
2. **Adding packages.** The implementation adds `@playwright/test` and `@playwright/cli` to Coral.Web's
   devDependencies (and `bun.lock`). This task needs that.
3. **Node in the image** adds about 80 MB on disk. The other way is running both tools with `bun --bun`, which neither
   supports. I'll take Node.
4. **Image size**: my estimate is +250 to 350 MB on disk (headless shell about 110 MB, its libraries, Node). Measured
   numbers come from the CI build.
5. **Task #271** touches `agent-image.yml` too. Whichever lands second rebases; if #271 is on main first, I rebase
   this branch onto it before the workflow change.
6. **`@playwright/cli` is 0.x** and pins an alpha `playwright-core`. The revision check catches a browser mismatch on
   a bump; a mismatch means picking a CLI version that matches the test runner.
