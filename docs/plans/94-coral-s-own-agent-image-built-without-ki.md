# 94. Coral's own agent image, built without kiruna's private base

## Goal
`.github/workflows/agent-image.yml` has never succeeded: `.kiruna/Dockerfile.agent` starts
`FROM ghcr.io/goats2k/kiruna-agent:dotnet`, a private package Coral's `GITHUB_TOKEN` can't pull (403).
Since kiruna's mounted runner (kiruna PR #75) a box image only needs `sh`, git and CA certificates: kiruna mounts
its runner and claude at `/kiruna`, runs the box as uid 1000 with `HOME=/job/home` and appends `/kiruna/bin` to
`PATH`. So Coral can build its own image from a public base, publish it, and move the .NET areas to it.

## What changes

### `.kiruna/Dockerfile.agent`
- `FROM mcr.microsoft.com/dotnet/sdk:11.0` (Ubuntu for .NET 11, as the CI log shows; multi-arch amd64 + arm64; brings .NET 11, git, curl,
  ca-certificates already, but they are listed explicitly so the image doesn't depend on that).
- One `apt-get install --no-install-recommends` layer, cache cleaned:
  - `git ca-certificates curl unzip`: kiruna and setup scripts (Bun's installer needs `unzip`).
  - `ffmpeg`: `AtlCodecTests` make files with ffmpeg and read them with ffprobe (dotnet.yml installs it too).
  - `libfontconfig1 libfreetype6 libx11-6 libice6 libsm6`: Avalonia + SkiaSharp native libs for
    `Coral.Desktop.Tests` (Avalonia.Headless.XUnit with `UseSkia()`, `UseHeadlessDrawing = false`, Inter font
    embedded via `WithInterFont()`). SkiaSharp's Linux native asset links fontconfig; the X11 libs cover
    Avalonia's X11 platform being loaded. libmpv is **not** added: the mpv tests are opt-in
    (`CORAL_MPV_SMOKE=1`, `CORAL_SNAPSHOT_*`) and return early otherwise.
- Bun, pinned with `ARG BUN_VERSION=1.4.5`, installed system-wide: download the official release zip for the
  build arch (`TARGETARCH` amd64 → `bun-linux-x64`, arm64 → `bun-linux-aarch64`) from
  `github.com/oven-sh/bun/releases/download/bun-v${BUN_VERSION}/`, unzip to `/usr/local/bin/bun` (0755), link
  `bunx` → `bun`. No `~/.bun`, so nothing depends on a home directory. `/usr/local/bin` precedes
  `/kiruna/bin` on `PATH`, so this Bun wins over kiruna's `bun` shim.
- `DOTNET_CLI_TELEMETRY_OPTOUT=1`, `DOTNET_NOLOGO=1`. No `USER`, no home dir baked in: kiruna sets uid 1000 and
  `HOME=/job/home` at run time; the .NET SDK and NuGet write under `$HOME`, which is fine.
- The embedding model step stays (`ADD --chmod=644 --checksum=…`, `CORAL_EMBEDDING_MODEL`), plus a `RUN chmod 755`
  on `/opt/coral` and `/opt/coral/models`: `ADD --chmod=644` also gives the folders it creates mode 644, so
  uid 1000 couldn't enter them (first PR run: `drw-r--r-- /opt/coral`).
- Header comment updated: public base, what each package is for.

### `.github/workflows/agent-image.yml`
- Add `pull_request` on `paths: ['.kiruna/Dockerfile.agent', '.github/workflows/agent-image.yml']`.
- Login and push only when not a pull request (`if: github.event_name != 'pull_request'`,
  `push: ${{ github.event_name != 'pull_request' }}`); PRs build both platforms without pushing.
- Drop `repository_dispatch: kiruna-agent-updated`? The image no longer derives from kiruna's, so a kiruna runner
  change needs no rebuild. Plan: remove it and say why in the header comment (see open questions).
- `pull: true` stays so a rebuild picks up the latest `sdk:11.0` patch.

### `.kiruna/areas.yml`
- server and desktop: `image: ghcr.io/goats2k/coral-agent:latest`.
- Replace the "stay on kiruna-agent:dotnet until…" comment with one saying the .NET areas run Coral's own image,
  built by `agent-image.yml` from `.kiruna/Dockerfile.agent`.

## Files
- `.kiruna/Dockerfile.agent`
- `.github/workflows/agent-image.yml`
- `.kiruna/areas.yml`
- this plan

## How it will be tested
- This box has no docker, so no local build. The PR's `agent-image` run (build only, amd64 + arm64 under QEMU)
  is the test; it must pass in CI.
- The workflow also gets a second, amd64-only build loaded into the runner (`load: true`) and a step that
  runs, as `--user 1000:1000 -e HOME=/tmp/home`:
  `dotnet --version`, `bun --version`, `ffmpeg -version`, `ffprobe -version`, `git --version`, and that `$CORAL_EMBEDDING_MODEL` is readable. That proves uid 1000 can run them
  with no home baked in. It reuses the buildx cache, so it costs little.
- Review that setup-server.sh, setup-web.sh and setup-desktop.sh only call `dotnet`, `git` and `bun`.

## Notes for the PR
- After merge the first push creates `ghcr.io/goats2k/coral-agent` as a **private** package. Workers on saturn
  and satellite are already logged in to ghcr, so they can pull it. Until that first push succeeds, server and
  desktop tasks can't start (the image doesn't exist yet), so merge and let the main build finish before
  starting new .NET tasks.

## Open questions (my assumptions)
- **Bun version.** The repo pins none (CI uses `setup-bun` latest). I pin 1.4.5, the Bun in kiruna's boxes today.
  Bun 1.4 writes a `configVersion` line into `bun.lock`; setup already runs `--frozen-lockfile` first, so that
  is no change from today.
- **Dropping `repository_dispatch`.** Assumed safe since the base is no longer kiruna's; `workflow_dispatch`
  stays for manual rebuilds (e.g. a new SDK patch).
- **X11 libs.** Headless Avalonia may not need `libx11-6` etc.; they are small and the task asks for them, so
  they go in.
