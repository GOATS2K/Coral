# 397 kiruna QA: a preview of the branch for web tasks, and Install on iPhone for iOS tasks

## Goal

After kiruna #396, a task stops at Ready for QA only when its area has a `preview:` or a `deploy:`. Coral's
`.kiruna/areas.yml` has neither, so QA would never be a step where the user tries the change. This task gives:

- **web** (and **server**): a preview. kiruna runs the branch's Coral.Web and Coral.Api on a fresh copy of the
  coral-lib test library, and the user opens it in their browser, signed in, and clicks through the change.
- **ios**: `deploy: ios`, so the QA card shows "Install on iPhone" (satellite's hook).
- **desktop**: nothing to try yet, so it leaves the QA step.

## What I could and could not read

The box cannot read the kiruna repo (gap `box-cannot-read-kiruna-repo`: GitHub answers 404, no copy in the image),
so I could not read kiruna's `docs/plans/52-preview-and-qa-step-before-the-pr.md`, `src/coordinator/areas.ts` or any
`machine.yml`. The plan takes the preview fields from the task text: `command` (serves the branch on `$PORT` until
stopped), `mounts`, `env`, `ready`, `timeout`. I assume:

- `command` is run from the checkout's root in the area's image (`coral-agent:latest`), like `setup`, and is stopped
  with SIGTERM.
- `mounts` takes the same `{ from: <folder>, ro: true }` / `<folder>` form as services and `data:`, with a
  `data: coral-lib` next to it, as in `x-coral-lib`.
- `ready` is `{ http: <path> }` like services, polled on `$PORT`.

If the real spec differs (names, or `data:` not allowed in `preview:`), I fix the YAML to match it; the script stays
the same. The PR text names these assumptions.

## How the preview works

One new script, `.kiruna/preview-web.sh`, started with `PORT` set:

1. Runs `.kiruna/setup-web.sh` (dotnet restore, tool restore, `bun install --frozen-lockfile`). It is idempotent, and
   I don't know whether kiruna runs setup before a preview.
2. `bun run build` in src/clients/Coral.Web: a production build of the branch's web client, so a phone over the
   network loads a few files, not Vite's hundreds of dev modules.
3. Starts the branch's API with `.kiruna/scratch-api.sh` (reused as is: copy of coral-lib, path rewrite, new JWT
   secret, free port, waits on `/api/health`, signs in once). The script reads `Coral:` and `PID:` from its output.
4. In the foreground (no exec, so the trap runs): `vite preview --host 0.0.0.0 --port $PORT --strictPort` with `CORAL_API=<scratch url>`
   and `KIRUNA=1`. Vite's `preview.proxy` already is the `/api` and `/hubs` proxy (vite.config.ts).
5. A `trap` on EXIT, INT and TERM, set before anything starts, runs `.kiruna/scratch-api.sh stop <pid>`, so stopping
   the preview stops the API and removes its `/tmp` copy. scratch-api.sh runs in the background with its own
   `TMPDIR`, and the trap finds the API by that folder, so this also works while the API is still building.

**Sign-in.** With `KIRUNA=1`, the proxy sends the API's own origin (`changeOrigin` and the `origin` header), and
the API sees the request from 127.0.0.1. So `POST /api/auth/local` passes `LocalSignInPolicy` whatever host name
the user opens the preview by, and the page signs in by itself, the same as in `bun dev` in a box today. No password,
no server change.

**Host names.** `vite preview` blocks host names it does not know (`preview.allowedHosts`, which falls back to
`server.allowedHosts`: only `kiruna-render` and the box name). I don't know the name kiruna's preview link uses, so
vite.config.ts gets `preview.allowedHosts: true` when `CORAL_PREVIEW=1` (set by the preview script only). Normal
`bun dev` and `bun run preview` keep Vite's check. The data is a throwaway copy of test data, and anyone who reaches
the port can already sign in locally, so the check adds nothing there.

**Ready.** `ready: { http: /api/health }` on `$PORT`. It goes through Vite's proxy, so it answers only when both
the web server and the API are up. `timeout: 900`: the first start builds Coral.Api (a few minutes in a box) and
Coral.Web.

## What changes

### `.kiruna/preview-web.sh` (new)

As above. Log lines (the copy rule applies):

| before | after |
|---|---|
| — | `Building Coral.Web.` |
| — | `Starting Coral.Api.` |
| — | `Coral preview on port <port>.` |
| — | `Stopping the preview.` |
| — | `Set PORT to a free port.` (exit 2 when `PORT` is missing) |

scratch-api.sh's own lines stay as they are.

### `src/clients/Coral.Web/vite.config.ts`

`preview: { proxy, ...(process.env.CORAL_PREVIEW === '1' && { allowedHosts: true }) }`, with a comment.

### `.kiruna/areas.yml`

```yaml
# The branch's Coral.Web and Coral.Api on a fresh copy of coral-lib, for the user to try at QA (.kiruna/preview-web.sh).
x-coral-preview: &coral-preview
  command: .kiruna/preview-web.sh
  data: coral-lib
  mounts:
    /music: { from: music, ro: true }   # where the library was registered
    /coral-lib/config: { from: config, ro: true } # scratch-api.sh copies them, so read-only is enough
    /coral-lib/data: { from: data, ro: true }
  env:
    CORAL_PREVIEW: "1"
    KIRUNA: "1"
  ready: { http: /api/health }
  timeout: 900
```

- **web**: `preview: *coral-preview`, keeps `qa: true` (comment: waits as Ready for QA with a preview of the branch).
- **server**: `preview: *coral-preview` and `qa: true`. API changes are tried through the web client, and the
  preview runs the branch's API. This means every server task, also a pure refactor, waits at QA (open question 3).
- **ios**: `deploy: ios`, keeps `qa: true` (comment: Install on iPhone, satellite's
  `/Users/jpg/.kiruna/hooks/coral-ios-device.sh`, the same as the post-merge hook; set up by the operator).
- **desktop**: removes `qa: true`, with a comment: no preview or deploy for the desktop app yet, so its tasks go
  to the PR after review (kiruna #396). Add `qa: true` back with a deploy when there is one.
- The header comment gets a short paragraph on `preview`, `deploy` and `qa`.

### `.kiruna/README.md`

A new section "QA: preview and Install on iPhone": what the preview runs, how to start it by hand
(`PORT=5180 .kiruna/preview-web.sh`, Ctrl-C stops it), that it signs in by itself, and that ios QA installs on the
iPhone through satellite's hook. The scratch-api.sh section points to it.

## Which machine runs web previews

I could not read kiruna or machine.yml, so I can't say which machine runs them. What the preview needs from that
machine, for the PR text:

- coral-lib test data (`testData: coral-lib`), as the web area already needs.
- Whatever kiruna's preview spec asks for preview ports (a range for `$PORT` and how it is published to the user).
  I will write the exact machine.yml lines in the PR if the operator or the plan review gives me the format;
  otherwise the PR names what is needed in words.

## Test

In this box, with the run's coral-lib:

1. `PORT=<free port> .kiruna/preview-web.sh` as a background command.
2. Poll the ready path: `curl --fail --retry 180 --retry-delay 5 --retry-all-errors http://127.0.0.1:$PORT/api/health`
   (no sleeps).
3. `playwright-cli open http://127.0.0.1:$PORT/albums`: it signs in by itself and shows coral-lib's albums with
   covers. One screenshot, shown with show_image.
4. Also open it by the box's host name (not localhost) to check the host check and the local sign-in through the
   proxy.
5. Stop the preview with SIGTERM; check the scratch API's PID is gone and its `/tmp/coral-scratch.*` folder removed.
6. `bunx eslint vite.config.ts`, `bash -n` on the script, and `bun run e2e` (vite.config.ts changed).

## Open questions

1. kiruna's exact preview spec (field names, whether `data:` is allowed in `preview:`, how `ready` is polled).
   I follow the task text; the plan review or the operator can correct it.
2. Which machine runs web previews and the machine.yml lines it needs (preview ports). Listed in the PR text.
3. Server area: a preview means every server task waits at QA, also ones with nothing to click. The simplest
   reading of the task is to add it. Say if server tasks should skip QA instead.
4. Desktop: I remove `qa: true`. If kiruna #396 keeps `qa: true` without a preview for agent QA reports, I keep it.
