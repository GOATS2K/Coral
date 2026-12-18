# ios-ci

Runs Coral's iOS CI jobs on this Mac, each in a fresh Tart VM. One VM at a time, and only while a job waits.

## What it does

- Every 30 s it asks GitHub for waiting jobs of Coral's `ios.yml` with the label `coral-ios-vm`. It takes jobs of
  GOATS2K/Coral only. A fork's job starts no VM.
- It clones the image `coral-ios-ci`, starts it with 4 cores, 8 GB, Softnet blocking the Mac and no shared folder.
- It checks from inside the VM that the Mac answers nothing and that DNS is 1.1.1.1 and 1.0.0.1. Then it copies the
  runner's registration in and starts the runner for one job.
- The VM is deleted when the job ends, after 60 minutes, or when no job reaches it in 10 minutes.
- While a VM lives, machine.yml's Docker runs at once go down by one. They come back after it, and after a crash.
- It sets Coral's variable `SATELLITE_IOS_CI` to `free <unix time>` or `busy <unix time>` every 5 minutes and on each change.
- Low disk, GitHub errors and runner problems make it wait and report busy. The log says what to do.

## Start and stop

It needs Bun 1.4 or later and Tart. Do the steps in "Once" first. Then, in a Coral checkout on the Mac:

```bash
cd src/tools/ios-ci
bun install
bun run ios-ci
```

Ctrl-C stops it and deletes a running VM. Logs: `~/.kiruna/ios-ci/ios-ci.log`,
and the VM's and runner's logs of the last 20 jobs in `~/.kiruna/ios-ci/jobs/`.

## Once

1. Build the image: `src/tools/ios-ci/src/make-coral-ios-ci.sh`. It needs 40 GB free.
2. Register one runner on the Mac. In Coral, Settings → Actions → Runners → New runner, take the token. Unpack the
   runner version of the image in an empty folder and run
   `./config.sh --url https://github.com/GOATS2K/Coral --token <token> --name satellite --labels coral-ios-vm --disableupdate --unattended`.
   Do not start it there.
3. Move `.runner`, `.credentials` and `.credentials_rsaparams` to `~/.kiruna/secrets/coral-ios-ci/runner/`. Run
   `chmod 600` on them and delete the folder.
4. Make a fine-grained token for GOATS2K/Coral with Actions read and Variables read and write. Save it in
   `~/.kiruna/secrets/coral-ios-ci/github-token` and run `chmod 600` on it.

Register again (steps 2 and 3, then a restart) when the log says the runner could not sign in or had no job for 14 days.

## Rebuild the image

Run `make-coral-ios-ci.sh` again while no job runs, about once a month. To take a new runner, set `RUNNER_VERSION` and
`RUNNER_SHA256` in the script first. The log warns 14 days before GitHub stops giving jobs to the old runner. A
rebuild ends a wait for an outdated runner. ios-ci reads the runner version from each VM.

## Remove everything

Stop it. Run `tart delete` on `coral-ios-ci` and on any `kiruna-ios-ci-*` VM. Delete `~/.kiruna/ios-ci` and
`~/.kiruna/secrets/coral-ios-ci`. In Coral, remove the runner and the variable `SATELLITE_IOS_CI`, and revoke the token.

## What it talks to (files in `src/`)

- **Tart**, through its CLI (`tart/tart-cli.ts`). A secret goes into a VM only on stdin.
- **GitHub's API** with Coral's token (`github/github-api.ts`). The token is only in the Authorization header.
- **machine.yml** of the kiruna worker (`~/.kiruna/machine.yml`, or `KIRUNA_MACHINE_CONFIG`), through
  `machine/machine-file.ts`. It changes only `launchers.docker` (or the old `runners.docker`). The worker follows it
  in 5 s.

## Where to start reading (files in `src/`)

- `main.ts` builds everything. `loop/ci-loop.ts` walks the states in `loop/ci-states.ts`.
- `loop/decide.ts` makes each step's decision. `tart/vm-steps.ts` is one VM's life.

## Tests and lint

In `src/tools/ios-ci`: `bun test` and `bun run lint`. The tests use fakes for Tart, GitHub, the disk and the clock.
