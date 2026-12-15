# 192: Coral Desktop: remove board and design-round references from the code

## Goal

Task 190 removed the design boards and images from the repo. The design rules now live as text in
`docs/design/web/README.md`. Coral.Desktop's code still cites boards, design rounds and design rulings in comments,
names and test hooks. Those citations point at nothing. Remove them, keep the facts that explain a WHY or a
non-obvious value, and rename identifiers that carry round codes.

No behaviour or visual change. Only comments, identifiers and strings that no user reads.

## What is there now

Area: `src/clients/Coral.Desktop` and `tests/clients`. `tests/clients/Coral.Web.Tests` and
`src/tools/libmpv-build` have no references. The same rules apply as on #191 (iOS) and #193 (Web), so the three
clients end up the same.

**681 hits in 117 files** before the change (the pattern under "How I test it", `bin`/`obj` excluded):

| Kind | Hits (some lines match two kinds) | Examples |
| --- | --- | --- |
| Web/desktop rounds | 402 | `W1` to `W23` (`// W8 Play on: …`, `<!-- W5 Settings: … -->`), `TrashW7`, `EveryW1Screen`, `"w19"` |
| iOS rounds and board names | 26 | `R20`, `R78`, `R83`, `R85`, `R16NoCover`, `R32AlbumsList`, `R19PlaylistRecs` |
| Boards | 26 | `(board AvaHiddenTracksFailed)`, `as the board shows`, `the boards draw …`, `boards WebMergeWizard1–3` |
| docs/design paths | 7 | `docs/design/web/README.md "Tokens"`, `"Round W3"`, `docs/design/web/boards` |
| Rulings and design reviews | 34 | `Rulings after W3`, `Rulings (835357b)`, `Web design ruling (2026-12-05)`, `Web design review of aae2c35`, `shared offline rulings` |
| Finding, bug and QA labels | 65 | `(finding 42)`, `(Linux QA)`, `Windows QA (189656f)`, `Desktop QA (106)`, `Linux QA (HIGH)`, `(blocker)` |
| Dated citations | 11 | `The user's decision (2026-12-06)`, `The 2026-12-04 album card line`, `README 2026-12-04` |
| Design commit hashes | 92 | `spec 05aabd0, 483eb5f, 87deb81`, `Spec f945cd5`, `README fbac92c/1b1a650`, `W11 (4e7e4b2)`, `README e86bfb2, deb1e9a` |
| Design guardian, Overseer | 0 | none in this area |

Kept as they are, because they have nothing to do with design (listed in the report too):
- **Server versions**, hashes of backend commits that tell which server sends a field: `backend 8e195c3`
  (`Api/ArtistNames.cs`, `Api/CoralApi.cs`), `backend a4ef0f9` (`Api/ArtistNames.cs`), `b3c97a9`
  (`Api/ModelExtensions.cs`, `LiveServerTests.cs`), `5e43ad8` (`ViewModels/LibraryPages.cs`, `LibraryPageTests.cs`),
  `Backend 0182e96d` (`RemoteControlTests.cs`). The proof pattern skips these five.
- **Test data**: GUIDs (`5b0e6e9e-4d0a-…` in `HubContextKindTests.cs`, `TrackRadioTests.cs`), timestamps in test JSON
  (`"updatedAt":"2026-12-14T10:00:00+00:00"`).
- **Platform ids**: the Windows OS GUIDs in `app.manifest`, `SystemParametersInfoW`, `MinGW-w64` in
  `src/tools/libmpv-build`.
- **Corner radii** in comments: `r5`, `r6`, `r8`, `r10`, `r12`, `r16`, `r20`, `r24` (`a 68px r12 box`). Lowercase `r`
  is never a round in this code.
- Colours (`#7C403C`), `docs/plans/…` paths (those files exist), and words like `keyboard`, `rounded`, `round down`.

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
- **Finding, bug or QA label** → drop the label (and its hash, `HIGH` or `blocker`), keep the reason.
  - `/// … so it's ignored (finding 42): Previous must not take it as 3 s played.` →
    `/// … so it's ignored: Previous must not take it as 3 s played.`
  - `<!-- At the window's bottom edge: tooltips open above the buttons, clear of the cursor (Linux QA). -->` →
    `<!-- At the window's bottom edge: tooltips open above the buttons, clear of the cursor. -->`
  - `/// <summary>Windows QA (189656f): after sign-out the next user saw the last track …` →
    `/// <summary>After sign-out the next user must not see the last track …` (the test says what it guards).
- **Design commit hash or date citation** → drop the hash or date, keep the rule in plain words.
  - `<!-- Manage artists (spec 05aabd0, 483eb5f, 87deb81; board WebManageArtists): the intro, … -->` →
    `<!-- Manage artists: the intro, … -->`
  - `/// Album order (2026-12-04 ruling): disc, then track number; …` → `/// Album order: disc, then track number; …`
  - `/// <summary>The user's decision (2026-12-06): a configurable folder; …` →
    `/// <summary>A configurable folder; …`
- Server-version hashes stay (see the list above): `/// … null from a server older than 5e43ad8.` is unchanged.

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
- `docs/design/web/README.md` stays as it is. #209 cleans it after this merges. Coral.Web and Coral.iOS are #193
  and #191.

## How I test it

1. **Before/after grep**, one pattern for every kind (the count for the report and the proof that none are left):
   ```
   R='\bR[0-9]{1,3}[A-Za-z]*\b|(?<!-)\b[Ww][0-9]{1,3}\b|(?<=[a-z])W[0-9]{1,3}(?![0-9])'
   T='\b(Ava|Web)[A-Z][a-z0-9]+[A-Z]\w*|(?i:\b(spec|readme)\s+[0-9a-f]{7,40}\b|\bboards?\b|docs/design|\brulings?\b|\bround [wr]?[0-9]|design (review|ruling)|refactoring ui|overseer|guardian|\b(finding|bug)\s*[0-9]+\b|\bQA\b)'
   D='20[0-9]{2}-[0-9]{2}-[0-9]{2}(?![T0-9])'
   H='(?<![#\w-])(?!(8e195c3|a4ef0f9|b3c97a9|5e43ad8|0182e96d)\b)(?=[0-9a-f]*[a-f])(?=[0-9a-f]*[0-9])[0-9a-f]{7,40}(?![\w-])'
   grep -rPnI --exclude-dir={bin,obj} "$R|$T|$D|$H" src/clients/Coral.Desktop tests/clients src/tools/libmpv-build
   ```
   `R` is rounds (one to three digits; lowercase `r` radii and `MinGW-w64` excluded), `T` boards (also board names
   like `AvaDlLocMissing` written without the word), `spec`/`README` hashes (all-digit ones too), "Refactoring UI" citations, paths, rulings,
   the guardian, the Overseer and finding, bug and QA labels, `D` dates that are not data timestamps, `H` commit
   hashes that are not GUIDs, colours or the five server versions. Before: 681 hits in 117 files. After: none. The
   report gives the count per kind and lists what was kept.
2. **Only comments and names changed**: a small script strips `//`, `///` and `<!-- -->` comments from each changed
   file at `main` and at the branch, applies the rename table, and diffs. The diff must be empty.
3. `dotnet build src/clients/Coral.Desktop` and the test project: no new warnings.
4. `dotnet test tests/clients/Coral.Desktop.Tests`: same pass count as on `main` (run once on `main` first).
5. One headless render with `CORAL_VIEW_OUT` (e.g. `HiddenTracksViewTests`) before and after, compared pixel for
   pixel, as a spot check that nothing visual moved.

## Open questions

- None on scope: the rules from #191 and #193 apply here as the user said.
- **New test names** in the table above. Simple descriptive names; easy to change.
