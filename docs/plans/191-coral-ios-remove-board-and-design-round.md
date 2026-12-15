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
| One-digit rounds | `R4`, `R8 .tb`, `R9's track menu` (team id `R4VYPXZC7T` left out) | 7 lines |
| Commit hashes | `(bec42ee)`, `(QA on 36b2651)`, `df82ba1`, `5e43ad8 or later` | 9 lines |
| Dated rulings | `(2026-12-04, the user's call: ...)`, `R84 2026-12-04:`, `approved 2026-12-04, canvas ...` | 7 lines |
| Canvas and ruling ids | `1796428544-c5a9`, `(canvas 1796345721-ce1f)`, `(35% saturation, 1796343978-2806)` | 6 lines |
| Bug, finding and QA labels | `BUG 36`, `Finding 49`, `bug 5`, `QA batch 2`, `QA ruling`, `Overseer QA` | ~60 lines |

A first grep finds about 740 lines and 917 matches in 43 files for the round, board, guardian and design-file
kinds (CoralUITests.swift 172 lines, LibraryPages.swift 81, NowPlayingView.swift 75, PlaylistViews.swift 51).
The one-digit rounds, hashes, canvas ids, dates and labels add about 85 lines; some share a line with a round code. The
final count, per kind, goes in the report.

Not references (left as they are): `keyboard`, `springboard`, `Onboarding`, the team id `R4VYPXZC7T`, PNG bytes,
task numbers ("task 105"), dates inside data examples (the server's `"2025-12-07T04:04:20.840402"` in
CoralAPI.swift), and hex colours.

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
5. Commit hashes, dated rulings and bug, finding and QA labels go. The rule or reason stays in plain words,
   since it often explains a workaround that must stay. When only the label is left, the comment goes.
   - `// It stays when its text is tapped (bec42ee).` → `// It stays when its text is tapped.`
   - `// R16CantPlay (2026-12-04, the user's call: skip on its own): stop on ...` → `// A song that can't play
     is skipped on its own: ...`
   - `/// Finding 57: a tap on a greyed track says why it doesn't play (R24AlbumOfflineTap).` → `/// A tap on a
     greyed track says why it doesn't play.`
   - `// R70 / BUG 36: the shared tracks first, ...` → `// The shared tracks first, ...`
   - `/// QA batch 2: Shuffle plays every track once ...` → `/// Shuffle plays every track once ...`
   - A hash that names a server requirement says the requirement: `Needs a server with the artist list
     (5e43ad8 or later)` → `Needs a server that lists artists with their release counts`; AppModel's
     "a server older than 5e43ad8 gives no count" → "an older server without the artist list gives no count".
   - `.55 fill for 3:1 over white, df82ba1` → `.55 fill for 3:1 contrast over white`.
   - Canvas and ruling ids go; the rule they back stays:
     `// Nothing loaded anywhere: no "stayed on" line (1796428544-c5a9 and its clarification).` →
     `// Nothing loaded anywhere: no "stayed on" line.`;
     `// Names the device that was playing (1796428483-d880).` → `// Names the device that was playing.`;
     `on light the cover's accent (35% saturation, 1796343978-2806)` → `on light the cover's accent at 35%
     saturation`; `(canvas 1796345721-ce1f)` in SettingsView.swift goes.
6. `Theme.swift` and `README.md` drop the removed `docs/design/ios-prototype` path and keep no `docs/design`
   path. CLAUDE.md already links the design rules. Example: `following the "Quiet Y2K" design in
   docs/design/ios-prototype (...)` → `following the "Quiet Y2K" design.`

## Names that change (not user-facing)

- `enum R69` in `NowPlayingView.swift` (the More like this tap timing) → `enum MoreLikeThisTap`, with its
  uses in the same file. `CoverFlight` is taken: a `struct CoverFlight` (the flying cover view) is in
  Components.swift.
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
| `testFinding42` | `testPreviousFromAutoplayGoesToQueue` |
| `testFinding43` | `testGoToAlbumFromSearch` |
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

- `.github/workflows/ios.yml`: only `testRound83` in `SMOKE_TESTS` → `testDownloadedOnlyFilter` (outside the
  iOS folder, but CI would stop running the test without it). After the renames, a check that every name in
  `SMOKE_TESTS` is a `func` in CoralUITests (each must print 1).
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
  - `\b[Rr][0-9]{1,3}` (only `R4VYPXZC7T` in project.yml may match), `\bW[0-9]{1,2}\b`, `[Rr]ound ?[0-9]`,
    `final[0-9]`
  - commit hashes: `\b(?=[0-9a-f]*[a-f])(?=[0-9a-f]*[0-9])[0-9a-f]{7,10}\b` (hex colours and `0x` values left out
    by hand, each shown)
  - dated rulings: `20[0-9]{2}-[0-9]{2}-[0-9]{2}` (only the server date example in CoralAPI.swift may match)
  - labels: `\b[Bb][Uu][Gg] ?[0-9]`, `[Ff]inding ?[0-9]`, `\bQA\b`
  - canvas and ruling ids: `\b1[0-9]{9}-[0-9a-f]{4}\b`
  - `[Gg]uardian`, `Overseer`, `canvas`, `docs/design`

## Left for later

- `docs/design/ios/README.md` still names states by round (`R17PageError`, `R69`). It stays as it is here. A
  follow-up task removes the round names there after this one merges.
