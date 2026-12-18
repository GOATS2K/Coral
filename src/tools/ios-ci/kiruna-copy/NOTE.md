# Source to move (delete this folder when done)

A verbatim copy of kiruna main (6a461361) for task 337, because the box can't read the private kiruna repo:

- `src/ios-ci/`: the program. Its `package.json` script in kiruna was `"ios-ci": "bun src/ios-ci/main.ts"`.
- `tests/ios-ci-*.test.ts`, `tests/fixtures/ios-ci.ts`: its tests.
- `src/shared/{result,parse,one-of,unreachable}.ts`: the helpers it imports. Copy only what it uses.
- kiruna's versions: zod ^4.6.7, typescript ^6, @types/bun ^1.4.5. Bun 1.4.

## The kiruna worker code it imports (not copied; replace it)

`src/ios-ci/main.ts` imports `machinePath` and `src/ios-ci/machine/machine-yml-slots.ts` imports `readLaunchers`,
`setLauncher`, `loadFile` and `saveFile`. What they do:

- `machinePath(env)`: `env.KIRUNA_MACHINE_CONFIG` or `~/.kiruna/machine.yml` (`~` expanded).
- `readLaunchers(path)`: parses the YAML (Bun.YAML). The docker slot count is `launchers.docker`, or under the old
  key `runners.docker`. A missing `launchers` block means the worker's default `docker: 2`. Invalid YAML: null.
  `docker: off` means no docker launcher.
- `loadFile` / `setLauncher(doc, 'docker', n)` / `saveFile`: edit with the `yaml` package's `parseDocument` (keeps
  comments and the other keys), `doc.setIn(['launchers','docker'], n)` (or the key the file already uses), refuse
  invalid YAML or a non-map file, write `<path>.tmp` then rename it over the file. The worker re-reads a changed
  docker count within 5 s; nothing else in the file may change.
- ios-ci never writes a file that does not exist, never goes below 1, and keeps the old count in its own state.json
  so a crash restores it (that part is in `machine-yml-slots.ts` itself and stays).
