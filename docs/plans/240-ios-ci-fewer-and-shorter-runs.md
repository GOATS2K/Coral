# 240: iOS CI, fewer and shorter runs

## Goal

`.github/workflows/ios.yml` takes about 30 minutes, and GitHub is short of `xcode-27` runners. On 2026-12-15 a run
ended with "The job was not acquired by Runner of type hosted even after multiple attempts". The goal is fewer runs
and shorter ones. The tests stay the same: the same 6 smoke UI tests, the same unit tests (`CoralTests`), and the
same output when a test fails.

## Where the time goes now

Step times from the public API (`/actions/runs/<id>/jobs`), in seconds:

| run | event | create simulator | build | smoke tests | total |
|---|---|---|---|---|---|
| 49600801263 | PR | 355 | 628 | 781 | 1974 |
| 49571873570 | main | 217 | 784 | 828 | 2257 |
| 49418901120 | main | 308 | 720 | 815 | 2059 |
| 49564724159 | PR | 357 | 591 | 798 | 1922 |
| 49390914754 | main | 226 | 446 | 538 | 1655 |

The other steps add up to about 3 minutes (dotnet setup 20, ffmpeg 25 to 45, API build 30 to 40, caches, job end).

There were also many runs on PRs that only touch the server: 236, 242 and 243 (security updates, the API build).
Each one waits for an `xcode-27` runner.

The job logs cannot be read without signing in (the API returns 403). Annotations can be read
(`/check-runs/<job id>/annotations`). So the new timings below go out as `::notice::` annotations. Then anyone can
read them, including later agents.

## What changes

### 1. Fewer runs

- `pull_request.paths`: only `src/clients/Coral.iOS/**` and `.github/workflows/ios.yml`.
- `push` to `main` keeps the server paths (`src/server/**`, `src/lib/**`, `src/plugins/**`). A server change that
  breaks the app then shows in the run right after the merge.
- Concurrency: `cancel-in-progress: ${{ github.event_name == 'pull_request' }}`. The group stays `ios-${{ github.ref }}`.
  - Why: today a new merge to main cancels the run of the merge before it. If merges come faster than a run takes
    (30 minutes now), main runs can keep cancelling each other. Then no run finishes, and a server change goes
    untested for as long as the merges keep coming. Run 49566457756 on main was cancelled like this.
  - With this change a run on main always finishes. GitHub keeps one waiting run per group. A newer merge replaces
    the waiting one, and that newer commit contains the older one. So every commit on main is tested by a run that
    finishes, at most two run lengths after its merge. The cost is at most one extra run on main per busy period.
  - PRs keep cancelling their own older run on a new push.

### 2. Shorter runs

**Simulator (217 to 357 s).** `scripts/ci-simulator.sh` does four things in one step: `simctl list` and pick a
device, `simctl create`, `simctl boot` with `bootstatus`, and `defaults write` of `XCTCrashReportCollectionTimeout`.
The first boot of a new device on a new runtime is the slow part (it sets up the data folder). I will measure each
part with a `::notice::` to confirm.

- `ci-simulator.sh` creates the device and prints its UDID right away. It starts the boot, `bootstatus` and the
  `defaults write` in the background (`nohup`, as `ci-server.sh` does for the server). It writes a log and a done
  file to a folder given as an argument.
- New step "Wait for the simulator" just before the smoke tests. It waits for the done file, with a time limit. It
  prints the boot log and fails if the boot failed. Its own step time then shows how long the boot outlasted the build.
- The build keeps `-destination "id=$SIM"`. Building for a booted device is not needed, so the build can start while
  the device boots. I chose this over a generic `iOS Simulator` destination: the generic one builds every simulator
  architecture unless `ARCHS` is set as well, and it changes what is built. The boot and the build share the
  runner's CPUs, so the build may get a little slower. The run as a whole still saves most of the boot time.
- Locally (`scripts/ci-simulator.sh` with no folder argument) the script keeps working as before: it boots and waits.

**Build (446 to 784 s).**

- Drop `xcodebuild -list` and the second `xcodebuild -version` from the build step. The "Use the newest Xcode" step
  still prints the version once.
- Add `COMPILER_INDEX_STORE_ENABLE=NO` to `build-for-testing`. CI never reads the index.
- I will look at other settings (for example `DEBUG_INFORMATION_FORMAT`, `ONLY_ACTIVE_ARCH`) and add one only if a
  clean build on this Mac shows that it saves time. Each one is measured with a clean `build-for-testing` before and
  after.

**Smoke tests (538 to 828 s).** The step does a sign-in with `curl`, then one `test-without-building` that installs
the app and the test runner, starts the runner, runs the unit tests and the 6 UI tests. Each UI test launches the
app with `-uitest-reset` and terminates it in `tearDown`.

- Add timings as `::notice::` annotations: the time of each test from the result bundle, and the step's time in
  all (the difference is install, start and gaps) (`xcresulttool get test-results tests` already runs on failure; it also gives
  each test's duration). The notice runs on success too. A second small script next to `ci-test-failures.py`
  (`ci-test-times.py`) prints the durations. The failure output stays the same.
- With the boot moved out, the step no longer pays for any boot that is not done yet.
- Fix what is simple once the numbers are in. Report the rest in the PR. Things I will look at: sign-in in the UI
  tests ("CI sign-ins take 20 s and more", `CoralUITests.swift`), tests that relaunch the app more than once, and
  long fixed waits.

### What stays

- The runner label `xcode-27`.
- The smoke test list, `-only-testing:CoralTests`, the failure annotations of the build, "Show the failed tests" and
  "Keep the results".
- Nothing new that only works on GitHub's machines: `nohup`, `simctl` and the notices are plain shell. `::notice::`
  is only a log line elsewhere.

## Files

- `.github/workflows/ios.yml`: paths, concurrency, the simulator steps, the build step, the timing notices.
- `src/clients/Coral.iOS/scripts/ci-simulator.sh`: create now, boot in the background, timings.
- `src/clients/Coral.iOS/scripts/ci-test-failures.py` (or a new `ci-test-times.py`): test durations as notices.
- Maybe `src/clients/Coral.iOS/CoralUITests/CoralUITests.swift`, only for a simple fix the numbers point to.

## Copy (log lines and step names)

- — → "Wait for the simulator" (step name)
- — → "Simulator: create 4 s, boot 120 s, waited 0 s" (notice; numbers vary)
- — → "Simulator not booted after 900 s" (error)
- — → "Simulator did not boot" (error)
- — → "Test times: testDownloadAlbum 74 s, …, CoralTests 3 s. Tests 331 s of 400 s" (one notice; the second number
  is the whole step, so the difference is install, start and gaps)

## How I will test it

- `bash -n` and a dry read of the workflow. There is no `actionlint` here (known gap box-no-actionlint).
- Locally with `kiruna-xcodebuild`: clean `build-for-testing` with and without `COMPILER_INDEX_STORE_ENABLE=NO`
  (and any other setting I try), time each one. Then `test-without-building` of the smoke list against
  `ci-server.sh` on a free port with its own data folder, to see where the smoke time goes and to check the
  duration notices. `ci-simulator.sh` cannot run fully here (`kiruna-simctl` only works on this task's simulator),
  so I test its background boot part on that simulator.
- In CI: the PR's own run (it changes `ios.yml`, so it runs). I read its step times and notices from the public API
  and put a before and after table in the PR.

## Open questions

- Pushing: the task says to push if only a real run can show the numbers, and kiruna says not to push. I will not
  push. I assume the PR run that kiruna starts gives the "after" numbers, and the table gets them then.
- A server-only PR no longer runs the iOS app's tests before merge. A break shows on main afterwards. The user
  approved this.

## Measured locally (this Mac, 8 cores)

- Fresh `build-for-testing` (empty derived data): 44 s with the index store, 38 s without, and 39 MB less written.
  Clean builds with the module caches kept: 33 and 43 s with it, 37 and 37 s without, so within noise there. No other
  build setting is changed: none showed a gain worth the change.
- Smoke step on a booted simulator: 400 s. 67 s pass before the first test (install, start of the runner). Tests:
  testDownloadAlbum 74, testDownloadedOnlyFilter 82, testPlaylistFlow 80, testTrackRadio 49, testStaleTokenRefreshes
  29, testWrongPasswordShowsError 14, CoralTests 3 (seconds). No test has a long fixed wait. The time is spread over
  many taps of 1.5 to 2 s each, and each test signs in through the UI (about 17 s in testDownloadAlbum). Signing in
  with a token would save about 1.5 minutes, but it changes what the tests cover, so it is left for a later task.
