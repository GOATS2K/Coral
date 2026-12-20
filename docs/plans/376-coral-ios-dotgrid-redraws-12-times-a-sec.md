# 376: Coral.iOS DotGrid redraws 12 times a second

## Goal

The dot grid ("Starlight Dynamics") keeps its look: two offset 20pt lattices of 1pt dots in dot1 and dot2,
breathing to 23pt and back over 60 s, opacity .85 down to .30. But it is drawn once and Core Animation moves it.
Copies that are covered or off screen do not animate. Idle main-thread CPU on an album page drops to near zero.

Today `DotGrid` (`Coral/UI/Theme.swift:270`) is a `TimelineView(.animation(minimumInterval: 1/12))` around a
`Canvas` that builds ~2,000 ellipse paths every frame. The tab backgrounds pause it, but every `Wash`
(`Coral/UI/NowPlayingView.swift:499`) runs its own unpaused copy: album, artist, playlist, Now playing, Queue,
Equaliser, and pages further down the stack.

## What changes

1. **`DotGrid` becomes a `UIViewRepresentable`** around a small `DotGridView: UIView` (same file or a new
   `Coral/UI/DotGrid.swift`, since Theme.swift is a token file).
   - The layer's contents are a pattern: one 20 × 20pt tile with a dot1 dot and a dot2 dot half a cell apart,
     drawn once at the screen scale with `UIGraphicsImageRenderer`, set as
     `backgroundColor = UIColor(patternImage:)`. The tile is drawn again only when the colour scheme changes
     (`registerForTraitChanges([UITraitUserInterfaceStyle.self])`), so dot1/dot2 follow light and dark.
   - The tile has a dot1 dot on its four corners (quarters that meet across tiles) and a dot2 dot in the middle.
   - **Breathing**: two `CABasicAnimation`s in one group on the layer, `transform.scale` 1 → 1.15 (20pt → 23pt) with the anchor
     at the top left (as today, the lattice grows from 0,0, so the grid always covers the view), and `opacity` .85 → .30. Linear, 30 s, autoreverses,
     repeats forever. This matches today's triangle wave. `beginTime` is set from the wall clock
     (`t mod 60`) so all copies stay in step, as they are today, and a copy that restarts picks up where the clock is.
   - One small difference: scaling the image grows the dots from 1pt to 1.15pt at the widest point. At 1pt this
     is not visible. Measured: at rest the new grid matches the old Canvas within 4/255 per pixel, and at full
     breath within 4/255 too.
2. **Covered and off-screen copies stop.**
   - `didMoveToWindow`: no window (a page under another in the navigation stack, an inactive tab, a closed cover)
     removes the animations; back in a window adds them again at the clock's phase. UIKit takes covered pages and
     inactive tabs out of the window, so this handles the stack and tabs. `DotGridView` logs how many grids
     breathe when the count changes (`os.Logger`, category `dotgrid`, debug level), for this check.
   - A tab's `AppBackground` stays in the window under its pushed pages (it is the stack's `.background`), and
     every route covers it with an opaque Wash. So it breathes only while its stack is at the hub:
     `active: app.tab == s && (app.paths[s] ?? []).isEmpty`.
   - Now playing is an overlay in the root `ZStack` (`CoralApp.swift:122`), so the pages under it stay in the window.
     A new environment value `\.dotGridPaused` is set on the `TabView` while `app.nowPlayingOpen`; `DotGrid`
     reads it (plus its own `paused` argument) and stops the animation.
   - Queue and Equaliser are overlays in Now playing's own `ZStack` (`NowPlayingView.swift:83-89`), so Now
     playing's Wash stays in the window under them. Now playing sets `\.dotGridPaused` on its own Wash while
     `queueOpen || eqOpen`. The Equaliser opens from Now playing's menu, so it never sits over the Queue.
   - The app in the background: Core Animation does not render, so nothing to do.
3. **Reduce Motion** (the user's answer to the open question): the grid does not breathe. It holds the resting
   state (20pt, opacity .85) with no animation. `DotGrid` reads `\.accessibilityReduceMotion`, so it follows the
   setting live; `DotGridPhase.held(phase:reduceMotion:)` picks the held breath. A `reduceMotion` argument lets
   previews and shots turn it on. `docs/design/ios/README.md` says so where it describes the grid's motion.
4. **Callers stay as they are**: `Wash`, `AppBackground`, `SignInView`, the sign-in `CoralApp` copy and
   `VolumePanel`'s `FakePage` (`paused: true`, a still grid at the clock's current phase, as today).
5. **Previews and shots**: `#Preview`s of `DotGrid` alone (dark, light, breathing, and Reduce Motion).
   `dot-grid`, `dot-grid-out` and `dot-grid-reduce-motion` cases in `CoralTests/Shots/ShotCases.swift`. Paused at a fixed phase so shots are stable
   (a `phase` argument, used by previews and shots only).

## Files

- `Coral/UI/Theme.swift`: `DotGrid` moves out (or is replaced in place).
- `Coral/UI/DotGrid.swift` (new): `DotGrid`, `DotGridView`, the `dotGridPaused` environment value, previews.
- `Coral/App/CoralApp.swift`: set `.environment(\.dotGridPaused, app.nowPlayingOpen)` on the tab content;
  `AppBackground` active only while its stack is at the hub.
- `Coral/UI/NowPlayingView.swift`: set `.environment(\.dotGridPaused, queueOpen || eqOpen)` on Now playing's Wash.
- `CoralTests/Shots/ShotCases.swift`: the `dot-grid`, `dot-grid-out` and `dot-grid-reduce-motion` cases.
- `docs/design/ios/README.md`: the grid rests still with Reduce Motion on.
- `CoralUITests/DotGridUITests.swift` (new): walks album, artist, a second album, Now playing, Queue and Equalizer
  on a real server and shoots each (skips without a server).
- `Coral/UI/LibraryPages.swift`: an `album-artist` identifier on the album page's artist line, for that test.
- `CoralTests/DotGridTests.swift` (new): the phase maths (wall clock → progress, begin time) as a plain function.
- `project.yml` stays; run `xcodegen generate` for the new files.

## How it is tested

- Unit test: the phase function gives the same progress as today's formula at 0, 15, 30, 45 and 60 s, and Reduce
  Motion holds it at rest.
- Look: before (main, `kiruna-main-checkout`) and after screenshots of the grid preview at a fixed phase, and of an
  album and artist page and Now playing on the simulator against `$KIRUNA_SERVICE_CORAL_URL`
  (`scripts/test-server.sh`), dark and light.
- Covered copies: `DotGridUITests` pushes album → artist → album while `log stream` reads the `dotgrid` count, to
  check that only the top page animates;
  open Now playing and check the page under it stops; open the Queue and the Equaliser and check Now playing's
  Wash stops under each, and starts again when they close.
- Performance: Release build (-O) on the simulator, signed in, sitting idle on an album page, on main and on the
  branch. The host sandbox does not let `sample` read the simulator app's process, so a temporary hook (never
  committed, the same on both builds) logs the main thread's CPU time (`thread_info`) and the process's
  (`getrusage`) over three 30 s rounds.
- The existing unit and UI smoke tests pass.

## Design

The look does not change, and there is no new screen, state or copy. So there is no design step. The screenshots
above only compare before and after.

## Open questions

- Reduce Motion: answered. The grid rests still (see 3).
- `sample` on the simulator app runs on the host; if the sandbox does not let it read the app's process, the
  numbers come from Instruments' Time Profiler (`xctrace`) instead, or the user runs the one `sample` line.
- Device numbers (hitches, heat) need a USB Instruments run on the iPhone; this task gives simulator numbers only.

## Result

- Idle on an album page (The Low End Theory), Release build, simulator, three 30 s rounds:
  main 8.9%, 9.5%, 9.2% main-thread CPU (process 10.3–10.9%); branch 0.0%, 0.0%, 0.0% (process 0.0–0.1%).
- Breathing grids, from the `dotgrid` log while `DotGridUITests` walks the app: one at a time on home, album,
  artist, a second album, Now playing, Queue and Equalizer (two for about half a second while a page slides in).
  Before the `AppBackground` fix it was two on every page (the tab's background kept breathing under the page).
