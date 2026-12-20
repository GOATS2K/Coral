# 377 · Coral.iOS: opening a page rebuilds all four tabs

## Goal

A push or pop updates only the visible tab's stack and the views that show the new colour. Hidden tabs do not
re-evaluate. Main-thread time per transition is measured before and after on a Release build.

## Why it happens today

Three shared observations fan every navigation out to all tabs:

1. **One dictionary for all stacks.** `AppModel.paths: [Section: [Route]]` is a single observed property.
   - `RootView` reads it twice: in each stack's `Binding` and in `lightSource` (`app.path.count`). So every push or pop
     re-evaluates `RootView.body`: the `TabView`, all five `stack(s)` closures and their `navigationDestination`s.
   - Every page's `PageBar` calls `app.backTitle(r)`, which reads `app.path`. So each open page in every tab
     re-evaluates on any push in any tab.
2. **One `Accent` for the whole app.** An album, artist, discography or collection page calls `accent.lightPage(cover)`
   on appear. Popping to a hub root makes `relight()` light the playing track's cover. `Accent.colors` and
   `Accent.glow` then change, and every view that reads them re-evaluates. That covers all 4 `HubView` copies
   (`avatar`, pull indicator), `HomePage` (See all, whose body also filters the library), each tab's `AppBackground`
   and `CoverGlow`, the `DownloadPill`s and every page in every stack. `RootView` itself reads `accent.coral` for
   `.tint`, so it rebuilds the `TabView` a second time.
3. **New colour values on each read.** `accent.coral`, `litText` and the others build a new `Color(UIColor { … })` on
   every read, with HSL maths (and the `playingLight` loop) in the provider. Two reads are never equal. So `.tint` on
   the `TabView` looks changed to SwiftUI on every `RootView` pass, and every tab's environment is dirtied.

## What changes

### 1. One observable stack per tab (`App/Navigation.swift`, new)

- `@MainActor @Observable final class TabPath { var routes: [Route] }`, one per `Section` (search too).
- `AppModel.paths` becomes `let stacks: [Section: TabPath]`, a constant dictionary of objects. Reading
  `stacks[.home]!.routes` tracks only the Home stack.
- `app.path` stays as the visible tab's stack (`stacks[tab]!.routes`), for button actions and Now playing. Actions
  do not track, so their call sites stay as they are.
- `backTitle(r)` becomes `backTitle(r, in: section)` and reads only that tab's stack. The tab's section reaches
  its pages through a new environment value `\.tabSection`, set by the tab's stack. Five call sites change (`PageBar` in
  `LibraryPages`, `CollectionPages`, `PlaylistViews`).
- `signOut` resets each stack. `SearchView`'s move of its opened pages to the last tab, and `RatingDesign`'s DEBUG
  path, use `stacks`.

### 2. Each tab is its own view (`App/CoralApp.swift`)

- `stack(_:)` becomes `struct TabStackView: View { let section: Section }`. Its only input is the section, so a
  `RootView` pass skips its body. It binds `NavigationStack(path:)` to its own `TabPath`.
- `RootView` no longer reads `app.path`. The relight logic (`lightSource`, `relight()`, the Now playing close) moves
  into a small `LightingDriver` view in `RootView`'s background. Only that view re-evaluates on a push or pop.
- `.tint` reads a cached colour (step 4), so a colour change re-evaluates only the views that draw it.

### 3. Lighting writes only the visible tab (`App/Lighting.swift`, new)

- `Accent` stays the colour holder that views read (`@Environment(Accent.self)`, no change at ~80 read sites).
- A new `@MainActor @Observable final class Lighting` takes over what `Accent` does today: `light`, `lightPage`,
  `page`, `nextChange`, the cover-colour cache and the background colour extraction. It owns:
  - `chrome: Accent`: the tab bar tint, mini player, Now playing, Queue, Equalizer, sheets from `RootView` and the
    volume panel.
  - `tabs: [Section: Accent]`: one per tab, given to that tab's `TabStackView` with `.environment(_:)`.
  - `visible: Section`: kept equal to `app.tab` by the driver.
- A colour change writes `chrome` and `tabs[visible]` inside one `withAnimation` (the same 400 ms or the More like this
  600 ms). Hidden tabs keep their last colours and do not re-evaluate.
- A tab switch copies the current colours into the newly visible tab with the same animation. Only the tab coming on
  screen updates. The tab you leave stops following. This is what the screen shows today: the hidden tab's colour is
  never on screen.
- Pages call `lighting.lightPage(…, in: section)` in place of `accent.lightPage(…)`, with their own tab from
  `\.tabSection` (about 10 call sites in `LibraryPages`, `CollectionPages`, `PlaylistViews`). A page in a hidden tab
  (a reload, a favourite changed in Now playing) only saves its cover for when its tab is shown again.
  `NowPlayingView` sets `lighting.nextChange`.

### 4. Colours computed once per change (`UI/Theme.swift`)

- `Accent` stores the `Color`s it hands out (`coral`, `lit`, `litText`, `playingText`, `playingDots`, `playingBars`,
  `coralGlow`, `pageCoral`, `pageCoralGlow`, `onDarkGlass`, `secondary`) when its `CoverColors` change. The dynamic
  provider only picks the light or dark value. This follows the code rule that a provider only picks between
  computed colours.
- Two reads give the same `Color`, so an unchanged tint no longer dirties the environment.

### 5. Accent reads in small views (`UI/HubView.swift`)

- The account avatar, the pull indicator's ready circle and Home's See all become small views of their own. A colour
  change in the visible tab then redraws them and not `HubView`, `HomePage` or the section pages.

The look of every screen stays the same.

## Files

- New: `Coral/App/Navigation.swift`, `Coral/App/Lighting.swift` (then `xcodegen generate`).
- Changed: `Coral/App/AppModel.swift`, `Coral/App/CoralApp.swift`, `Coral/UI/Theme.swift`, `Coral/UI/HubView.swift`,
  `Coral/UI/LibraryPages.swift`, `Coral/UI/CollectionPages.swift`, `Coral/UI/PlaylistViews.swift`,
  `Coral/UI/SearchView.swift`, `Coral/UI/NowPlayingView.swift`, `Coral/UI/RatingDesign.swift`, previews that build an
  `Accent` by hand.
- Tests: `CoralTests/NavigationLightingTests.swift` (new).

## Copy

No copy changes.

## How it is tested

- **Unit tests** (`NavigationLightingTests`, fake data, no server):
  - A push on one tab leaves the other `TabPath`s unchanged, and `app.path` follows `app.tab`.
  - `backTitle(r, in:)` uses that tab's stack only.
  - `Lighting` with fake `CoverColors`: a change writes `chrome` and the visible tab's `Accent`, and leaves hidden
    tabs' colours as they were. A tab switch brings the new tab up to date.
  - An observation test: `withObservationTracking` on a hidden tab's `Accent` and `TabPath` does not fire on a push
    and relight in another tab.
- **Re-evaluation check** (local only, not committed): `Self._printChanges()` in the hub, tab, page and pill views. Open an artist and go back on the visible tab, and count which tabs' views log. Before: all four.
  After: only the visible tab's views.
- **Main-thread numbers**, before (`kiruna-main-checkout`) and after, same method:
  - `sample` and Instruments can't attach from the agent sandbox. So a DEBUG-only `MainThreadMeter`
    (`CORAL_DEBUG_MAIN_THREAD_LOG`) logs the app's main-thread CPU time every 50 ms, and `scripts/perf-report.py`
    splits it per push and pop.
  - The pushes come from `-perf-navigate` (DEBUG): it shows every tab, then opens the first artist with a cover and
    goes back 20 times, 1.5 s apart, with `-autoplay-album` playing. A UI test's own accessibility queries cost the
    app more main-thread time than the change, so the in-app driver gives the cleaner number.
    `NavigationPerfUITests` (skipped unless `CORAL_TEST_PERF=1`) drives the same through taps.
  - Built in Release with `SWIFT_ACTIVE_COMPILATION_CONDITIONS=DEBUG`, so the debug session and these hooks work.
  - The coral library is smaller than saturn's 28,742 tracks. The numbers compare before and after, and say so.
- **Looks unchanged**: simulator screenshots against the coral service of Home, an artist page, an album page and back
  on Home, dark and light, before and after. A `#Preview` and a `ShotCases` case (`lighting-hidden-tab`) with fake
  data: Home's hub lit by a page cover next to the hidden Artists hub, which keeps the playing cover's colour. Existing UI tests and `ViewShots` pass.

## Design

No new or changed screens. This is a performance change and every screen looks the same, so there is nothing to
design. The before and after screenshots above show that the looks match.

## Open questions

- **Download progress** also reaches all four hubs (`DownloadPill` in each `HubView`'s header and inline bar). It is
  part of the "UI lag while downloading" report. Assumed out of scope here, for a follow-up task. Step 3's pattern (hidden
  tabs stop following) could apply there too.
- `HomePage.body` filters the library and sorts favourites (it breaks the "body does constant work" rule). After step 5
  it no longer runs on a navigation. Moving that work into a model is assumed out of scope.
- `Accent` stays in `UI/Theme.swift`. The code rules want models out of `Coral/UI`. Moving it is a pure move and can
  come with this task if wanted.
- Device numbers (hitches, thermal) need a USB Instruments run on the iPhone. This task gives simulator numbers only.

## Results

Simulator (iPhone, iOS 27.2), coral service (31 albums, 337 artists), playing an album, every tab shown once.

View bodies re-evaluated per push or pop (`_printChanges`, Debug):

| | Before | After |
|---|---|---|
| `RootView` | 2 | 0 |
| `HubView` (all four tabs) | 4 | 0 |
| `HomePage`, `AlbumsPage`, `PlaylistsPage` | 1 each | 0 |
| `ArtistsPage`, `ArtistsSortButton` | 2 each | 0 |
| `TabStackView` (visible tab), `LightingDriver` | | 1 each |

Main-thread CPU per transition (Release, `-perf-navigate`, 19 of each), the first 0.6 s after the push or pop minus
the steady load of the same 0.6 s later in the window (the dot grid and the mini player):

| | Before | After |
|---|---|---|
| Push (open the artist) | 68 ms | 55 ms |
| Pop (back to the hub) | 74 ms | 37 ms |

Whole 1.5 s windows: push 224 → 200 ms, pop 195 → 167 ms (median). The saving grows with the library: hidden hubs no
longer filter and lay out their lists.

Found on the way: the breathing `DotGrid` redrew its `Canvas` 12 times a second (task 376, merged before this one,
moved it to Core Animation), and the mini player redraws with every position update. Together they were about
60–90 ms of main-thread time per second while the hub was on screen in these runs.
