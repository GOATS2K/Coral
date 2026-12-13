# 68. Add .kiruna/areas.yml and setup scripts

## Goal
Coral has no `.kiruna/areas.yml`, so kiruna treats the repo as one area and runs every task in the plain Bun
image (`kiruna-agent:latest`), which has no .NET. Split the repo into areas, each with the right box image (or
the Mac host for iOS) and a setup script that restores what that area needs before the agent starts.

## How kiruna uses the file (read from kiruna's source)
- `src/coordinator/areas.ts` parses `areas.<name>.{paths, image, setup, runner, needs, prefers, preview, deploy, qa}`.
  `paths` is one string or a list. Bad YAML gives no areas, and kiruna falls back to the single default area.
- `paths` is only a hint in the agent's prompt ("This task's area covers: …"), so areas may overlap.
- `src/agent/git.ts` `runSetup`: when `setup` is a single word naming a file in the repo, it runs
  `bash <file>` with the repo root as cwd; stdout and stderr go to the run log. A non-zero exit fails the run
  before the agent starts ("Setup failed … Fix the area's setup").
- Setup runs on every build, follow-up and conflict run (not plans or reviews), so it must be idempotent.
- On the host runner, setup runs under `sandbox-exec` and may only write inside the task folder (`/job`-like dir).
- Images: `ghcr.io/goats2k/kiruna-agent:latest` (Bun, Python 3, Chromium) and `:dotnet` (the same plus the
  .NET 11 SDK and ffmpeg), from kiruna's `Dockerfile.agent`.

## Areas

| Area | Paths | Runner / image | Setup |
|---|---|---|---|
| server | `src/server`, `src/lib`, `src/plugins`, `src/inference`, `src/tools/Coral.Cli`, `src/tools/embedding-model`, `tests/lib`, `src/clients/Coral.Web/src/api` | docker, `kiruna-agent:dotnet` | `.kiruna/setup-server.sh` |
| web | `src/clients/Coral.Web` | docker, kiruna's default Bun image (no `image:`) | `.kiruna/setup-web.sh` |
| ios | `src/clients/Coral.iOS` | `runner: host`, `needs: [os:macos, xcode]` | `.kiruna/setup-ios.sh` |
| desktop | `src/clients/Coral.Desktop`, `tests/clients`, `src/tools/libmpv-build` | docker, `kiruna-agent:dotnet` | `.kiruna/setup-desktop.sh` |

Choices:
- **inference and tools fold into server.** `Coral.Inference` (C# ONNX) is in `src/lib` and its tests in
  `tests/lib`. `src/inference` (Essentia C++ CLI, Python FastAPI) is rarely touched and has no box that can build
  Essentia anyway; the dotnet image has Python 3 for the FastAPI side. `Coral.Cli` is in `Coral.sln`;
  `embedding-model` is a Python script. Separate areas would add nothing but names.
- **libmpv-build goes with desktop**: it builds the libmpv the desktop app bundles (iOS uses MPVKit).
- **web uses the Bun image**: lint and `vite build` need no API. A web task that needs a live API is a server task.
- **server's paths include `Coral.Web/src/api`** because API changes need `bun generate-client` there.
  The iOS (`scripts/generate-client.sh`, needs Swift) and desktop (`Api/generate-models.py`) clients also
  generate from `openapi.json`; those are left to their own areas.
- No `preview`, `deploy` or `qa` yet (later task).

## Files

### `.kiruna/areas.yml`
The four areas above, with a short comment at the top pointing at kiruna's `src/coordinator/areas.ts`.

### Setup scripts
All start with `#!/usr/bin/env bash`, `set -euo pipefail` and `cd "$(git rev-parse --show-toplevel)"`, print
one line per step, and only restore (no builds, no network beyond package restore). Re-running is a no-op apart
from the restore checks.

- `.kiruna/setup-server.sh`
  - `dotnet restore Coral.sln` (the sln includes Desktop and its tests; restoring them too is cheap and keeps
    `dotnet build`/`dotnet test` at the root working, as CLAUDE.md tells agents to run them).
  - `dotnet tool restore` in `src/server/Coral.Api` (the swagger CLI the build runs to write `openapi.json`;
    the build also restores it, but doing it here makes a network failure show up as a setup failure).
  - `bun install` in `src/clients/Coral.Web` (for `bun generate-client` and eslint).
- `.kiruna/setup-web.sh`: `bun install` in `src/clients/Coral.Web`.
- Plain `bun install`, not `--frozen-lockfile`: setup also runs on follow-up and conflict runs, and a lockfile
  that drifted from `package.json` (half-done dependency change, `bun.lock` conflict) must not stop the agent that
  would fix it. CI's web job already checks with `--frozen-lockfile`.
- `.kiruna/setup-desktop.sh`: `dotnet restore tests/clients/Coral.Desktop.Tests` (brings in Coral.Desktop).
- `.kiruna/setup-ios.sh`: adds `/opt/homebrew/bin` and `/usr/local/bin` to `PATH` (the host runner's PATH may not
  have Homebrew), fails with a clear "install xcodegen: brew install xcodegen" when it's missing, then
  `xcodegen generate` in `src/clients/Coral.iOS` (writes the gitignored `Coral.xcodeproj` inside the task folder,
  so the sandbox allows it). Swift packages are left to `kiruna-xcodebuild`, which owns the package folders.

Scripts are committed executable (`chmod +x`) though kiruna runs them with `bash`.

## Testing
- `bash -n` on every script.
- Parse `areas.yml` with `Bun.YAML.parse` in a one-off check (not committed) and confirm four areas with the
  expected `paths`, `image`, `runner`, `needs`, `setup`, and that every `setup` file exists.
- Run `.kiruna/setup-web.sh` here, twice (second run proves idempotence).
- Not runnable here (no .NET, no macOS): `setup-server.sh`, `setup-desktop.sh`, `setup-ios.sh`. The PR says so.
  `setup-server.sh` would stop at `dotnet restore` here; I'll confirm it fails with a readable error rather than
  silently.

## Open questions
- **Embedding model for `Coral.Inference.Tests`**: CI downloads the ONNX model and sets `CORAL_EMBEDDING_MODEL`;
  without it those tests skip. Setup can't export env vars to the agent, so I'll leave it out. Say if you want
  setup to download it to a known path that the tests also look in (a code change, separate task).
- **Root `dotnet restore` vs per-project** for server: I chose the whole sln for simplicity. Desktop restore on
  Linux pulls Avalonia packages (~extra time per run).
