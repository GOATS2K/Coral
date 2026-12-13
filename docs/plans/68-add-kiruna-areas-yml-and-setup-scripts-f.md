# 68. Add .kiruna/areas.yml and setup scripts

## Goal
Coral has no `.kiruna/areas.yml`, so kiruna treats the repo as one area and runs every task in the plain Bun
image (`kiruna-agent:latest`), which has no .NET. Split the repo into areas, each with the right box image (or
the Mac host for iOS) and a setup script that restores what that area needs before the agent starts.
The .NET areas run in Coral's own box image, built on kiruna's dotnet image with the embedding model baked in,
so `Coral.Inference.Tests` run instead of skipping.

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
  .NET 11 SDK and ffmpeg), from kiruna's `Dockerfile.agent`. A repository may use its own image built
  `FROM` one of them (kiruna plan 50). kiruna's `agent-images.yml` then sends a `repository_dispatch`
  (`kiruna-agent-updated`) to the repos in its `KIRUNA_IMAGE_REPOS` variable so they rebuild when the runner changes.

## Areas

| Area | Paths | Runner / image | Setup |
|---|---|---|---|
| server | `src/server`, `src/lib`, `src/plugins`, `src/inference`, `src/tools/Coral.Cli`, `src/tools/embedding-model`, `tests/lib`, `src/clients/Coral.Web/src/api` | docker, `kiruna-agent:dotnet` in this PR, then `coral-agent:latest` | `.kiruna/setup-server.sh` |
| web | `src/clients/Coral.Web` | docker, kiruna's default Bun image (no `image:`) | `.kiruna/setup-web.sh` |
| ios | `src/clients/Coral.iOS` | `runner: host`, `needs: [os:macos, xcode]` | `.kiruna/setup-ios.sh` |
| desktop | `src/clients/Coral.Desktop`, `tests/clients`, `src/tools/libmpv-build` | docker, `kiruna-agent:dotnet` in this PR, then `coral-agent:latest` | `.kiruna/setup-desktop.sh` |

Choices:
- **The .NET areas end up on `ghcr.io/goats2k/coral-agent:latest`**, Coral's own image (below), not
  `kiruna-agent:dotnet`. kiruna's image is shared with other repos, so Coral's model belongs in Coral's image.
  The desktop area gets it too: it costs nothing extra and the sln's tests all pass in both areas.
  This PR adds the image but keeps the areas on `kiruna-agent:dotnet` until it is published and pullable
  (see "First publish" below).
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

### Box image with the embedding model
- `.kiruna/Dockerfile.agent`:
  ```dockerfile
  FROM ghcr.io/goats2k/kiruna-agent:dotnet
  ARG MODEL=discogs-track-embeddings-effnet-coral-1.onnx
  ARG MODEL_SHA256=87026dec9a824a241b4eb5b7ca24e101b39759cf50aa59b6b8b071446ccfd54d
  ADD --chmod=644 --checksum=sha256:${MODEL_SHA256} https://cdn.nectarine.sh/models/${MODEL} /opt/coral/models/${MODEL}
  ENV CORAL_EMBEDDING_MODEL=/opt/coral/models/${MODEL}
  ```
  `--chmod=644`: BuildKit writes a URL download as 0600 root (`source/http/source.go`), which the agent couldn't read.
  `ADD --checksum` fails the build on a wrong file (same URL and SHA-256 as `dotnet.yml` and
  `InferenceService.cs`). `CORAL_EMBEDDING_MODEL` is the variable `TestModel.Path()` in
  `tests/lib/Coral.Inference.Tests/Fixture.cs` reads, so the tests find it with no code change. The file is
  root-owned and read-only to the agent (user 1000), which is all the tests need. The app itself still downloads
  its own copy to its data folder as today; nothing in `src` changes.
- `.github/workflows/agent-image.yml`: builds and pushes `ghcr.io/goats2k/coral-agent:latest` for linux/amd64 and
  linux/arm64 (buildx + QEMU, `GITHUB_TOKEN` with `packages: write`). Triggers:
  - push to `main` touching `.kiruna/Dockerfile.agent` or the workflow,
  - `repository_dispatch` type `kiruna-agent-updated` (kiruna's runner changed; rebuild on the new base),
  - `workflow_dispatch` (manual).

### Setup scripts
All start with `#!/usr/bin/env bash`, `set -euo pipefail` and `cd "$(git rev-parse --show-toplevel)"`, print
one line per step, and only restore (no builds, no network beyond package restore). Re-running is a no-op apart
from the restore checks.

- `.kiruna/setup-server.sh`
  - `dotnet restore Coral.sln` (the sln includes Desktop and its tests; restoring them too is cheap and keeps
    `dotnet build`/`dotnet test` at the root working, as CLAUDE.md tells agents to run them).
  - `dotnet tool restore` in `src/server/Coral.Api` (the swagger CLI the build runs to write `openapi.json`;
    the build also restores it, but doing it here makes a network failure show up as a setup failure).
  - `bun install --frozen-lockfile || bun install` in `src/clients/Coral.Web` (for `bun generate-client` and eslint).
- `.kiruna/setup-web.sh`: `bun install --frozen-lockfile || bun install` in `src/clients/Coral.Web`.
- Frozen first, plain only as a fallback: a plain `bun install` with Bun 1.4 rewrites `bun.lock` (adds
  `"configVersion"`), which would leave a changed tracked file in every box; `--frozen-lockfile` doesn't write it.
  When the lockfile really drifted from `package.json` (half-done dependency change, `bun.lock` conflict), the
  frozen install fails and the plain one runs, so setup doesn't stop the agent that would fix it.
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
- `.kiruna/Dockerfile.agent` and the workflow: not buildable here (no Docker). I'll check the workflow YAML parses
  and download the model once with `curl` + `sha256sum` to confirm the URL and checksum match.
- Not runnable here (no .NET, no macOS): `setup-server.sh`, `setup-desktop.sh`, `setup-ios.sh`. The PR says so.
  `setup-server.sh` would stop at `dotnet restore` here; I'll confirm it fails with a readable error rather than
  silently.

## Open questions
- **First publish (decided)**: this PR points server and desktop at `kiruna-agent:dotnet`. `coral-agent` only
  exists after this PR merges and the workflow runs, and new GHCR packages are private, so pointing at it now
  would break every .NET task until it is built and pullable. Once you've made it pullable, a follow-up task
  changes the two `image:` lines to `ghcr.io/goats2k/coral-agent:latest`. Until then the inference tests skip in
  boxes as they do today.
- **Outside this repo (you)**: make the `coral-agent` GHCR package public, or log the workers in to GHCR (new
  packages are private); add `GOATS2K/Coral` to kiruna's `KIRUNA_IMAGE_REPOS` variable so runner updates rebuild it.
- **Root `dotnet restore` vs per-project** for server: I chose the whole sln for simplicity. Desktop restore on
  Linux pulls Avalonia packages (~extra time per run).
