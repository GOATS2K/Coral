# 528 Tests no longer depend on how fast the computer is

## In the app now

Nothing to run: this changes tests, and what people see in Coral stays the same. I ran the tests and read CI's logs instead.

## Goal

A test fails only when Coral is wrong. Each .NET and web test that races gets a clock it moves, a gate it opens, or a
wait for the very thing it checks. No longer timeouts, sleeps, retries or skipped tests. #519 has the iPhone's.

## What I measured

Box: 8 cores, 4.2 GB.

| Runs | Result |
|---|---|
| Every .NET project once, no load | all pass (2,953 passed, 24 skipped) |
| `Services` and `Api` once, each part on one core | all pass |
| `Services` and `Api` classes that use real time, 3 rounds, 16 busy loops on 8 cores | all pass |
| The same with random freezes of 0.2–1.2 s and temp files in memory: `Services` 6 rounds, `Api` 5, 26 `Desktop` classes 1 | all pass |
| `SetupTests` 18 times under load | all pass |
| 13 web specs, desktop size, once, no load | 103 of 103 pass |
| 5 web specs under load, stopped after 170 s | 22 pass, **1 fails** |
| That web test alone: 3 runs without load, 4 with load | 0 fail without, **1 fails** with |

So the new one is **`gapless.spec.ts:162` "a failed append (quota) is tried again"**: 2 of 5 runs under load fail.
It gives the page 5 s to play about 3 s of audio.

Load alone did not bring back `Count_Grows` or `SetupTests`. A green loop therefore proves little by itself: the list
below also comes from reading, and each fix gets its own proof (see Tests).

CI's red runs on 2026-12-24 that I read:

| Test | Runs | Cause |
|---|---|---|
| `IndexerServiceTests.ThereAndBack_OfARandomLibrary…(seed: 3)` | 4 of server-image | **A real fault in Coral**: a scan read folders in the order of the disk. Fixed in #375. |
| `ScanQueueTests.FolderRemovedWhileWaiting_LeavesNoScanBehind` | 1 of server-image | Race, fixed in #527 |
| `FolderFilesTests.Count_Grows_AndStopsWhenNobodyAsks` | 1 of server-image | Race, fixed here |
| `SetupTests.OnThisComputerTheFolderPickerAdds` | 1 of Build and Test (80202cb0) | Race, gone with #390 |

## What the user changed after the plan was approved

- Fix the races that are known, with as little code as possible. A test that only looks risky stays as it is.
- No 20, 40 or 3 full runs under load. Each fix is shown once with a delay at the racing place (the old test fails, the
  new one passes). Then the changed tests run about 10 times, and at the end each suite runs once.
- Two more races: `SignOutDownloadsTests.OnlyCoralsOwnFilesGo` and `artist.spec.ts` "300 releases: back from an album…".
- Remove two tests of `artist.spec.ts`: "300 releases: tracks load well before they come on screen" and "300 releases: a
  release out of reach is as tall as when it is drawn, so nothing moves".

## What changes

| Test | Cause | Fix |
|---|---|---|
| `FolderFilesTests.Count_Grows_AndStopsWhenNobodyAsks` | It hopes to ask before 1,500 folders are counted | The listing waits after the first album. The test asks (1 found, not done), moves a fake clock past the limit, and lets it go on. Three folders are enough |
| `FolderFilesTests.AFinishedCount_IsForgotten_WhenNobodyAsks` | Same class, a real 150 ms wait | The same fake clock |
| `SetupTests.OnThisComputerTheFolderPickerAdds` | Setup read the scans every 20 ms on another thread while the test read the folders | Nothing to do: #518 (PR #390) removed the test and that timer |
| `SignOutDownloadsTests` (`OnlyCoralsOwnFilesGo` and the others that read what is still to delete), `DownloadWorkerTests` (the tests that read the saved list) | They read downloads.json while the app writes it. Windows refuses that | The tests' own disk (`WatchedFiles`) hands over each list once it is saved. The tests read that |
| `gapless.spec.ts` "a failed append (quota) is tried again" | 5 s of the test's time for about 3 s of audio | The page itself waits for 0.8 s of the second track and arms the failure in the same step |
| `artist.spec.ts` "300 releases: back from an album…" | See below | The page looks at each frame until a drawn release is below the line, and answers its name and place from that frame |

### Why the artist test failed

After the scroll, the releases drawn for the old place stay on the page until the new ones are drawn. That took 0.2 to
0.4 s here. The test waited for "a drawn release is visible", but Playwright calls a release outside the window visible
too, so the old ones passed. A read in that moment finds nothing below the line: CI's error.

With the CPU slowed 8 times the new releases took 4.7 s. `expect.poll` gives up after 5 s, and its own reads take time
from the page, so it found nothing. The old test read once, most likely after that work, and passed.

The page is not at fault. A profile shows most of the script time in `jsxDEV`, which only React's development build has.

### Changes outside tests

Only `src/lib/Coral.Services/FolderCounter.cs`: its constructor can take a `TimeProvider` and the listing. Without them it
works as before. No package, lock or text changes.

No fault in Coral was found besides the one #375 fixed.

## Tests

1. Each fix with a delay at the racing place: the old test fails, the new one passes.
2. The changed tests 10 times.
3. Each suite once, and eslint.

## The server image runs all tests again: my recommendation

**Take the tests out of the Dockerfile, and let `latest` wait for Build and Test.** Not done in this task.

- **Cost:** 182 s on amd64 and 184 s on arm64 of a build of about 7 min 20 s. That is 6 runner minutes for each push
  to main, and about 3 minutes before the new image is there. It is also one more chance per platform to lose a race.
- **What it gave today:** 6 red runs. 2 were races. 4 were the real folder order fault, which Build and Test did not
  see because its disk listed the folders in another order. So the second run did have worth, by luck.
- **What would be lost:** the only tests on arm64, and the only thing that keeps an image from being published when
  tests fail (server-image does not look at Build and Test).
- **So, in one change:** remove the step from the Dockerfile; run `dotnet test` for `tests/lib` in Build and Test on
  `ubuntu-24.04-arm` too, so arm64 is checked in the pull request; build the images at once, but let `merge` (which
  sets `latest`) wait until Build and Test passed on that commit. The image is then ready about when Build and Test
  ends (6 to 7 min).
- Disk order gets a test of its own, not a second machine: #375 added one.
