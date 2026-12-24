# 528 Tests no longer depend on how fast the computer is

## In the app now

Nothing to run: this changes tests, and what people see in Coral stays the same. I ran the tests and read CI's logs instead.

## Goal

A test fails only when Coral is wrong. Each .NET and web test that races gets a clock it moves, a gate it opens, or a
wait for the very thing it checks. No longer timeouts, sleeps, retries or skipped tests. #519 has the iPhone's.

## What I measured

Box: 8 cores, 4.2 GB. These are first looks, not the 20 runs.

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
| `FolderFilesTests.Count_Grows_AndStopsWhenNobodyAsks` | 1 of server-image | Race, open |
| `SetupTests.OnThisComputerTheFolderPickerAdds` | 1 of Build and Test (80202cb0) | Race, open |

## What changes

### The two known ones

- **`Count_Grows`**: the test hopes to ask before 1,500 folders are counted. `FolderCounter` gets the listing and a
  `TimeProvider` through its constructor (defaults: `FolderFiles.AllForACount`, `TimeProvider.System`). The test wraps
  the real listing, holds it after the first folder, asks (1 found, not done), moves the clock past `stopAfter`, lets
  go, waits for `Running == 0`, then counts again to the end. A few folders are enough. `AFinishedCount_IsForgotten`
  moves the same clock in place of its 150 ms wait.
- **`OnThisComputerTheFolderPickerAdds`**: "Collection was modified". Setup reads the scans every 20 ms, and in a plain
  `[Fact]` that runs on another thread while the test reads `Folders`. In the app both are on the UI thread, so Coral
  is right. `SetupTests` run on one thread (`[AvaloniaFact]`), and the watch reads only when the test moves its clock.

### The patterns, and the fix for each

| Pattern | Where (first list) | Fix |
|---|---|---|
| View models with timers in plain `[Fact]`s: changes come from other threads | `SetupTests`, then a check of the 31 `Desktop` files that use view models in plain `[Fact]`s (`HomeScanViewTests`, `StateTests`, `SignInLocalTests`, `PlaySeedTests`, `NotPlayedYetTests`, …) | One UI thread |
| A real wait, then "it did not happen" | `UpdateTests` (3), `GpuTests` (2), `QuickSearchTests` (3), `StateTests.AFastLoad…`, `DownloadTests` line 343, `ThisComputerTests` line 43, `AlbumDisplayTests` line 168, `GpuRuntimeServiceTests` line 148, `EmbeddingWorkerStopTests` line 93, `ListenTests` line 137 | Move a fake clock past the moment, or wait for the end of the work and then check |
| Real seconds of a timer | `ArtistNamesTests.AHeldToast…` (8.8 s), `BannerMenuTests` (2), `ResizableBarsTests` (600 ms between drags), `HelperTests` volume | Fake clock. This also makes the tests faster |
| "Took less than 1 or 2 s" | `ServerGoneTests` (3), `PlayReportTests`, `ScanQueueTests.StoppedWhileListing…`, `StopTests` | The fake server never answers; the test checks that the call ends and that nothing was asked |
| Work of 50 ms or 300 ms, to see things overlap | `MixWorkerTests` (2), `TranscoderServiceTests.Queue_…` (`SleepEncoder`) | Each job waits at a gate; the test counts who arrived, then opens it |
| 10 or 20 ms between two saves, to order them by time | `RecommendationExclusionTests`, `UserPlaylistServiceTests` | Set the saved times in the test's database |
| The clock is moved before the worker waits on it | `UpdateCheckTests.AdvanceUntil`, `MixWorkerTests` | A clock that tells the test when a timer was made, then one move |
| A count of tries (`i < 100`, `i < 250`, …) | about 15 loops in `Desktop.Tests`, 4 in `Api.Tests` and `Services.Tests` | One shared `Until` per project that waits for the condition with one generous limit and says what it waited for |
| Static settings another test can read | `FoundInterval` in `ScanQueueTests`, `LocationRetry` (`DownloadTests`, `SignOutDownloadsTests` never put it back), `DownloadStore.Current` | Put back after each test, or given to the object. Tests that share one stay in one collection |
| A free port, closed and used later | `ListenAddressTests` line 184, `ListenTests` line 157, `ThisComputerTests` (Embedded) line 101 | Port 0 where the code allows it, or keep the port until it is used |
| Time against a former time | `AlbumNamesSpeedTests` ("twice as long + 5 s", "under a minute") | The check of whole-table reads stays; the times are only printed |

About the shared `Until`: its limit only ends a test that hangs. No test's result may depend on it.

### Web (`src/clients/Coral.Web/e2e`)

- `gapless.spec.ts:162`: wait inside the page until t2 passes 0.8 s and arm the next failure in the same step. The held
  end of t3 is the gate, so it can't come too late.
- `gapless.spec.ts` line 94 ("within 0.3 s") and `mixes.spec.ts` line 317: check the order of events and the position,
  and not how soon the browser told us.
- `libraryHub.spec.ts` line 45 moves the clock 60 s once and expects 3 failed tries, but each try needs real time to
  fail before the next timer exists. Move to one try, wait for it, repeat.
- `playOn.spec.ts` (4 places) reads `hub.volumesSent` right after moving the clock: poll for it.
- `analysis.spec.ts` line 58 moves the clock before the page has surely read the hub's message: wait for the message.
- `playOn.spec.ts`'s `now()` mixes the test's clock and the page's: pause the page's clock and use only that.
- Then all specs under load, on phone, desktop and Firefox, for what reading missed.

### Changes outside tests

Kept to one kind: a class that already waits takes its clock (or its listing) from outside, with today's value as the
default. Coral behaves the same.

- `src/lib/Coral.Services/FolderCounter.cs`: `TimeProvider` and the listing.
- `src/clients/Coral.Desktop`: `Task.Delay` in toasts (`Menus.cs`), page loading (`PageViewModel.cs`), `QuickSearch.cs`,
  `SetupViewModel.cs`, `Gpu.cs` and `UpdateController.cs` gets a clock. The shell already uses `Player.Time` this way
  for the volume and sign-out.

No packages change: the three projects that need a fake clock already have `FakeTimeProvider`. No locks. No text a user
reads changes.

A real fault in Coral found on the way gets its own task and is named in the pull request. I found none so far besides
the one #375 fixed.

## Tests

1. **Proof for each fix.** In a throwaway copy, put a delay at the racing place (or remove one) so the old test fails,
   then show that the new test passes with the same delay. The table in the pull request lists both.
2. **Runs before and after**, with failures per test: every project at least 20 times, split over all cores busy, one
   core, and random order. **`Coral.Desktop.Tests` 40 times**, as it had the most red runs. Web: 20 runs of the specs
   that use time, and 3 of all specs. The freezes are an extra round.
3. Random order: xUnit keeps one order inside a class. A test orderer in the throwaway copy shuffles it with a printed
   seed; it does not go in the repo.
4. The 20 `TranscoderServiceTests` that skip without a data folder run here with one. CI skips them today, so CI never
   checks them. I name it in the pull request and leave it.
5. At the end: a full `dotnet build` and `dotnet test`, eslint, and a search that finds no `Task.Delay` outside the
   shared waits (or a comment that says why).

Test time, from today's runs: `Services` 160 s, `Desktop` about 4 min, `Api.EmbeddedTests` over 5 min and all web specs
about 8 min per round. All of it together is about 7 to 9 hours of runs in this box, because more than three test
processes at once run out of memory.

The pull request gets the label `internal`.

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

## Open questions

1. Is a clock or listing given through the constructor fine under "never a product change only for a test"? I assume
   yes: the task names `TimeProvider`, and Coral behaves the same. Without it, `Count_Grows` can't be held at a folder.
2. `AlbumNamesSpeedTests`: I assume its two time limits may go, as they measure the computer. Its check that no query
   reads a whole table again and again stays.
