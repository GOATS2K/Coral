# 192: Coral Desktop: remove board and design-round references from the code

## Goal

Task 190 removed the design boards and images from the repo. The design rules now live as text in
`docs/design/web/README.md`. Coral.Desktop's code still cites boards, design rounds and design rulings in comments,
names and test hooks. Those citations point at nothing. Remove them, keep the facts that explain a WHY or a
non-obvious value, and rename identifiers that carry round codes.

No behaviour or visual change. Only comments, identifiers and strings that no user reads.

## What is there now

Area: `src/clients/Coral.Desktop` and `tests/clients`. `tests/clients/Coral.Web.Tests` and
`src/tools/libmpv-build` have no references.

About **540 references in 114 files** (counted with the regex below, `bin`/`obj` excluded). The heaviest files:
`Views/Styles.axaml` (30 lines), `ViewModels/Menus.cs` (27), `Views/MainWindow.axaml.cs` (20), `ViewModels/Pages.cs`
(20), `tests/.../Snapshots.cs` (19), `Playback/Player.cs` (19), `ViewModels/LibraryPages.cs` (18), `Theme/Icons.cs`
(17).

Kinds:
- **Web/desktop rounds**: `W1` to `W23` (`// W8 Play on: …`, `<!-- W5 Settings: a 640px column … -->`,
  `"Round W3"`). By far the most.
- **iOS rounds and board names**: `R16`, `R20`, `R27`, `R32`, `R62`, `R71`, `R77`, `R78`, `R83`, `R85`,
  `R16NoCover`, `R32AlbumsList`, `R19PlaylistRecs`.
- **Boards**: `(board AvaHiddenTracksFailed)`, `as the board shows`, `the boards draw …`, `boards WebMergeWizard1–3`,
  `Generated from the icons in docs/design/web/boards`.
- **docs/design paths**: 7 lines (`docs/design/web/README.md "Tokens"`, `"Avalonia desktop"`, `"Round W3"`).
- **Design rulings and reviews tied to a round or the README's history**: `Rulings after W3`, `Rulings (835357b)`,
  `README 996c25a`, `shared offline rulings, README 77ee02c`, `Web design ruling (2026-12-05)`,
  `Web design review of aae2c35`, `W8 ruling (2026-12-06)`, `2026-12-04 ruling`.

Not references, kept as they are:
- `r6`, `r10`, `r12`, `r16`, `r20`, `r24` in comments are corner radii (`a 68px r12 box`).
- `keyboard`, `rounded`, `round down`, `SystemParametersInfoW`.
- `spec <hash>` and `docs/plans/…` cite plans and API specs. They stay.

## Changes

### 1. Comments (src/clients/Coral.Desktop, tests/clients/Coral.Desktop.Tests)

Per comment, one of:
- **Only labels a round or board** → delete the label. If nothing is left, delete the comment.
  - `// Settings (W5)` → `// Settings`
  - `/// <summary>W22: the tracks the user hid from recommendations, newest first.</summary>` →
    `/// <summary>The tracks the user hid from recommendations, newest first.</summary>`
  - `<!-- W6 (R27): no music on the server yet. -->` → `<!-- No music on the server yet. -->`
  - `// MARK: Downloaded only (W7, iOS R83)` → `// MARK: Downloaded only`
- **Gives a WHY or a value the code does not show** → keep the fact, said plainly.
  - `<!-- W9: the "can't play audio" banner keeps its second line on one line (board AvaCantPlay). -->` →
    `<!-- The "can't play audio" banner keeps its second line on one line. -->`
  - `// W8 rename: the caret after the name, as the board shows; elsewhere …` →
    `// Rename: the caret after the name; elsewhere …`
  - `/// … 400 ms ease-in-out (iOS R78) …` → `/// … 400 ms ease-in-out …`
  - `// Generated from the icons in docs/design/web/boards (24×24 viewBox, stroke 1.75 unless filled).` →
    `// 24×24 viewBox, stroke 1.75 unless filled.`
  - `/// The boards' 4px seek and volume bars: …` → `/// The 4px seek and volume bars: …`
- **Only restates the code** (the XAML right below sets the same sizes) → delete. Example:
  `<!-- W5 Settings: a 640px column of cards (r12, hairline edge), 52px rows … -->` stays only for the values the
  styles under it do not set. I check each against the code.
- **Cross-reference to another part of the code** written with a round (`W11's dialog and W9's banner`) → name the
  thing: `the audio engine dialog and the can't-play banner`.
- **Points to the design rules** (`docs/design/web/README.md "Tokens"`) → drop the path. The CLAUDE.md "Design rules"
  section already says where the rules live.

### 2. Identifiers

| Before | After | Where |
| --- | --- | --- |
| `Icons.TrashW7` | `Icons.TrashOutline` | `Theme/Icons.cs`, `ViewModels/Downloading.cs`, `Views/DownloadsView.axaml` |
| `Snapshots.EveryW1Screen` | `Snapshots.EveryScreen` | `Snapshots.cs` |
| `MenuTests.TrackMenuHasTheW4Order` | `TrackMenuHasTheRightOrder` | `MenuTests.cs` |
| `StartupTests.WithoutAudioTheW11DialogShowsOncePerLaunch` | `WithoutAudioTheAudioDialogShowsOncePerLaunch` | `StartupTests.cs` |
| `StartupTests.WithAudioThereIsNoW11Dialog` | `WithAudioThereIsNoAudioDialog` | `StartupTests.cs` |
| `PlayerBarTests.MenuHasTheW12Rows` | `MenuHasThePlayerBarRows` | `PlayerBarTests.cs` |
| `RulingsTests` (class and file) | `AlbumDisplayTests` (album cards, track numbers, disc order) | `RulingsTests.cs` |

`R16NoCover`, `R32AlbumsList`, `R19PlaylistRecs` only appear in comments. They go with step 1.

### 3. Test hook values (no user reads them)

`CORAL_SNAPSHOT_ONLY` values in `Snapshots.cs` use round codes. Renamed to what they render, like the existing
`play-on`, `sign-out` and `inset`:

| Before | After |
| --- | --- |
| `w7-location` | `download-location` |
| `w19` | `artist-names` |
| `w12` | `player-bar` |
| `w15` | `card-hover` |
| `w14` | `discography` |

Nothing else in the repo (scripts, CI, docs) sets these values. Snapshot PNG names (`{t}-01-home` and so on) and
the view tests' PNG names (`hidden-tracks.png`, `view-shell-dialog.png`, …) have no round codes. They stay.

### 4. Not changed

- Any user-facing string, AXAML layout, style value or behaviour.
- `docs/design/web/README.md` keeps its round headings. Other apps (Coral.Web, Coral.iOS) keep their references.
  They are outside this task.

## How I test it

1. **Before/after grep** (the count for the report and the proof that none are left):
   ```
   grep -rEnI --exclude-dir={bin,obj} \
     '[Bb]oards?\b|\bR[0-9]{2,3}[A-Za-z]*\b|\bW[0-9]{1,2}\b|[a-z]W[0-9]{1,2}|\bw[0-9]{1,2}\b|docs/design|\bRound\b|Rulings?\b|design (review|ruling)' \
     src/clients/Coral.Desktop tests/clients src/tools/libmpv-build
   ```
   Must print nothing (hits like `Keyboard` do not match these patterns).
2. **Only comments and names changed**: a small script strips `//`, `///` and `<!-- -->` comments from each changed
   file at `main` and at the branch, applies the rename table, and diffs. The diff must be empty.
3. `dotnet build src/clients/Coral.Desktop` and the test project: no new warnings.
4. `dotnet test tests/clients/Coral.Desktop.Tests`: same pass count as on `main` (run once on `main` first).
5. One headless render with `CORAL_VIEW_OUT` (e.g. `HiddenTracksViewTests`) before and after, compared pixel for
   pixel, as a spot check that nothing visual moved.

## Open questions

- **Design rulings with a date or hash** (`2026-12-04 ruling`, `Rulings (835357b)`, `README 996c25a`). I treat them as
  the same kind of citation and remove the tag, keeping the rule. Plain `spec <hash>` and backend commit hashes
  stay.
- **New test names** in the table above. Simple descriptive names; easy to change.
