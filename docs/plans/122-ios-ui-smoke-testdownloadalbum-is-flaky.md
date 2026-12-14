# 122: iOS UI smoke, testDownloadAlbum is flaky

## Goal

The ui-smoke job in `.github/workflows/ios.yml` should pass on the first try on PRs that don't touch iOS. The
smoke tests should wait for real conditions (an element, a state, a server answer) instead of `sleep()` and short
timeouts. The app only changes if a flake turns out to be a real app bug, and then this plan says so first.

## What CI shows

Failure annotations of the ios.yml runs on 2026-12-14 (public API; the job logs and the xcresult artifact need a
GitHub login, so the trees and screenshots of the failures aren't readable here):

| Run (attempt) | Test | Failure |
|---|---|---|
| 49203430677 (1) | testDownloadAlbum | XCTAssertTrue failed (1321 field / 1329 album page) |
| 49204998703 (1) | testDownloadAlbum | XCTAssertTrue failed |
| 49204998703 (2) | testPlaylistFlow | XCTAssertTrue failed (1180, album in search) |
| 49232548715 (1) | testDownloadAlbum | no tappable "Search" button |
| 49233942591 (main) | (sign-in) | hub did not appear |
| 49235097171 (1) | (sign-in) | library did not load |

What the code says about it:

- **testDownloadAlbum runs first.** xcodebuild runs the smoke set in name order: testDownloadAlbum,
  testPlaylistFlow, testRound83, testStaleTokenRefreshes, testWrongPasswordShowsError. So it gets the freshly
  booted simulator (first app launch, first keyboard, the Save Password prompt) and the server just after its
  first scan. That is why it flakes most, not anything about downloads. testPlaylistFlow, second in line,
  flakes next most often.
- **Every failure comes before the download.** Sign-in, the hub, the Search tab, the search result and the
  album page fail. The 120 s wait for the download to finish has not failed once.
- **signIn() only knows two outcomes.** It waits 90 s for the hub or the wrong-password text. A lost tap on
  Sign in, or a timeout or connection error (the app's requests give up after 15 s, `CoralAPI.swift:121`), waits
  out the whole 90 s and then fails as "hub did not appear".
- **"Recently added" gets 20 s.** If the first library load fails or is slow, nothing in the test retries or
  explains it. Still to check: does the hub retry a failed first load by itself? If it doesn't, that's an app
  bug (a real user on a slow server would see an empty hub until they leave and come back).
- **Search.** The search field gets 5 s after the Search tap. A tap that lands while the tab bar or the
  keyboard is still animating does nothing, and nothing taps again. The search runs once per query, after a
  220 ms debounce (`SearchView.swift:429`). If that request fails, the view shows the error and never retries,
  so the 10 s wait for the album can't succeed. The server's FTS tables fill in the same scan transaction, so
  "index not warm" most likely means the first, slow EF query. The repro will confirm this.
- **sleep() calls hide the real waits.** testDownloadAlbum sleeps before the download sheet's confirm button
  and taps it without checking that it's there. testPlaylistFlow has about 15 sleeps.
- **ci-server.sh** waits only until the fixture album shows in `/api/albums/all`. It doesn't wait for the scan
  to end, and it never sends a search, so the app's first search is the server's first search.

## What changes

1. **Reproduce first.** Run the CI setup on this Mac: `ci-server.sh` on a free port with its own folder, a fresh
   simulator for each round, the five smoke tests in CI order, and screenshots on. Repeat until it fails, and keep
   the tree and screenshots of each failure. The fixes below are the likely ones; the repro decides which are
   needed.
2. **Test helpers in `CoralUITests.swift`** that wait for real conditions:
   - `signIn()`: after Sign in, wait for the hub, the wrong-password text, or any other sign-in error. Retype only
     on the wrong-password error. Tap Sign in again if it is still enabled and nothing happened (a lost tap).
     Fail with the error text the app shows.
   - `waitForHub()`: once signed in, dismiss Save Password wherever it shows (the app's tree or SpringBoard), wait
     for the keyboard to go away, then for "Recently added" and a hittable Search tab. If the hub shows an error
     instead, fail with that text.
   - `openSearch()`: tap Search until the search field exists, within one deadline.
   - `searchResult(name)`: enter the query, then wait for the album row. If the app shows a search error, enter
     the query again. The deadline is long enough for a cold server (about 30 s).
   - `openAlbum(name)`: tap the result, then wait for the album page's Play button or download circle.
3. **testDownloadAlbum** uses those helpers. It waits for the download sheet's `download-confirm` button before
   tapping it, then for the "Downloaded. Remove …" state (120 s stays). Screenshots are taken once the state they
   show is on screen, not after a sleep.
4. **testPlaylistFlow and testRound83** (also in the smoke set) use the same helpers. testPlaylistFlow's sleeps
   become waits for the element the next step needs.
5. **`scripts/ci-server.sh`** also waits for the scan to finish (if the API reports that), then sends one search
   for the fixture album and one album request. The app then never meets a cold server.
6. **The app**, only if the repro shows a real bug. The likely candidate: the hub doesn't retry a failed first
   library load. If so, I fix it in the app and say so in the PR. A search that fails with an error and needs
   retyping is how the app works now; the test copes with it rather than changing it.

## Files

- `src/clients/Coral.iOS/CoralUITests/CoralUITests.swift`: the helpers, testDownloadAlbum,
  testPlaylistFlow and testRound83.
- `src/clients/Coral.iOS/scripts/ci-server.sh`: the warm-up.
- Maybe `src/clients/Coral.iOS/Coral/UI/HubView.swift` or `Coral/App/AppModel.swift`, only for an app bug the
  repro finds.
- `.github/workflows/ios.yml`: no change planned.

## How I'll test it

- Build with `kiruna-xcodebuild build-for-testing`.
- Start the server with `ci-server.sh` on a free port (not 5031 or 5035 on this Mac) and a data folder under the
  task folder. Stop it by PID afterwards.
- Run the five smoke tests with `kiruna-xcodebuild test-without-building` the way CI does, at least 5 rounds,
  each on a freshly erased simulator (`kiruna-simctl erase`) so every round gets the first-launch conditions.
  Before the fix, to find the failures; after it, to show 5 green rounds in a row. I'll report the pass count
  per round.
- To mimic a slow runner, at least one round with the server under load (for example, a rescan started just
  before the tests).

## Open questions

- I can't read the CI job logs or the xcresult artifact without a GitHub login, so the exact trees of the CI
  failures are unknown. If the local repro won't fail, I'll make the changes above from the code alone and say so.
- Does the API expose "scan finished" (scan progress endpoint or websocket)? If not, ci-server.sh only does the
  warm-up requests.
- Should a later PR also print the failing test's tree into the annotations, so the next flake can be read
  without a login? Not in this task unless you want it.

## Results (implementation)

- **The server isn't the slow part.** A local `ci-server.sh` run took 5 s, including the new warm-up. Once warm,
  sign-in, the album list, artists, search and scan status each answer in under 10 ms. Inference skips the
  20 s tones ("track too short"), so the server does no background work while the tests run. Downloading the
  album at original quality takes 0.02 s per track. So the CI flakes come from the test side: a freshly booted
  simulator and the first app launch, dropped keys, taps that land during transitions, and the Save Password
  prompt. The tests now wait for all of those.
- **No app bug found.** Home already shows the error and Try again when the first library load fails
  (R16HomeLoadError). The search view showing the error until the query changes is how it's designed. The tests
  now handle both.
- **Simulator runs** (once kiruna-xcodebuild and kiruna-simctl could leave the sandbox). These are the five
  smoke tests in CI order, on the task's iPhone simulator (iOS 27.2). Each round starts with a cold-booted
  simulator, because xcodebuild shuts it down after a run, and a fresh `ci-server.sh` server. `simctl erase` isn't
  among the subcommands the wrapper allows, so the app's `-uitest-reset` is the only reset between rounds.
  - Reproduction (pre-fix tests and the old ci-server.sh): no failure in 2 rounds, one of them with 12 busy
    loops on the Mac's 8 cores. This Mac is much faster than the CI runner, so the CI flake didn't reproduce
    here.
  - After the fix: 5 of 5 rounds green, 25 of 25 tests. Round 1 ran with the 12 busy loops and a library rescan
    started just before the tests. No retry path fired in any round (no lost sign-in tap, no Home Try again, no
    repeated search or album tap): on this Mac the waits only ever wait.
  - The first post-fix run found a mistake of mine: testPlaylistFlow's Add music predicate used labels from
    another sheet. It now uses the sheet's real labels ("Add <title>", "<title>, added").
- **Error text in failures.** Sign-in's error line and Home's load error now carry the accessibility identifiers
  `signin-error` and `library-error` (`SignInView.swift`, `HubView.swift`). Nothing on screen changes. signIn()
  and waitForHub() put that text in the failure message, so a CI annotation says what the app showed.
