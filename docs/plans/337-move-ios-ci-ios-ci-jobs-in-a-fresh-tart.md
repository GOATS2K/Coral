# 337: Move ios-ci into src/tools/ios-ci

## Goal

ios-ci is the Bun program on satellite that runs Coral's `ios.yml` jobs (runner label `coral-ios-vm`), each in a
fresh Tart VM, and keeps the Coral repository variable `SATELLITE_IOS_CI` current (`free <unix seconds>` or
`busy <unix seconds>`, read by `pick-machine` in `.github/workflows/ios.yml`). It lives in the kiruna repo
(`src/ios-ci/`, kiruna task 272) but serves only Coral. Move it to `src/tools/ios-ci` with its tests and README,
with no change in behaviour. A later kiruna task removes the old copy.

## Blocker found while planning

The kiruna repo could not be read from this box: `https://github.com/GOATS2K/kiruna` and the GitHub API answer 404
(the repo looks private), and the kiruna git proxy answers 401 "no run token". So this plan is built from the task
text and Coral's side (`ios.yml`). The file list under "Files" uses the task's description; the exact module names
come from the source once it can be read. The build step needs one of:

- the kiruna repo made readable to the box (public, or a run token for the git proxy), or
- a copy of `src/ios-ci/`, `tests/ios-ci-*.test.ts`, `tests/fixtures/ios-ci.ts` and the `ios-ci` script line put in
  `/job/work/kiruna-ios-ci/`.

## What stays the same

- Runner label `coral-ios-vm`, variable `SATELLITE_IOS_CI` and its format and timing.
- The image script `make-coral-ios-ci.sh` (moves with the code, same name).
- Secrets folder `~/.kiruna/secrets/coral-ios-ci` (stays on purpose: kiruna keeps its own Mac tasks out of
  `~/.kiruna/secrets`).
- Log folder `~/.kiruna/ios-ci`.
- Docker slot handover through `~/.kiruna/machine.yml` (see below).
- `.github/workflows/ios.yml` and every other workflow: untouched.

## What changes

1. **Copy the code.** `kiruna/src/ios-ci/*` → `src/tools/ios-ci/src/`, `kiruna/tests/ios-ci-*.test.ts` →
   `src/tools/ios-ci/tests/`, `kiruna/tests/fixtures/ios-ci.ts` → `src/tools/ios-ci/tests/fixtures/ios-ci.ts`.
   Fix relative imports. Paths that the code builds from the kiruna repo root (for example to find
   `make-coral-ios-ci.sh`) are changed to resolve from `import.meta.dir`, so it runs from any Coral checkout.
2. **Shared helpers.** Kiruna's `src/shared` imports (result, parse, one-of, unreachable) are copied into
   `src/tools/ios-ci/src/shared/`, keeping only the functions ios-ci uses.
3. **machine.yml reader/writer.** The three worker imports (`machine/machine-cli`, `machine-config`,
   `machine-file`) are replaced by one small module, `src/tools/ios-ci/src/machine-file.ts`:
   - `readDockerSlots(path)`: reads `launchers.docker`, or the old name `runners.docker` when `launchers` is
     missing.
   - `setDockerSlots(path, n)`: rewrites only that one number in the text, at the key it was read from. Other keys,
     comments, blank lines and order stay byte for byte. Written to a temp file in the same folder, then renamed.
   - The same lower-by-one-while-a-VM-runs and restore-after (and restore after a crash, from ios-ci's saved state)
     flow as today, with the same call sites. The kiruna worker re-reads `machine.yml` within 5 s; the file is the
     contract, so nothing in kiruna changes.
   - Parsing: chosen at build time after two checks. First, kiruna's original `machine-file`/`machine-config`
     code: if it already parses with a library or `Bun.YAML`, keep that way of reading. Second, `bun --version` on
     satellite: `Bun.YAML.parse` exists in Bun 1.4.5 (checked in this box). If satellite's Bun has it too, reading
     uses `Bun.YAML.parse`. Else the README states the lowest Bun version, or reading falls back to the line scan.
     Writing stays a line edit of the one number, because a YAML round trip drops comments. After the write, the
     file is parsed again and must give the new number and the same other keys. Files where the key is missing or
     not a number give an error result and ios-ci leaves the file alone, as today.
4. **Package.** `src/tools/ios-ci/package.json` (private, `type: module`) with script `ios-ci` (`bun src/main.ts`,
   or whatever the entry is), `test` (`bun test`) and `lint` (`eslint .`); dependency `zod` at the version kiruna
   uses; dev dependencies `typescript`, `@types/bun`, `eslint`, `@eslint/js`, `typescript-eslint`, `globals` at
   Coral.Web's versions. Its own `bun.lock`, `tsconfig.json` and `eslint.config.js` (Coral.Web's config without the
   React plugins, Bun/Node globals, same `no-console` rule).
5. **README.** `src/tools/ios-ci/README.md` from kiruna's ios-ci docs (README, glossary and layout mentions), with
   "Start it on satellite": `cd <Coral checkout>/src/tools/ios-ci && bun install && bun run ios-ci`, the secrets it
   reads from `~/.kiruna/secrets/coral-ios-ci`, where logs go, and how to rebuild the image with
   `make-coral-ios-ci.sh`.
6. **CLAUDE.md.** Repository layout line becomes:
   `- src/tools: Coral.Cli, libmpv-build, ios-ci (runs ios.yml jobs on satellite in fresh Tart VMs)`.

## Files

- `src/tools/ios-ci/package.json`, `bun.lock`, `tsconfig.json`, `eslint.config.js`, `.gitignore` (node_modules)
- `src/tools/ios-ci/README.md`
- `src/tools/ios-ci/make-coral-ios-ci.sh` (or under `src/`, as in kiruna)
- `src/tools/ios-ci/src/*.ts` (the 27 moved files, minus kiruna-only glue)
- `src/tools/ios-ci/src/shared/{result,parse,one-of,unreachable}.ts` (trimmed)
- `src/tools/ios-ci/src/machine-file.ts` (new)
- `src/tools/ios-ci/tests/*.test.ts`, `tests/fixtures/ios-ci.ts`, `tests/machine-file.test.ts` (new)
- `CLAUDE.md` (one line)

## Copy

No user-facing app copy changes. Log lines move as they are. README text follows the copy rule.

## How it is tested

- `bun test` in `src/tools/ios-ci`: all moved tests pass unchanged except for import paths.
- New `machine-file.test.ts`:
  - reads `launchers.docker`; reads `runners.docker` when only the old name is there; prefers `launchers`.
  - lowers by one and restores: the file is byte-for-byte the same after restore, with comments, other keys
    and other launchers kept.
  - only the docker number line changes in the diff.
  - missing file, missing key, non-number value: error result, file untouched.
  - restore after a crash: saved state with a lowered count is put back on start.
- `bun run lint` clean.
- `grep -rn "kiruna/src\|\.\./\.\./worker\|src/shared" src/tools/ios-ci` finds no import outside the folder.
- `bun run ios-ci --help` (or a dry start with no secrets) starts and fails with its usual "no secrets" error, which
  shows the entry point and paths resolve from a Coral checkout. Tart and GitHub calls are not run in the box.

## Open questions

- **Source access** (above). Default if nobody answers: at build time, retry a plain `git clone` of the kiruna repo
  into a temp folder (and look in `/job/work/kiruna-ios-ci/`). If both fail, stop and report the blocker. ios-ci is
  never rebuilt from the task text, because the task needs the same behaviour.
- **CI for these tests:** not added in this task. I suggest a small job in a later task that runs `bun test` and
  `bun run lint` in `src/tools/ios-ci` on pull requests that change it (ubuntu, Bun only). The PR will say this.
- **Package install:** this needs a new `package.json` and `bun.lock` with zod and eslint. That is adding packages
  to a new folder; I read the task as allowing it.
