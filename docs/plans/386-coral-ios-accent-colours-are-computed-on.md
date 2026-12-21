# 386 Coral.iOS: Accent colours are computed once per cover, and the glow cache has a limit

## Goal

No lightness search (`CoverColors.lightness(_:_:atMost:)` / `atLeast:`, the 30-step binary search, and the loop in
`Accent.playingLight`) runs while SwiftUI renders a view or resolves a colour. They run once, when the cover's
colours change. Every colour stays exactly the same. The image caches have limits, so memory stops growing with the
number of covers seen.

## Where main is now

Task 377 (merged) already moved most of the `Accent` colours into `Accent.Palette`. It is built once in
`set(colors:)`, and its dynamic providers only pick light or dark. What is still left of the review's findings:

1. **`Wash.body`** (`UI/NowPlayingView.swift:525`) calls `colors.washStops(light:page:)` on every render. In dark
   mode that is 3 binary searches per render, and in light mode outside the library pages too. Eight screens draw a
   Wash: Now playing, Queue, Equalizer, album, artist, discography, collection and playlist pages. Album and playlist
   pages render it again on every scroll step, through `OffsetReader`.
2. **The Now playing progress bar's `coral`** (`UI/NowPlayingView.swift:976`) is a new dynamic `UIColor` on every
   read. Its provider calls `accent.colors.accent(light: true)`, a binary search on every resolve in light mode.
   The bar redraws with the playback position.
3. **`EqColor.secondary(accent)`** (`UI/EqualizerView.swift:188`) builds a new `Color` on every read. Its provider
   reads `accent` and converts `accent.secondary` to a `UIColor` on each resolve. This has no search, but it breaks
   the rule "a provider only picks between colours that are already computed". It is used 8 times on the Equalizer.
4. **`GlowStore.cache`** (`UI/Images.swift:219`) is a dictionary that never evicts, next to the `NSCache` `memo`
   that holds the same images. `memo` has no limit either.
5. **The cover colour cache** is now `Lighting.cache: [URL: CoverColors]` (`App/Lighting.swift:21`). It moved there
   from `Accent.cache` in 377, and it still only grows.

`ImageStore` has `countLimit = 400` and no byte limit. One decoded 1200 × 1200 cover is about 5.5 MB, so it can hold
about 2 GB: the memory run below shows the app growing about 9 MB per album. The other dynamic providers in the app
pick between fixed colours.

## What changes

- **`Accent.Palette`** (`UI/Theme.swift`) gets three more things, all computed in `init` from the same functions as
  today:
  - `wash`: the gradient stops for the 4 cases (light/dark × `page`), as `[Gradient.Stop]`. They are built from
    `washStops(light:page:)`, so the values are the same.
  - `progress`: `pick(c.accent(light: true), #FF8A7F)`.
  - `eqSecondary`: `pick(#4F5A67, c.secondary(light: false))`.
  - `Accent` reads them as `accent.washStops(light:page:)`, `accent.progress` and `accent.eqSecondary`.
- **`Wash`** reads the `Accent` from the environment and takes its stops from `accent.washStops(light:page:)`. Its
  `colors:` parameter goes away. All 8 call sites pass `accent.colors` of the environment's `Accent` today, so they
  only drop that argument. The animation still keys on `accent.colors`.
- **`ProgressBar.coral`** becomes `accent.progress`. **`EqColor.secondary(accent)`** returns `accent.eqSecondary`.
- **`GlowStore`**: the `cache` dictionary goes. `glow(_:brightness:)` checks `memo` and writes to `memo` only. `memo`
  gets `countLimit = 64`. One glow is 156 × 156 px, about 100 KB, so the cache holds at most about 6 MB.
- **`Lighting.cache`** becomes a `CoverColorCache` with a limit of 256 covers. It drops the cover used longest ago
  when it is full. It is a small plain type in `Coral/App/CoverColorCache.swift` with its own unit tests. A dropped
  cover is extracted again from `ImageStore` the next time it lights the screen.
- **`ImageStore`** (`UI/Images.swift`) keeps `countLimit = 400` and gets `totalCostLimit = 64 MB`. Each cover is
  stored with its decoded size as the cost: width × height × 4 × scale² (`ImageStore.cost`). A cover pushed out loads
  again from the disk cache (URLCache or the pinned file) the next time it shows. Nothing on screen changes.
  `ImageStoreTests` checks the cost and that the cache stays under its byte limit. (Asked by the user during review.)
- **DEBUG counter**: `CoverColors.searchCount` (inside `#if DEBUG`) counts calls to the two lightness searches and
  `playingLight`. With `CORAL_DEBUG_SEARCH_LOG` set, `MainThreadMeter` logs it twice a second. It shows where
  searches run.
- **Wash shots**: a new `WashDesign` board (`Coral/UI/WashDesign.swift`, `#Preview`s and a `wash` shot case) shows
  the Wash and the accent colours on it for five covers, Now playing's and the library pages'. A new
  `\.dotGridPhase` environment value (`UI/DotGrid.swift`) holds every dot grid below it at one phase, so two runs
  of the board give the same pixels.

No screen, copy, endpoint or name the user sees changes.

## Files

- `Coral/UI/Theme.swift`: `Palette.wash`, `progress`, `eqSecondary`, the `Accent` accessors and the DEBUG counter.
- `Coral/UI/NowPlayingView.swift`: `Wash` reads `Accent`. `ProgressBar.coral` uses `accent.progress`.
  The `Wash` call sites drop `colors:`.
- `Coral/UI/QueueView.swift`, `EqualizerView.swift`, `LibraryPages.swift`, `CollectionPages.swift`,
  `PlaylistViews.swift`: the `Wash` call sites. `EqColor.secondary`.
- `Coral/UI/Images.swift`: `GlowStore` has one cache with a limit.
- `Coral/App/Lighting.swift`, new `Coral/App/CoverColorCache.swift`: the cover colour cache with a limit.
- `Coral/UI/WashDesign.swift` (new), `Coral/UI/DotGrid.swift` (`dotGridPhase`), `CoralTests/Shots/ShotCases.swift`
  (`wash`).
- `Coral/App/MainThreadMeter.swift`: the DEBUG search and cache logs. New `Coral/App/CacheStats.swift` (DEBUG only):
  the glow and cover colour counts, the app's footprint, and limit overrides for a small library
  (`CORAL_DEBUG_GLOW_LIMIT`, `CORAL_DEBUG_COLOR_LIMIT`).
- `CoralUITests/NavigationPerfUITests.swift`: `testScrollAlbumAndChangeTracks` and `testOpenEveryAlbum`, skipped
  unless `CORAL_TEST_PERF=1`. `CoralUITests/TestLibrary.swift`: `albumNames`.
- `CoralTests/AccentColorTests.swift` (new): the colour test. `CoralTests/CoverColorCacheTests.swift` (new).
- `project.yml` stays the same. I run `xcodegen generate` for the new files.

## Tests

- **Colour test** (`AccentColorTests`). It holds a frozen copy of main's formulas: each old dynamic provider,
  `washStops` and the progress and Equalizer colours. Over every hue 0…359, at saturations 0, 0.3, 0.6 and 1, it
  resolves each `Accent` colour and each wash stop in a light and a dark `UITraitCollection`. It checks that the RGBA
  components are equal to main's, with no tolerance. Wash stop locations must be equal too.
- **No search on resolve**: in the same test, after an `Accent` is set, resolving all its colours and wash stops
  many times leaves `CoverColors.searchCount` unchanged.
- **Cache limits**: `CoverColorCacheTests` checks the limit, that the cover used longest ago goes first, and that a
  read keeps a cover. A `GlowStore` test checks `memo.countLimit`.
- The existing unit tests (`NavigationLightingTests` and the others) and `ViewShots` pass. `scripts/ci-smoke-tests.sh`
  picks the UI tests to run.

## Proof

- **Main-thread numbers**, before (`kiruna-main-checkout`) and after, Release build with
  `SWIFT_ACTIVE_COMPILATION_CONDITIONS=DEBUG`, as in task 377:
  - First I try `sample` on the simulator's app process. The sandbox blocked it in 377 (gap
    `host-sandbox-blocks-sample`). If it is still blocked, I use 377's `MainThreadMeter`
    (`CORAL_DEBUG_MAIN_THREAD_LOG`) and log `searchCount` next to it.
  - The run: a UI test in `NavigationPerfUITests` (skipped unless `CORAL_TEST_PERF=1`), against the coral service.
    It plays an album, opens it, scrolls the album page up and down, opens Now playing, and skips tracks.
  - Before: searches per second while scrolling, and per track change. After: searches only at a cover change
    (about 20 per change, in `set(colors:)`), none while scrolling. Main-thread ms per second while scrolling and
    per track change, before and after.
- **Memory**: `testOpenEveryAlbum` opens every album on the Albums tab, one after another. With
  `CORAL_DEBUG_CACHE_LOG` the app logs its footprint, the glows and the cover colours it holds once a second.
  The coral library has 31 albums, fewer than the 40 the task's review asked for and fewer than the limits
  (64 glows, 256 colours). So a third run sets lower limits (16 glows, 8 colours) to show the caches stop there.
- **Looks unchanged**: simulator screenshots against `$KIRUNA_SERVICE_CORAL_URL` (`scripts/test-server.sh`), before
  and after, dark and light: an album page, an artist page, a playlist page (`testOpenEveryAlbum` with
  `CORAL_TEST_PLAYLIST`), Now playing (with the progress bar), Queue and Equalizer. I compare them pixel by pixel. The existing `#Preview`s of `Wash`, Now playing and the
  Equalizer, and the `ShotCases`, render the same before and after.

## Design

No new or changed screens. Every screen must look the same, and the screenshots above show it.

## Open questions

- The limits (64 glows, 256 cover colours) are my pick. The glow limit is about 6 MB. The colour cache costs almost
  nothing, but it now has a limit as the task asks.
- `ImageStore`'s 64 MB is the user's pick. Covers past it decode again from disk when they come back on screen.
- `Accent.hsl(_:_:)` (the empty playlist's field) still builds a fixed `Color` on each read. It has no search and no
  provider, so it stays.
- `Accent` and `CoverColors` stay in `UI/Theme.swift`. Moving them to `Coral/App` is a pure move. It can come with
  this task if wanted.

## Results

Simulator (iPhone, iOS 27.2), the coral service, Release build with `SWIFT_ACTIVE_COMPILATION_CONDITIONS=DEBUG`.
Before is main (0fdd9236) with only the DEBUG counter, the search log and the perf test added.

**`sample`.** Not tried again: the host sandbox still blocks it (gap `host-sandbox-blocks-sample`). The numbers come
from `MainThreadMeter` and the search counter.

**Searches** (`testScrollAlbumAndChangeTracks`, 8 rounds: scroll the album page up and down, then 8 skips on Now
playing):

| | Scroll the album page, before | after | 8 track changes, before | after |
|---|---|---|---|---|
| Dark | 5,439 searches (122/s) | 0 | 0 | 0 |
| Light | 4,878 searches (113/s) | 0 | 0 | 0 |

After the change, all 152 searches of the run happen in `Accent.set(colors:)`, at a cover change.

**Main-thread CPU** in the same windows: dark scroll 295 → 296 ms/s, light scroll 275 → 274 ms/s, skips 636 → 670
and 629 → 665 ms/s. The UI test's own queries and the scroll's layout fill these windows, so the change is inside the
noise. One search costs about 5 µs on this Mac's simulator (Release), and one dark page Wash about 16 µs. So the
removed searches were about 25 ms in a 44 s scroll here. On a phone they cost a few times more.

**Memory.** `testOpenEveryAlbum` on the coral service (31 albums), Debug build, dark. Before is main at 0fdd9236 with the
same DEBUG hooks. After is this branch, which by then had main's #240 and #245 merged in. Footprint, glows held and
cover colours held, read after album 10, 20 and 31:

| Run | After 10 albums | After 20 | After 31 |
|---|---|---|---|
| Before, run 1 | 146 MB, 18 glows, 9 colours | 216 MB, 39, 20 | 369 MB, 61, 31 |
| Before, run 2 | 124 MB, 17, 9 | 209 MB, 37, 19 | 360 MB, 59, 30 |
| After, run 1 | 129 MB, 17, 9 | 211 MB, 37, 19 | 372 MB, 61, 31 |
| After, run 2 | 124 MB, 17, 9 | 193 MB, 37, 19 | 332 MB, 59, 30 |
| After, limits 16 and 8 | 137 MB, 16, 8 | 212 MB, 16, 8 | 351 MB, 16, 8 |
| After, with `ImageStore`'s 64 MB limit | 148 MB, 19, 10 | 177 MB, 39, 20 | 184 MB, 59, 30 |

- Before, both caches grow by one or two entries with each album, with no end. After, they stop at their limits:
  16 glows and 8 colours in the third run. With the real limits (64 and 256) this library stays under them.
- Without a byte limit on `ImageStore`, the footprint grew by about 9 MB per album in every run, also when the glow
  cache stopped at 16. The glows (about 100 KB each) were not what made memory grow. `ImageStore`'s decoded covers
  were: with its 64 MB limit the footprint levels off at about 175–190 MB after 15 albums (peak 193 MB, before 370 MB)
  and stays there.
- The playlist page after the run (its covers load again from disk) matches the run without the limit: mean pixel
  difference 0.24 of 255.

**Looks.**
- ViewShots before and after, light and dark: `wash`, `now-playing`, `track-details` and `lighting-hidden-tab` (dark)
  are the same bytes. `up-next-before` differs only in the animated playing bars, and `lighting-hidden-tab` (light)
  only in the loading spinners. Both change with time.
- Playlist page ("Late Night", 5 tracks of Liquid Swords), light and dark: mean pixel difference 0.15 and 0.14 of 255.
- Real server (`DotGridUITests` walk, Liquid Swords): album, artist, second album, Now playing, Queue, Equalizer and
  back to the album, dark and light. Mean pixel difference 0.03 to 0.11 of 255, from the breathing dot grid and the
  playback time. Home differs because its "Not played yet" row changed between the runs.

**Tests.** All 190 unit tests pass (`AccentColorTests` checks 1,800 colour sets with no tolerance; changing one
colour by 1/255 fails it). The smoke UI tests pass on the coral service (`testDownloadAlbum` failed once with
"signed out" at launch and passed on a rerun; `testStaleTokenRefreshes` and `testTrackRadio` skip there).
