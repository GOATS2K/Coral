# 574: Agent boxes for the desktop app have the web packages

## In the app now

This changes the agents' boxes, so I used a desktop task's box as an agent does. `bun dev` in src/clients/Coral.Web:
`vite: command not found`. `bun run e2e`: `playwright: command not found`. There is no `node_modules`.

## Goal

A desktop task starts with Coral.Web's packages installed, so `bun dev` and the web tests run.

## What changes

**`.kiruna/setup-desktop.sh`** installs Coral.Web's packages after the .NET restore, with the same commands as
`setup-web.sh`: `bun install --frozen-lockfile`, then a plain `bun install` when the lockfile has drifted.

- A failed install prints one line that names the command to run later, and the setup goes on with exit 0. Each try gets a
  `timeout` of 300 s, so a registry that hangs can't hold up the task.
- `dotnet restore` stays as it is: it still fails the setup when NuGet is away, as a desktop task can't build without it.

## Left out

A C compiler in the agent image, for `src/tools/libmpv-build`. The user decided this during the build: that code rarely
changes, GitHub Actions builds it, and agents can use its artifacts. `.kiruna/Dockerfile.agent` doesn't change.

## Files

- `.kiruna/setup-desktop.sh`

## Tests

- `setup-desktop.sh` in a clean clone: exit 0, `node_modules` is there, `git status` is clean. A second run also works.
  Then `bun dev` answers and `e2e/app.spec.ts` passes.
- `setup-desktop.sh` with an empty Bun cache and a registry that refuses, then one that never answers (with a shorter
  limit): exit 0, the line is printed, `bun.lock` is unchanged.
- No .NET or web code changes, so no other suite runs here.

## Open questions

None. Assumed: `setup-web.sh` and `setup-server.sh` still fail when the package registry is away. The task names only the
desktop setup.

## Size

About 7 lines of script. No app code.
