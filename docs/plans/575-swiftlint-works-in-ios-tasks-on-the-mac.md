# SwiftLint works in iOS tasks on the Mac

## In the app now

No screen changes. I ran `scripts/lint.sh` as an agent would, in this iOS task:

- **It works today, by luck.** Homebrew's SwiftLint 0.65.1 was installed on this Mac on 29 December. It is the same
  version as CI's, and the app has no violations.
- **Without Homebrew on `PATH`** it stops with `lint.sh: no swiftlint (set SWIFTLINT or put it on PATH)`, exit 2. That is
  what the four notes saw. A Mac without that install still does this, and `brew upgrade` can move this one away from CI's
  version with no warning.
- **CI's own release works in the sandbox.** The download (12 MB, 0.6 s) needs no extra permission, its SHA-256 matches
  the one in `ios.yml`, and the program finds a `print` I added for a moment.

## Goal

`scripts/lint.sh` runs the same SwiftLint as CI in every iOS task. The agent does nothing first, and nothing is installed
on the Mac.

## What changes

`scripts/lint.sh`, when `SWIFTLINT` is not set:

1. Reads the download address and the SHA-256 from the Lint step in `.github/workflows/ios.yml`. The version is written in
   that one place, so the two cannot differ: a new version in CI is used on the next local run. If the script cannot
   find exactly one address and one SHA-256 there, it stops and says so.
2. Uses `build/swiftlint/<sha256>/swiftlint` in `src/clients/Coral.iOS` when it is there. Git already ignores `build/`, and
   it is inside the task's folder. A new SHA-256 is a new folder, so an old version is never used.
3. Else downloads the zip to a temporary folder next to it, checks the SHA-256, unpacks it, and then moves the program into
   place. A stopped or wrong download leaves nothing that a later run would use.

- **GitHub is away**: only `lint.sh` stops, with one line that says why. The download has a time limit.
  `.kiruna/setup-ios.sh` does not change, so setup cannot fail because of this.
- **`SWIFTLINT` set**: as now. CI sets it, so CI works as before and `ios.yml` does not change.
- **`swiftlint` on `PATH`** is no longer used. Its version can differ from CI's, and nothing checks its SHA-256.
- **Exit codes**: 3 when SwiftLint could not be prepared. SwiftLint itself uses 2 for violations, so the two can be told apart.

Lines the script prints:

| Before | After |
| --- | --- |
| lint.sh: no swiftlint (set SWIFTLINT or put it on PATH) | — |
| — | lint.sh: can't read SwiftLint's address and SHA-256 from .github/workflows/ios.yml |
| — | lint.sh: can't download SwiftLint. Try again later or set SWIFTLINT. |
| — | lint.sh: SwiftLint's SHA-256 is wrong. The download was deleted. |

## Files

- `src/clients/Coral.iOS/scripts/lint.sh`: the steps above.
- `src/clients/Coral.iOS/README.md`, "Lint": remove `brew install swiftlint`, say where the version comes from.

No `.github` or `.kiruna` file changes.

## How I will test it

By hand in this task, with Homebrew's folder off `PATH`. No new test file: only developers see this script.

- First run downloads and passes. The second run uses the kept program, with the network blocked.
- A `print` added to `Shared` is reported, exit 2. Then I remove it.
- On a copy of the checkout: a wrong SHA-256 in `ios.yml` stops with exit 3 and keeps nothing. A changed one next to a
  kept program does not use the old program. An `ios.yml` without the address stops with exit 3.
- Download blocked (a proxy that does not answer) and nothing kept: exit 3 with the message.
- `SWIFTLINT=<path>`, as CI calls it, still works. Homebrew's `swiftlint` on `PATH` is not picked.
- `bash -n` with macOS's own bash 3.2. The PR's iOS check runs the real Lint step.

The app's code does not change, so I run no app tests.

## Open questions

None that stop the work. Assumptions:

- SwiftLint on this Mac may stay installed. The script does not use it.
- The portable release is for macOS. On Linux, set `SWIFTLINT`.

## Size

No app code. About 25 lines in `lint.sh` and 5 in the README.
