# 381 Coral.iOS: compute the A–Z index and artist groups once

## Goal

The Artists tab's letters and groups are built once, when their inputs change, and view bodies only read them.

Today two bodies fold every artist name (`String.folding(options:locale:)`) on each redraw:
- `HubView.pages` (`UI/HubView.swift:92`) calls `ArtistsPage.letters(app.artists)` for the rail.
- `ArtistsPage.body` (`UI/LibraryTabs.swift:19-24`) filters for Downloaded only, reverses for Z to A, runs
  `Dictionary(grouping:)` over all artists and builds the letters again.

Done when: the letters and groups are computed when the artist list or the downloaded artists change. Sort (Z to A)
and Downloaded only pick a computed result and do no work over the artists. No screen looks different.

## What changes

### A new model: `ArtistIndex` (`Coral/App/ArtistIndex.swift`)

The code rules say a new domain gets its own model and models stay out of `Coral/UI`, so this does not grow `AppModel`.

- `struct ArtistGroups: Equatable` holds `letters: [String]` (A–Z then #, only letters with artists) and
  `groups: [String: [LibraryArtist]]` (each group in the list's A to Z order).
  - `static func letter(_ name: String) -> String` moves here from `ArtistsPage.letter`, unchanged.
    `CollectionPages.swift:326,345` (the Songs index) call it here.
  - `static func build(_ artists: [LibraryArtist]) -> ArtistGroups` folds each name once.
  - `func keeping(_ ids: Set<String>) -> ArtistGroups` filters the already-made groups to those ids and drops empty
    letters, with no folding.
- `@MainActor @Observable final class ArtistIndex`:
  - `private(set) var all: ArtistGroups`: set by `update(artists:)`.
  - `func downloaded(_ ids: Set<String>) -> ArtistGroups`: built from `all` the first time it is asked for a set, and
    kept (`@ObservationIgnored`) until the set or the artists change. A redraw with the same set is one set compare.
  - DEBUG `builds` counter for tests (as `Downloads.cacheBuilds`).
- `AppModel` owns one: `let artistIndex = ArtistIndex()`. `artists`' `didSet` calls `artistIndex.update(artists:)`
  (it is set in three places: the library load, `signOut`, and the rebuild at `AppModel.swift:469`).

### Views only read

- `HubView.pages`: `LetterIndex(letters: app.artistIndex.all.letters)`. Same letters as today (all artists, A to Z).
- `ArtistsPage.body`:
  - `let shown = downloadedOnly ? app.artistIndex.downloaded(app.downloadedArtistIds) : app.artistIndex.all`
  - Z to A reads `shown.letters.reversed()` and `(shown.groups[l] ?? []).reversed()`. These are lazy views, so no
    copy. Today's code reverses the list and then groups it, which gives the same order.
  - The empty checks and the jump logic stay as they are and read `shown`.
- `ArtistsPage.letters(_:)` and `ArtistsPage.letter(_:)` go away.
- `ArtistListRow` read its picture through `app.artistCover(id)`, a search over all artists for each row. It reads
  `artist.cover` (a new `LibraryArtist.cover`, which `artistCover` uses too). Found while building; same body rule.

### Fake data for previews

- DEBUG `AppModel.design(artists:)` sets `artists` (and so the index) for previews and shots. Downloaded artists come
  from the existing `downloads.design(items:onDisk:…)`.

## Files

- `Coral/App/ArtistIndex.swift` (new), `Coral/App/AppModel.swift`
- `Coral/UI/LibraryTabs.swift`, `Coral/UI/HubView.swift`, `Coral/UI/CollectionPages.swift`
- `Coral/UI/ArtistsDesign.swift` (new): `#Preview`s with fake artists
- `CoralTests/ArtistIndexTests.swift` (new), `CoralTests/Shots/ShotCases.swift`
- `xcodegen generate` after adding files

## Copy

No copy changes. Every label stays as it is ("Nothing downloaded yet", "Show all artists", the sort menu).

## How I test it

- **Unit tests** (`ArtistIndexTests`, fake artists, no server):
  - Letters and groups: "Émilie" goes to E, "ölaf" to O, "2Pac" and "!!!" to #. Letters come A–Z then #, only
    letters with artists.
  - `downloaded(ids)` keeps only those artists and drops empty letters. An empty set gives no letters.
  - Results match the old code's results for the same input, A to Z and Z to A (the old functions copied into the test).
  - Builds: reading `all` and asking `downloaded` twice with the same set builds once. New artists or a new set
    builds again.
  - Speed: an XCTest `measure` of `build` over 5,000 fake artists, and of a body-style read, to show the read costs
    nothing next to the build.
- **Previews and shots** (fake data): Artists A to Z, Z to A, Downloaded only, and Downloaded only with nothing
  downloaded. Each as a `#Preview` and a `ShotCases` case (`artists-a-z`, `artists-z-a`, `artists-downloaded`,
  `artists-nothing-downloaded`), shot in light and dark with `ViewShots`.
- **Simulator screenshots** against `$KIRUNA_SERVICE_CORAL_URL` (`scripts/test-server.sh`): the Artists tab A to Z, Z
  to A, after a jump on the rail, and with Downloaded only, before (`kiruna-main-checkout`) and after. They should
  match. A local UI test drives the taps; it is not committed.
- **Main-thread numbers**, before (`kiruna-main-checkout`) and after, driven by `-perf-navigate` (open an artist and
  back, 20 times, as in task 377):
  - The build: Release (optimised) with `SWIFT_ACTIVE_COMPILATION_CONDITIONS=DEBUG`, because `-perf-navigate`
    (`PerfNavigation` in `MainThreadMeter.swift`) is under `#if DEBUG`. The same build settings for before and after,
    and for both methods below.
  - First try `sample <pid> 10` on the app in the simulator while `-perf-navigate` runs, and read the main thread's
    samples in `ArtistsPage.body`, `HubView.pages` and `String.folding`, before and after.
  - Only if `sample` is blocked (the open gap host-sandbox-blocks-sample), fall back to `MainThreadMeter`
    (`CORAL_DEBUG_MAIN_THREAD_LOG`) and `scripts/perf-report.py` on that same build, in ms per push and pop.
  - The PR says which method gave the numbers, the error if `sample` was blocked, and that the Release build had the
    DEBUG flag for the driver.
  - The coral library has 337 artists, far fewer than saturn's, so the saving there is small. The unit test's timing
    of a 5,000-artist build gives the cost that leaves each redraw.
- **Existing tests**: `LibraryUITests`, `OfflineUITests` (Artists with Downloaded only) and what `scripts/ci-smoke-tests.sh`
  picks. Nothing in `CoralUITests` changes.

## Open questions

- **NavigationPerfUITests** (from the review note): that file came with task 377 and is on main now. This task does
  not add or change it. I use the in-app `-perf-navigate` driver for the numbers.
- **`app.downloadedArtistIds` still redraws `ArtistsPage`** on every download status change while Downloaded only is
  on, as it does today. After this change such a redraw is one set compare and no folding. Keeping hidden tabs from
  following download progress is assumed to be its own task (the open question in 377's plan).
- `AlbumsPage.body` sorts and filters albums the same way. Assumed out of scope; it can use the same pattern later.

## Results

- **Main-thread numbers.** `sample` was blocked: "sample cannot examine process … because you do not have appropriate
  privileges". So the numbers come from `MainThreadMeter` and `scripts/perf-report.py`. Both builds were Release with
  `SWIFT_ACTIVE_COMPILATION_CONDITIONS=DEBUG` (for the `-perf-navigate` driver). Before is 0fdd9236; after is this
  branch, which also has main's #240 and #245 merged in (lock screen, background downloads). Each ran
  twice, 19 push and pop pairs each, on the coral service (337 artists), playing an album:

  | | Before | After |
  |---|---|---|
  | Push (open an artist), median | 119 / 128 ms | 120 / 127 ms |
  | Pop (back to Artists), median | 79 / 76 ms | 80 / 76 ms |

  The same within noise: 337 names fold in well under 1 ms. The cost grows with the artist count.
- **Cost that left each redraw**, from `ArtistIndexTests` on an optimised (Release) test build: building the groups
  for 5,000 artists takes 3.0 ms. The old body did that work about three times per redraw of the hub and page (rail
  letters, page groups, page letters). A body's read now takes about 0.1 µs.
- **Screens.** Simulator shots on the coral service, before (0fdd9236) and after, match: A to Z, Z to A, Downloaded only
  ("Nothing downloaded yet"), and a rail jump to M. ViewShots wrote the four new cases in light and dark.
- **Tests.** All 247 unit tests pass (1 skipped: ViewShots without CORAL_SHOTS). `LibraryUITests`, `OfflineUITests` and
  the CI smoke tests pass on the coral service, with skips for tests that need another library or a password.
  `testDownloadAlbum` found the sign-in screen once at launch, then passed on its own.

## CI: ui-smoke on 6eab5e7

- **Attempt 1:** the UI test runner crashed while preparing ("Test crashed with signal abrt while preparing to run
  tests"). No UI test ran. The unit tests passed.
- **Attempt 2:** `testTrackRadio` failed with "no tappable More options for First Tone". CI's tree at the failure
  shows Search with the Tracks chip on and only the paging spinner, 21 s after the tap, with no rows.
- **The row was never built.** The failure's tree (in the job log) has no "More options for First Tone" element at all,
  and no Index rail: Search has none. It shows the chips, then one "Loading" spinner at y 204, which is the Tracks
  list's paging spinner. So the Tracks list for "First Tone" had not loaded. This task's changes (ArtistIndex, the
  Artists page, the rail's letters, `ArtistGroups.letter` on the Songs index) are not on that screen.
- **What was wrong in Search's paging** (`SearchView.loadPage`, from before this task). Each chip list was loaded by a
  task keyed only by `page.offset`, and every new list starts at offset 0. A load for an older query (clearing "Short
  Tone" sends one for "Short Ton") could still write into the newer list. If it failed or was cancelled, it set
  `hasMore = false`. If it was answered late, it added its own rows. A new list at the same offset did not start a
  load of its own. On a slow runner this can leave the "First Tone" list without its first page.
- **Fix:** each `SearchPage` has its own `list` id. The load's task is keyed by list and offset. An answer for another
  list or offset is dropped (`SearchPage.take`), so it is never written into a newer list. A page with nothing to load
  stops its spinner. `SearchPageTests` covers this.
- **Not reproduced locally.** `testTrackRadio` passed 10 times on the branch before the fix: against `scripts/ci-server.sh`,
  with every search answer delayed 1.5 s, and with only the out-of-date "Short Ton" answer delayed 6 s. After the fix:
  all 251 unit tests and the CI smoke set (plus two Search tests) pass, and `testTrackRadio` passes 3 times more with
  slow search answers.
