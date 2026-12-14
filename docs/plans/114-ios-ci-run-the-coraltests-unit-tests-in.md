# 114: iOS CI runs the CoralTests unit tests

## Goal
Every iOS PR runs the CoralTests unit tests (today only `PlayerQueueTests`), not just the UI smoke tests.

## What we know
- `src/clients/Coral.iOS/project.yml` already has the `CoralTests` target (hosted in the app) in the `Coral` scheme's build (`[test]`) and test lists.
- So the "Build the app and every UI test" step (`build-for-testing`) already builds CoralTests. Nothing to add there.
- The "Run the smoke tests" step (`.github/workflows/ios.yml` line ~115) passes only `-only-testing:CoralUITests/CoralUITests/<t>` for each name in `SMOKE_TESTS`, so the unit tests are left out.

## Ownership
This task owns the `-only-testing:CoralTests` line in `ios.yml`. Task #99's plan said #99 would add it, but #99 merged without it. Task #105's plan says to add "the same CI line" if it is missing; #105 should drop that and rely on #114, so the two don't edit the same line. The PR says this too.

## Change
In `.github/workflows/ios.yml`, "Run the smoke tests" step, after the `for` loop:

```bash
only+=(-only-testing:CoralTests)   # the unit tests (no server needed)
```

They run in the same `test-without-building` call and land in the same `smoke.xcresult`, so the existing "Show the failed tests" step (`scripts/ci-test-failures.py`) and the artifact upload cover them too.

## Files
- `.github/workflows/ios.yml` (one line plus a short comment)

## Test
- Build: `kiruna-xcodebuild build-for-testing -scheme Coral` on this task's simulator.
- Unit tests alone: `kiruna-xcodebuild test-without-building -scheme Coral -only-testing:CoralTests`. Needs no server.
- Both kinds in one run (what CI does): the smoke tests need a Coral server, so start a scratch one first:
  - build Coral.Api into a scratch output folder inside the task folder (`-p:SkipSwaggerGen=true`), set `CORAL_API_DLL` to it;
  - `scripts/ci-server.sh <task folder>/ci-server <free port> <random password>`, with its own data folder; never port 5031 and never a real data folder; check the port is free first;
  - run `test-without-building` with `-only-testing:CoralTests` plus `-only-testing:CoralUITests/CoralUITests/testWrongPasswordShowsError`, passing `TEST_RUNNER_CORAL_TEST_SERVER=http://127.0.0.1:<port>`, `TEST_RUNNER_CORAL_TEST_ALBUM="CI Fixture Album"`, `TEST_RUNNER_CORAL_TEST_PASSWORD`, `TEST_RUNNER_CORAL_TEST_MPV_AO=null`, the same as the workflow does;
  - check that the xcresult lists both `PlayerQueueTests` and the smoke test as passed, then stop the server by the PID the script prints.
- YAML check: parse the workflow file to make sure it is still valid.
- The real proof is the PR's iOS workflow run: the log/xcresult should list `PlayerQueueTests` next to the smoke tests.

## Open questions
- Rename the step "Run the smoke tests" to "Run the unit and smoke tests"? Assumed no: the task asks to keep the change to the one line.
- This touches `.github`, so it waits for your approval (expected).
