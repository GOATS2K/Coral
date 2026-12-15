# 191: Coral iOS, remove board and design-round references from the code

## Goal

Task 190 removed the design boards and images. The iOS code still cites them in comments, test names and
screenshot names. Remove those references so the code points at nothing that is gone. No behaviour or visual
change.

## What counts as a reference

Found in `src/clients/Coral.iOS` (app, Shared, widgets, intents, unit and UI tests, README, project.yml),
leaving out the generated API client:

| Kind | Examples | About |
|---|---|---|
| Round codes | `R84 Play on:`, `(R90)`, `R17PageError`, `R22Live*`, `round 17`, `testRound83` | most |
| Final-review codes (the Final PNG rounds) | `final45`, `Rule final43`, `final44r-artists` | 56 lines |
| Boards and canvas | "as the board shows", "the boards draw", "canvas round 12", "the canvas's" | ~40 lines |
| Design guardian / Overseer | `testGuardianGlass`, "(guardian 31)", "Overseer QA" | ~25 lines |
| Old design files | `docs/design/ios-prototype`, `gen_r13.py`, `r17/gen.py`, `render_matrix.py` | 5 lines |
| Web rounds | "Round W21 copy" | 1 line |

A first grep finds about 740 lines and 917 matches in 43 files (CoralUITests.swift 172 lines,
LibraryPages.swift 81, NowPlayingView.swift 75, PlaylistViews.swift 51). The final count goes in the report.

Not references (left as they are): `keyboard`, `springboard`, `Onboarding`, the team id `R4VYPXZC7T`, PNG bytes,
and task numbers ("task 105"). Bug, finding and QA labels ("BUG 36", "Finding 49", "QA ruling") are kept when they
stand alone; a code next to them goes ("R70 / BUG 36" → "BUG 36").

## How each comment changes

1. A comment that only labels a round goes: `// MARK: R84 Play on` → `// MARK: Play on`,
   `/// R21: albums kept on this phone.` → `/// Albums kept on this phone.`, `// R82: ...` → `// ...`.
2. A comment that says why or gives a value the code does not show stays, said plainly:
   `// The board's 8pt section gap: black .22 on dark, ink .06 on light.` → `// An 8pt section gap: ...`
   when the values are not in the code next to it; deleted when the code already says them.
3. "As the board shows / the boards draw" reasons become the rule itself, or go. Example:
   `/// The boards are dark only, so this screen is always dark.` → `/// Sign in is always dark.`
   `Equalizer.swift`: "Shapes as the R17 boards draw them; the boards give no exact values." →
   "Approximate shapes; there are no exact values."
4. Board names used as names of states (`R63HomeOfflineEmpty`, `R84TransferFailed`) become plain words
   ("Home offline, empty", "Transfer failed").
5. `Theme.swift` and `README.md` drop the removed `docs/design/ios-prototype` path and keep no `docs/design`
   path. CLAUDE.md already links the design rules. Example: `following the "Quiet Y2K" design in
   docs/design/ios-prototype (...)` → `following the "Quiet Y2K" design.`

## Names that change (not user-facing)

- `enum R69` in `NowPlayingView.swift` (the More like this cover flight timing) → `enum CoverFlight`, with its
  uses in the same file.
- UI test methods:

| Before | After |
|---|---|
| `testRound64` | `testPlaylistSwipeAndQueueBar` |
| `testRound68` | `testPlayingContextPause` |
| `testRound69` | `testMoreLikeThisTapPlaysInPlace` |
| `testRound70` | `testMoreLikeThisShowMore` |
| `testRound72` | `testSearchFieldPosition` |
| `testRound73` | `testAlbumGenreFirst` |
| `testRound74` | `testGoToAlbumFromPlayer` |
| `testRound78` | `testNextChangesTrackInPlace` |
| `testRound82` | `testOfflineLibrary` |
| `testRound83` | `testDownloadedOnlyFilter` |
| `testGuardianAlbumHero` | `testShotsAlbumHero` |
| `testGuardianGlass` | `testShotsGlassSurfaces` |
| `testGuardianNowPlaying` | `testShotsNowPlaying` |
| `testGuardianHomeScrolled` | `testShotsHomeScrolled` |
| `testGuardianPull` | `testShotsPullToSearch` |
| `testGuardianCantPlay` | `testShotsCantPlay` |
| `testGuardianLibraryPages` | `testShotsLibraryPages` |
| `testGuardianLibraryTabs` | `testShotsLibraryTabs` |
| `testGuardianSettings` | `testShotsSettings` |
| `testGuardianSearch` | `testShotsSearch` |

- `.github/workflows/ios.yml`: `testRound83` in `SMOKE_TESTS` → `testDownloadedOnlyFilter` (outside the iOS
  folder, but CI would stop running the test without it).
- Screenshot names drop the code and say what they show: `r84-menu` → `play-on-menu`, `r70-few` →
  `more-like-this-few`, `r82-home` → `offline-home`, `r83-albums` → `downloaded-only-albums`,
  `final45-album` → `compilation-album`, `final44r-artists` → `artists-release-counts`, `final49-home` →
  `offline-downloaded-only-home`, and so on per test. Debug prints `R69-PROBE`, `R72-PROBE`, `R73-PROBE` →
  `FLIGHT-PROBE`, `SEARCH-FIELD-PROBE`, `GENRE-PROBE`.
- "Design review (R17): ..." doc comments on the shot tests → "Screenshots: ...".

No user-facing strings, accessibility labels or identifiers change. No copy changes, so no copy list.

## Files

All under `src/clients/Coral.iOS` unless noted: `Coral/API` (CoralAPI, Models), `Coral/App` (AppModel, CoralApp,
LocalFirst, OfflineLibrary, PlaybackHub, Playlists, Recommendations, RemoteControl), `Coral/Player` (Downloads,
Equalizer, LiveDownloads, Player, Prefetch), `Coral/UI` (CollectionPages, Components, DownloadsView,
EqualizerView, HubView, Images, LibraryPages, LibraryTabs, NavBar, NowPlayingView, OfflineViews, PlaylistViews,
QueueView, SearchView, SettingsView, SignInView, SleeveViews, Theme), `CoralIntents/StopDownloadsIntent.swift`,
`CoralWidgets/CoralWidgets.swift`, `Shared/DownloadActivity.swift`, `CoralTests` (OfflineFirst, Radio,
Recommendations), `CoralUITests` (CoralUITests, StalledServerUITests), `README.md`, `project.yml`, and
`.github/workflows/ios.yml`.

Old plans in `docs/plans` that name `testGuardianAlbumHero` or `testRound83` stay as written (history).
`Coral.xcodeproj` is generated by XcodeGen; a comment in `project.yml` does not change it.

## How I test it

- Work file by file, by hand, so each kept comment reads well. Commit in a few groups (app, UI, tests).
- After each group: `kiruna-xcodebuild build-for-testing` for the Coral scheme (app, widgets, intents, both
  test targets).
- Unit tests: `kiruna-xcodebuild test -only-testing:CoralTests`, same result as on main.
- UI smoke tests as CI runs them (`scripts/ci-server.sh` on a free port with its own data folder, then the
  `SMOKE_TESTS` list with the new name), same result as on main. The server is stopped after.
- No visual change: the diff touches only comments, test code and the `R69` enum name. `git diff` is checked
  for any changed line that is not a comment, a test, or that enum.
- There is no Swift linter in the repo; the build has no new warnings.
- Grep proof for the report, over `src/clients/Coral.iOS` without `Coral/API/Generated`, each must print nothing:
  - `[Bb]oard` (without keyboard, springboard, Onboarding)
  - `\bR[0-9]{2,3}`, `\br[0-9]{2,3}\b`, `\bW[0-9]{1,2}\b`, `[Rr]ound ?[0-9]`, `final[0-9]`
  - `[Gg]uardian`, `Overseer`, `canvas`, `docs/design`

## Open questions

- Bug, finding and QA labels ("BUG 36", "Finding 49", "QA on 36b2651") also point at nothing in the repo. I keep
  them, since the task names only boards, rounds and the guardian. Say if they should go too.
- `docs/design/ios/README.md` still names states by round (`R17PageError`, `R69`). It is outside this task's
  area, so it stays.
