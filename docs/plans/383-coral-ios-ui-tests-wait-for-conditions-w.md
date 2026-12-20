# 383 Coral.iOS: UI tests wait for conditions, with no sleeps

## Goal

`docs/ios-code-rules.md` says UI tests never sleep. Today `CoralUITests/` has 300 sleeps:
289 `sleep(n)`/`usleep(n)` in `CoralUITests.swift`, 5 in `RatingUITests.swift` and 6 `Thread.sleep` in
`RatingDesignUITests.swift`. If every test runs, they add up to about 10 minutes of fixed waiting. A sleep that is
too short also makes a test flaky on a slow machine.

Each sleep becomes a wait for what the test needs next. `CoralUITests.swift` (2,441 lines, 55 tests in one class)
is split into one file per feature with a shared base. No app behaviour changes, and nothing looks different.

Done when:
- `grep -rn 'sleep(' src/clients/Coral.iOS/CoralUITests` finds nothing (this also catches `usleep` and
  `Thread.sleep(`).
- Every UI test passes against the test server (`scripts/test-server.sh`, real music) three runs in a row.
- The PR gives the suite's total time before (main) and after.

## What the sleeps wait for today

I read every sleep. They fall into these groups. Each group gets one fix.

| Today | How many (about) | Wait for |
|---|---|---|
| `for _ in 0..<3 where !field.exists { tapButton("Search"); sleep(2) }`, then search, `album.tap(); sleep(3)` | ~25 tests | the existing `openSearch()` / `openAlbum(name)` helpers: they already wait for the field, the row and the album's Play button |
| `app.buttons["Account"]…tap(); sleep(2)`, Appearance, scheme, back, Done, each with `sleep(1)` | 8 copies in the shot tests | one helper `setTheme(_ scheme:)` that waits for each screen's element before the next tap, and for the sheet to close |
| `for _ in 0..<n where !x.isHittable { app.swipeUp(); sleep(1) }` | ~10 | helper `scrollTo(_ element, up:)`: swipe, then wait until the element is hittable or the screen stopped moving |
| `np-next` / `Previous track` / a row tap, then `sleep(2…5)` | ~20 | `waitForLabel(of: np-title, toLeave: old)`: an `XCTNSPredicateExpectation` on the label |
| playback runs: `sleep(6)`, read the seek value, `sleep(3)`, read again | testBrowsePlayAndControl and others | an expectation on the `Seek` element's value: first "not 0:00", then "different from the first value" |
| a menu, sheet or page opens or closes, then `sleep(1…3)` | ~100 | `waitForExistence` on the element that comes next (the menu's item, the page's title or back button), or `waitForNonExistence` on what closes |
| `sleep(n); shot(…)`: the screen must be still before a screenshot | ~90 | helper `settle()` (below) |
| `sleep(15)` / `sleep(20)` after Download (testRemoveDownload, testOfflineLibrary) | 3 | the loop testDownloadedOnlyFilter already uses (open the track's ···, wait for "Remove download"), moved into a shared `waitForTrackDownloaded(row:)` |
| `sleep(4) // let autoplay line up its track` | 1 | wait for the autoplay row in Up next on Now playing (it is already in the tree as a button; if not, see "App changes") |
| `XCUIDevice` lock / home, then `sleep(2)` (testLockScreenControls, unlock) | 5 | SpringBoard's state: `springboard.wait(for: .runningForeground)` and the lock screen's Pause button |
| `usleep(100_000)` / `usleep(200_000)` for a "mid-transition" shot (testNextChangesTrackInPlace, testMoreLikeThisTapPlaysInPlace) | 2 | the shot is taken as soon as the tap returns. These shots are only for looking at; nothing asserts on them |
| `Thread.sleep(0.5)` between polls of the server's ratings (RatingUITests.waitForSaved) | 1 | the poll asks again as soon as each answer comes, with a 10 s deadline |
| `Thread.sleep` before each design shot (RatingDesignUITests) | 6 | the case's element, then `settle()` |

`settle()` waits until:
1. no image is loading (the app's DEBUG hook, see below), and
2. the screen stopped moving: two snapshots of the app's frame tree in a row, taken by an
   `XCTNSPredicateExpectation`, are the same (scroll deceleration, sheet and push animations).
If the screen still moves after its timeout (10 s), it logs that and goes on: the screenshots it is for are only
looked at, and an assertion after it checks what the test needs. `settle()`, `scrollTo()` and a global
`waitUntil(timeout:_:)` (an `XCTNSPredicateExpectation` on a closure) are on `XCUIApplication`, so the Rating tests,
which are not `CoralUITestCase`s, use them too.

A wait that checks that something does NOT happen uses an inverted expectation with a comment saying so. I found no
sleep that does this today, so I expect none. Polling loops that already exist (`signIn`, `waitForHub`, `testLiveActivityStopInBackground`'s
pixel poll with `RunLoop.run(until:)`) stay as they are: they wait for a condition with a deadline.

## App changes

Only what a test has nothing to wait on. Both are inside `#if DEBUG` or are accessibility-only, so nothing looks
different and Release is unchanged.

- **Covers loading.** Covers load with a fade, and most shots wait for them today with `sleep(2…4)`. `Cover`
  (`Coral/UI/Images.swift`) counts the loads it is waiting for, inside `#if DEBUG`, in `UITestProbe`
  (`Coral/App/UITestProbe.swift`, all DEBUG). The probe shows the count on a 1 pt clear view with identifier
  `uitest-covers`, in a window of its own that takes no touches, so a sheet over the app doesn't hide it from the
  tests. It is there only when the launch environment has `CORAL_UITEST=1`, which the base class sets on every
  launch (the Rating tests set it too). `settle()` waits for value `0`. The count changes once per cover load.
- **Autoplay's next track.** It needs nothing new: autoplay lines up its track as soon as More like this has
  loaded, so the tests wait for the first `similar-row`.

No other app file changes. If a sleep turns out to have nothing to wait on, I add an identifier the same way and
list it in the PR.

## Splitting the file

`CoralUITests.swift` is removed. The new files, all in `src/clients/Coral.iOS/CoralUITests/`:

| File | Class | Tests |
|---|---|---|
| `CoralUITestCase.swift` | `CoralUITestCase: XCTestCase` (no tests) | `setUp`, `tearDown`, `shot`, `signIn`, `waitForHub`, `openSearch`, `searchAlbum`, `openAlbum`, `tapButton`, `tapBack`, `tapWhenReady`, `tapLastMenuItem`, `openNowPlaying`, `openTrackMenu`, `debugLaunch`, `downloadAlbums`, the `XCUIElement.enter` and `clearAndType` extension, and the new `settle`, `setTheme`, `scrollTo`, `waitForLabel`, `waitForValue`, `settledShot`, `lockAndWake`, `waitForTrackDownloaded` |
| `UITestWaiting.swift` | (no class) | the global `waitUntil` and the `XCUIApplication` and `XCUIElement` helpers (`settle`, `scrollTo`, `appears`, `disappears`, `enter`), moved out of the base file to keep it under 500 lines |
| `SignInUITests.swift` | `SignInUITests` | testLaunchOnly, testWrongPasswordShowsError, testStaleTokenRefreshes |
| `LibraryUITests.swift` | `LibraryUITests` | testDiscographyAllTypes, testLibraryRefreshAtLaunch, testArtistReleaseCount, testUntaggedDiscIsDiscOne, testVariousArtistsNotALink, testCollectionPages, testGoToAlbumFromSearch, testSearchFieldPosition, testAlbumGenreFirst, testFavouriteIsShared |
| `PlaybackUITests.swift` | `PlaybackUITests` | testBrowsePlayAndControl, testTrackRadio, testPlayingContextPause, testShuffleThenAutoplay, testAutoplay, testEqBandElementsOnTheirDots, testLockScreenControls |
| `MoreLikeThisUITests.swift` | `MoreLikeThisUITests` | testMoreLikeThisTapPlaysInPlace, testNextChangesTrackInPlace, testMoreLikeThisShowMore, testGoToAlbumFromPlayer, testHideFromRecommendations (split from Playback to keep the file under 500 lines) |
| `QueueUITests.swift` | `QueueUITests` | testPlayNextUndo, testPreviousFromAutoplayGoesToQueue |
| `DownloadsUITests.swift` | `DownloadsUITests` | testDownloadAlbum, testRemoveDownload, testDownloadedOnlyFilter, testLiveActivityShots, testLiveActivityStopInBackground |
| `PlaylistsUITests.swift` | `PlaylistsUITests` | testPlaylistFlow, testPlaylistSwipeAndQueueBar, testNowPlayingAddToPlaylist |
| `OfflineUITests.swift` | `OfflineUITests` | testOfflineDownloadedOnlyByDefault, testOfflineArtistFromDownloads, testOfflineLibrary, testTrackRadioOffline |
| `PlayOnUITests.swift` | `PlayOnUITests` | testPlayOn |
| `SettingsUITests.swift` | `SettingsUITests` | testAboutShowsVersions, testRenameDevice |
| `ShotsUITests.swift` | `ShotsUITests` | testShotsAlbumHero, testShotsTopBars, testShotsGlassSurfaces, testScreenshotBugs, testShotsNowPlaying, testShotsHomeScrolled, testShotsPullToSearch, testShotsCantPlay. The task's list has no group for the screenshot tests, so I add one |
| `PageShotsUITests.swift` | `PageShotsUITests` | testShotsLibraryPages, testShotsLibraryTabs, testShotsSettings, testShotsSearch, testCopyScreens (split from Shots to keep the file under 500 lines) |

That is 55 tests, every name kept.

Task 373 (in QA) adds one more UI test to `CoralUITests.swift`: Up next starts after the playing track, the
last-track line, and repeat. Its test belongs in `PlaybackUITests.swift`.
- If 373 merges first: I rebase on it and move its test into `PlaybackUITests.swift` with its name kept. Its sleeps
  become waits like the rest. The count is then 56, and the three runs include it.
- If this task merges first: 373 adds its test to `PlaybackUITests.swift`, on `CoralUITestCase`, with no sleeps.
  I say so on the PR.
 Each file stays under 500 lines (`docs/ios-code-rules.md`); if one grows past it,
it splits again by feature (for example `NowPlayingUITests`). `TestLibrary.swift`'s `extension CoralUITests`
(albumToPlay, albumArtist) becomes `extension CoralUITestCase`. `RatingUITests`, `RatingDesignUITests` and
`StalledServerUITests` keep their own classes and files. `xcodegen generate` after adding the files.

Test ids change from `CoralUITests/CoralUITests/<test>` to `CoralUITests/<Class>/<test>`, so CI changes:
- `.github/workflows/ios.yml`: `SMOKE_TESTS` lists `Class/test`
  (`SignInUITests/testWrongPasswordShowsError`, `SignInUITests/testStaleTokenRefreshes`,
  `DownloadsUITests/testDownloadAlbum`, `DownloadsUITests/testDownloadedOnlyFilter`,
  `PlaylistsUITests/testPlaylistFlow`, `PlaybackUITests/testTrackRadio`), and the run step passes
  `-only-testing:CoralUITests/$t`.
- `scripts/ci-smoke-tests.sh`: its `downloads` list uses the same `Class/test` names.
- `docs/ios-code-rules.md` line 74 ("not in `CoralUITests.swift`") and `README.md`'s UI test section name the base
  file and the feature files.

## How I test it

The server is the `coral` service (`$KIRUNA_SERVICE_CORAL_URL`, real music) through `scripts/test-server.sh`, with
`CORAL_TEST_MPV_AO=null`. I also pass `CORAL_TEST_ALBUM` and `CORAL_TEST_DEBUG_ALBUM` (an album from the server) so
the shot tests that need them run, and `CORAL_TEST_SHOTS` so every test writes its screenshots.

1. **Before.** `kiruna-main-checkout`, build for testing, run all UI tests there. Record each test's time from the
   xcresult (`kiruna-xcresulttool`) and which pass, fail or skip on main.
2. **After.** The same run on the branch, three times in a row. Every test that passes or skips on main passes or
   skips the same way. A test that fails on main gets fixed if the failure is a sleep that was too short, else it
   is listed in the PR.

   Found while building it: on this server main fails 15 of the 59 UI tests, none of them for a sleep. The task's
   done line is "every UI test passes", so the tests are fixed (test code only):
   - A row the lazy list hasn't drawn yet (the album's last track, Autoplay under a 27-track Up next): scroll to it.
   - The Account sheet has no Dark button any more: Appearance › Dark.
   - Offline Playlists starts on Downloaded only: check New playlist in place of the library rows.
   - The screenshot tests expected a session left by an earlier run (CORAL_TEST_NO_RESET=1): they sign in when it
     isn't set (`signInForShots`). Play no longer opens Now playing: they open it from the mini player. The EPs
     chip shows only when the artist has EPs.
   - RatingUITests split a row's label at its first comma: it takes the pick's title from Now playing.
     RatingDesignUITests makes its shot folder.
   - The tests for the old scratch library's albums (Summer Sampler, Glass Hours) skip when the library hasn't got
     them (`TestLibrary.requireAlbums`), as the Coral Test Artist tests already do.
   The Rating tests need an album whose first track has recommendations: `CORAL_DESIGN_ALBUM` is Sublimation
   (Deluxe Edition) on the coral service.

   XCTest's `waitForExistence` and predicate expectations check first after about a second, so every wait cost a
   second even when the element was there. `waitUntil`, `appears(within:)` and `disappears(within:)` check every
   0.1 s and replace them in `CoralUITests/`. Faster waits showed two taps that came too early: a tap while Now
   playing or a page still slides in is lost, and an album page's download circle and track menus do nothing until
   the album's tracks have loaded (Play shows before, from the library list). `openNowPlaying` settles, and
   `openAlbum` waits for the first track row ("1, <title>, 4:38") and settles (CI's testDownloadAlbum).
3. **Time.** The PR gives the suite's total time and each class's time, before and after.
4. **Nothing looks different.**
   - The before and after runs write the same screenshot names. I put pairs side by side (Home, an album, Now
     playing, Settings, Downloads, offline) and check that they show the same screens. Pixels differ only where the
     content changes by itself (playback time, the cover that plays).
   - The app changes are DEBUG-only or an accessibility identifier. A `#Preview` of a changed view, before and
     after, rendered on the simulator, shows it unchanged.
   - No performance change, so no Time Profiler numbers. The image count runs only in DEBUG under UI tests.
5. `grep -rn 'sleep(' src/clients/Coral.iOS/CoralUITests` finds nothing.

The test server's token lasts one hour, and the full suite may run longer. I run the suite in parts (a few classes
each, `-only-testing:CoralUITests/<Class>`) with a new token per part, and add up the times. Main has one class,
so there I split by `-only-testing` lists of test names with the same grouping.

## Open questions

- **testPlayOn** needs the fake Play on device (`CORAL_TEST_FAKE_DIR`). Nothing in the repo starts it, so it skips
  before and after. Its code has no sleeps, so it only moves to `PlayOnUITests.swift`.
- **testStaleTokenRefreshes** needs `CORAL_TEST_PASSWORD`. The test server has no password, so it skips here. It has
  no sleeps either; CI still runs it.
- **Mid-transition shots** (`next-in-place-100ms`, `more-like-this-tap-mid`) were taken 100 and 200 ms after a tap.
  With no sleep they are taken as soon as the tap returns. They are for looking at only. I keep their names.
- **The images hook** is the one real app addition. If you would rather have no app change, `settle()` can wait on
  the frames only, and the shot tests may then catch a cover mid-fade on a slow load.
