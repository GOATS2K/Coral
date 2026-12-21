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

`ImageStore` already has `countLimit = 400`. The other dynamic providers in the app pick between fixed colours.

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
- **DEBUG counter**: `CoverColors.searchCount` (inside `#if DEBUG`) counts calls to the two lightness searches and
  `playingLight`. The perf run below logs it. It shows where searches run.

No screen, copy, endpoint or name the user sees changes.

## Files

- `Coral/UI/Theme.swift`: `Palette.wash`, `progress`, `eqSecondary`, the `Accent` accessors and the DEBUG counter.
- `Coral/UI/NowPlayingView.swift`: `Wash` reads `Accent`. `ProgressBar.coral` uses `accent.progress`.
  The `Wash` call sites drop `colors:`.
- `Coral/UI/QueueView.swift`, `EqualizerView.swift`, `LibraryPages.swift`, `CollectionPages.swift`,
  `PlaylistViews.swift`: the `Wash` call sites. `EqColor.secondary`.
- `Coral/UI/Images.swift`: `GlowStore` has one cache with a limit.
- `Coral/App/Lighting.swift`, new `Coral/App/CoverColorCache.swift`: the cover colour cache with a limit.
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
- **Memory**: the cache sizes logged (DEBUG) after opening 40 or more albums, before and after. Before, they grow
  with each cover. After, they stop at the limits.
- **Looks unchanged**: simulator screenshots against `$KIRUNA_SERVICE_CORAL_URL` (`scripts/test-server.sh`), before
  and after, dark and light: an album page, an artist page, a playlist page, Now playing (with the progress bar),
  Queue and Equalizer. I compare them pixel by pixel. The existing `#Preview`s of `Wash`, Now playing and the
  Equalizer, and the `ShotCases`, render the same before and after.

## Design

No new or changed screens. Every screen must look the same, and the screenshots above show it.

## Open questions

- The limits (64 glows, 256 cover colours) are my pick. The glow limit is about 6 MB. The colour cache costs almost
  nothing, but it now has a limit as the task asks.
- `Accent.hsl(_:_:)` (the empty playlist's field) still builds a fixed `Color` on each read. It has no search and no
  provider, so it stays.
- `Accent` and `CoverColors` stay in `UI/Theme.swift`. Moving them to `Coral/App` is a pure move. It can come with
  this task if wanted.
