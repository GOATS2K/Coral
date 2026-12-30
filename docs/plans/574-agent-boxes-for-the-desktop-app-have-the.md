# 574: Agent boxes for the desktop app have the web packages, and the agent image has a C compiler

## In the app now

This changes the agents' boxes, so I used a desktop task's box as an agent does:

- `bun dev` in src/clients/Coral.Web: `vite: command not found`. `bun run e2e`: `playwright: command not found`. There
  is no `node_modules`.
- `src/tools/libmpv-build/build.sh linux-x64 programs`: `gcc: command not found`. make, nasm and pkg-config are missing
  too.

## Goal

A desktop task starts with Coral.Web's packages installed, and every Coral box can build Coral's ffmpeg and ffprobe with
`build.sh linux-x64 programs`.

## What changes

1. **`.kiruna/setup-desktop.sh`** installs Coral.Web's packages after the .NET restore, with the same commands as
   `setup-web.sh`: `bun install --frozen-lockfile`, then a plain `bun install` when the lockfile has drifted.
   - Here a failed install prints one line that names the command to run later, and the setup goes on with exit 0. Each
     try gets a `timeout` of 300 s, so a registry that hangs can't hold up the task.
   - `dotnet restore` stays as it is: it still fails the setup when NuGet is away, as a desktop task can't build without
     it.
2. **`.kiruna/Dockerfile.agent`** gets `gcc libc6-dev make nasm pkgconf` in the first apt step, with a comment. This is
   the list the repo's `Dockerfile` uses for the same build (git and ca-certificates are already there).
3. **Docs**: `.kiruna/README.md` says that boxes can build the programs, and `src/tools/libmpv-build/README.md` gets the
   command. Such a build is for trying a change: it needs the box's newer glibc. Releases keep the Ubuntu 22.04 build.

The new packages reach the boxes after the merge, when `agent-image.yml` pushes the image from main.

## Tried in this box

The box has no Docker, so I ran the real `apt-get install` on a copy of the box's image (an overlay in a user namespace),
then the build in it.

| | Result |
|---|---|
| Without `pkgconf` | the build stops: `zlib requested but not found` |
| With all five packages | ffmpeg and ffprobe n8.1.4 build in about a minute on 20 cores. ffmpeg writes an MP3 and ffprobe reads it |
| Image size, amd64 | about 229 MB larger on disk, 86 MB gzipped (measured before `pkgconf`, which is under 1 MB). This includes the libc update apt brings along |
| `bun install --frozen-lockfile`, empty cache | 2 s, 268 MB in the checkout, `bun.lock` unchanged |
| After it | `bun dev` answers, and `e2e/app.spec.ts` passes (desktop size, 3 tests) |
| Registry refuses | both installs exit 1 in about 2 s, `bun.lock` unchanged |
| Proxy that never answers | the first install exits 1 after 32 s |

## Files

- `.kiruna/setup-desktop.sh`
- `.kiruna/Dockerfile.agent`
- `.kiruna/README.md`
- `src/tools/libmpv-build/README.md`

## Tests

- `setup-desktop.sh` in a clean clone: exit 0, `node_modules` is there, `git status` is clean. Then `bun dev` and
  `e2e/app.spec.ts`. A second run also works.
- `setup-desktop.sh` with `BUN_CONFIG_REGISTRY` on a closed port and an empty Bun cache: exit 0, the line is printed,
  `bun.lock` is unchanged.
- The Dockerfile's exact package list on a fresh copy of the image: `build.sh linux-x64 programs` as in the table, and the
  final size.
- `bun .kiruna/check-playwright.ts`, which reads the Dockerfile.
- CI's `agent-image` check builds the image for amd64 and arm64 on the pull request and prints its size next to
  `latest`. The size goes in the pull request. The check doesn't call gcc, as `.github` stays as it is.
- No .NET or web code changes, so no other suite runs here.

## Open questions

None that stop the work. Assumed:

- `build.sh linux-x64` for the whole libmpv stays out. It also needs g++, cmake, meson, ninja and the ALSA and PulseAudio
  headers: 381 MB in place of 217 MB by apt's count.
- `setup-web.sh` and `setup-server.sh` still fail when the package registry is away. The task names only the desktop
  setup.

## Size

About 10 lines of script and Dockerfile, and 10 lines of docs. No app code.
