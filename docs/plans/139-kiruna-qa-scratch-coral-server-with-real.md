# #139 kiruna QA: scratch Coral server with real music (server and web areas)

## Goal

Tasks in the server and web areas get a scratch Coral server, `coral`, with the real test library from saturn's
`coral-lib` test data (saturn's: 34 albums, 288 FLAC tracks, embeddings analysed; coral-lib differs per machine,
so nothing lasting hard-codes 34). Agents sign in without a password and test
against real albums, covers and recommendations; web tasks and kiruna-render screenshots show real data. The real
server on 5031 is never touched.

## What kiruna supports (read from the kiruna repo, README "Services", `src/coordinator/areas.ts`, `src/worker/services.ts`)

- A service is `image` (required), `ports`, `env`, `data`, `mounts`, `ready`, `timeout` (max 600 s), `command`,
  `url`. kiruna runs it with a plain `docker run -d ... <image>`: **there is no build step** and no pull policy
  (docker pulls the image only when it is missing on the machine).
- The box has no Docker, so "the agent builds and runs it" is not possible either.
- So the simplest that works: **publish Coral's own server image** (the repo's `Dockerfile`) to GHCR from a GitHub
  workflow, like `agent-image.yml` does for the box image, and name it in `areas.yml`. The service then runs main's
  server, not the task's commit. Server tasks that change the API still run their branch's code as today (a
  `dotnet run` scratch server in the box, with an empty data folder); the `coral` service is for real data.
- The service's name is its host name on the run network; the box gets `KIRUNA_SERVICE_CORAL_URL=http://coral:5000`
  (and `_HOST`, `_PORT`). A task whose area has a service with `data: coral-lib` only runs on machines that list
  `coral-lib` under `testData` (kiruna adds the need itself); today that is only saturn.

## Sign-in without a password

`LocalSignInPolicy` (src/lib/Coral.Services/Helpers/LocalSignInPolicy.cs) allows POST /api/auth/local when:
1. the client is on a local address: the run network is a private Docker network (172.16/12), so yes;
2. the Host header is an IP, localhost or in `Auth:TrustedHostNames`: the box calls `http://coral:5000`, so set
   `CORAL_Auth__TrustedHostNames__0=coral` (env is read with the `CORAL_` prefix, Configuration.cs:82);
3. a request with an Origin comes from localhost, the server's own authority or `Auth:TrustedOrigins`.

Point 3 matters for the web area: kiruna-render opens the dev server by the box's name (`$KIRUNA_BOX_HOST`,
e.g. `kiruna-<machine>-run-<n>`), which changes every run, so the Origin can't be listed in `TrustedOrigins`. Vite's
proxy has `changeOrigin: true` (Host becomes `coral:5000`) but passes the Origin through. Fix in
`vite.config.ts`: in a kiruna box (`KIRUNA=1`), the proxy sets the Origin to the API's own origin, so Coral sees a
request from its own address. Outside kiruna nothing changes. No `TrustedOrigins` entry is needed then.

## Changes

1. `.github/workflows/server-image.yml` (new): on push to main (paths: `src/**` minus clients/iOS/Desktop,
   `Dockerfile`), on push to this task's branch (`kiruna/139-*`, so the first image exists before the PR is ready;
   removed again before merge) and `workflow_dispatch`, build the repo's `Dockerfile` for linux/amd64 and
   linux/arm64 (satellite's boxes run on Apple Silicon), like kiruna's images.yml: a matrix job per arch on native
   runners (ubuntu-24.04, ubuntu-24.04-arm) pushes by digest, then a merge job makes the multi-arch tags with
   `docker buildx imagetools create`. Only main moves `:latest` (plus `:sha-<short>`); the `kiruna/139-*` push tags
   only `:sha-<short>` and `:branch-139`, so unmerged code never becomes latest. The image is public and linked to GOATS2K/Coral, like `coral-agent`: the
   per-arch images get the OCI labels `org.opencontainers.image.source` (https://github.com/GOATS2K/Coral),
   `description`, `licenses` (Apache-2.0) and `revision`, and the merge job sets the same as index annotations (GHCR
   reads a multi-arch image's from the index). GitHub's docs say a linked package inherits the repo's access
   permissions "but not the visibility", and a new package starts private, so it is private on its first push (the
   branch-139 push). That doesn't block the check: the worker machines are logged in to GHCR. The PR asks the user to
   set it to public after merge (Package settings → Change visibility). Then `docker pull` works anywhere without a
   login.
2. `.kiruna/areas.yml`: the `coral` service on the server and web areas (a YAML anchor so it's written once):
   ```yaml
   services:
     coral:
       image: ghcr.io/goats2k/coral:latest   # :branch-139 until this task's saturn check, see How I'll test
       ports: [5000]
       data: coral-lib
       mounts:
         /music: { from: music, ro: true }   # the library was registered at /music
         /config: config                     # copied per run
         /data: data                         # copied per run
       env:
         CORAL_Auth__TrustedHostNames__0: coral
       ready: { http: /api/health }
       timeout: 300
   ```
   Comments say what's in coral-lib, how to sign in, and that no password is in the repo.
   The web area also gets `image: ghcr.io/goats2k/coral-agent:latest` (user request during the build), like server
   and desktop: kiruna's default box has bun but no dotnet, so web agents couldn't run a scratch API or
   `bun generate-client`. `setup-web.sh` now also runs `dotnet restore` and `dotnet tool restore` like setup-server.sh (the API build runs `dotnet tool run swagger`).
3. `src/clients/Coral.Web/vite.config.ts`: the API target is `CORAL_API ?? KIRUNA_SERVICE_CORAL_URL ??
   http://127.0.0.1:5031`, so `bun dev` in a web/server box uses the service with no extra env; and the Origin
   rewrite above when `KIRUNA=1`. Still logs the target.
4. `.kiruna/check-coral-service.ts` (new): the checks as a script (`bun .kiruna/check-coral-service.ts [url]
   [albums]`): health, POST /api/auth/local, `/api/albums/all` (reports the count and requires more than 0, or
   exactly `albums` when given: coral-lib differs per machine, so only this task's one-off saturn check passes 34),
   and recommendations for the first of up to 10 albums that has some (404 means an album has none).
5. `.kiruna/README.md` (new, short): the scratch server, how to sign in (`curl -X POST http://coral:5000/api/auth/local`
   with a device body, then the bearer token), what's in coral-lib, how to run the same thing by hand on a machine
   with the test data (`docker run` with the three mounts and the env), and that `docker pull` refreshes the image.
6. Running the API by hand (user request during the build): the CLAUDE.md scratch-server command, its agent note and
   `.kiruna/README.md` use `dotnet run --project src/server/Coral.Api --no-launch-profile` with
   `ASPNETCORE_URLS` on a free port, `CORAL_Paths__Data` and `ASPNETCORE_ENVIRONMENT=Development`. The launch profile
   binds 5031 and starts `bun run dev` through SpaProxy, so Vite refused a second dev server. The setup scripts don't
   start the API; the check script only calls a running server; the `coral` service (container, Production) isn't
   affected.
7. `CLAUDE.md`, "Notes to Claude": one paragraph: in the server/web areas `$KIRUNA_SERVICE_CORAL_URL` is a scratch
   Coral with real music; sign in with POST /api/auth/local; it runs main's server, so test API changes on your own
   `dotnet run` scratch server; never 5031.

## How I'll test

This box is on aurora (no `coral-lib`, no Docker), and the image doesn't exist on GHCR until the workflow runs, so
the full check can't run here.
- Here: `bun -e` parse of `areas.yml` with kiruna's `parseAreas` (from the kiruna repo) to check the service is read
  as intended (name, mounts, ro, env, ready, `testdata:coral-lib` need) for both areas. Start a scratch Coral from
  source (`CORAL_Paths__Data=$(mktemp -d)`, free port, after setup through the API) with
  `CORAL_Auth__TrustedHostNames__0=coral` and check `curl -H 'Host: coral' -X POST .../api/auth/local` gives 200,
  and 403 without the env. Run `bun dev` with `CORAL_API` at that server and check a proxied POST with
  `Origin: http://$KIRUNA_BOX_HOST:5173` signs in (and is refused without the rewrite). `bunx eslint` for the
  vite config.
- On a machine with coral-lib (saturn now; satellite and aurora after their next worker restart), before the PR is
  ready: when kiruna pushes this branch, the branch trigger builds and pushes the image
  (`workflow_dispatch` can't be used for the first run: GitHub only dispatches workflows that are on the default
  branch, and agents don't push). The next run of this task in the server area on such a machine then gets the
  `coral` service (its branch has the areas file) and runs `bun .kiruna/check-coral-service.ts`: `/api/health`
  healthy, POST /api/auth/local 200, the album count above 0 (on saturn also `... $KIRUNA_SERVICE_CORAL_URL 34`), and
  200 for an album's recommendations. The results go in the PR. A run without the service (no
  `$KIRUNA_SERVICE_CORAL_URL`, e.g. on a machine without coral-lib yet) can't do the check and changes nothing. Until then `areas.yml` points the service at `:branch-139` (the branch's image; there is no `:latest` yet
  and the branch must not make one; kiruna has no image override, and a branch tag is known before the push, a sha
  isn't). In that run, after the check: the image goes back to `:latest` and the branch trigger is removed, before
  the PR is ready (switching earlier would break the check run: `:latest` doesn't
  exist until main pushes). The checks are a script described in `.kiruna/README.md`, also for running them by hand
  with `docker run`.

## Open questions

- **Image at the task's commit**: kiruna can't build images, so the service runs main's published image. Fine for
  QA with real data? (Alternative: a kiruna feature to build a service from the repo's Dockerfile.)
- **Stale image**: kiruna's `docker run` never re-pulls `:latest`. Default: `.kiruna/README.md` says to run
  `docker pull ghcr.io/goats2k/coral:latest` on saturn after main changes, and the PR says kiruna's services have no
  pull policy (a possible kiruna follow-up).
- **First image**: default: the branch push trigger above builds it, so the check on saturn runs before the PR is
  ready; after merge, pushes to main keep it current.
- The Dockerfile runs the server tests while building; the workflow keeps that (the image is only pushed if they
  pass).

Only saturn has `coral-lib` for now, so server- and web-area tasks will run only there; the PR will say so.
