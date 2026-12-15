# 190: Design rules as text; remove the design images and mockups from the repo

## Goal

The design rules, written as text, and the code are the source of truth for Coral's UI. No boards, mockups or
design images live in git. A screen the rules do not cover is designed in code on its kiruna task
(requireDesigns, kiruna #194) and approved by the user from screenshots.

The old design-guardian setup (agent, Stop hook, contrast tool, proposals, review diffs) goes too.

Order: write the rules first (steps 1 and 2), then delete (step 3), so no app is ever without a spec.
Each step is its own commit.

## What is there now

- `docs/design` is 129 MB: 232 PNG, 27 JPG, 1 GIF, 2 MP4, 264 HTML boards, 159 `.diff`, 4 `.md`, 2 `.txt`.
  - `review/` 114 MB: the 23 iOS Final PNGs (`36-…` to `65-…`), 207 web/desktop renders in `review/web/`,
    158 `.diff` files, `r61-rounds-57-58-earlier.txt`, `web-refactoring-ui-audit.md`.
  - `web/` 7.4 MB: `README.md` (638 lines, a log by round), 222 boards in `web/boards/`, 28 art JPGs in `web/art/`.
  - `ios/boards/` 42 `.dc.html` boards (R90 to R92, dark and light).
  - `motion/r78-track-change/` 8 MB: frames PNG, GIF, two MP4.
  - `proposals/`: `design-guardian.diff`, `design-guardian.proposed.md`, `overseer-brief.md`.
  - `approved-boards.txt` (504 lines): approvals and rule notes for the iOS canvas boards.
- Most approved iOS boards (R12 to R89) live only on the old claude.ai canvas. The repo holds their 23 Final PNGs,
  the notes in `approved-boards.txt`, and the iOS code. R90 to R92 are in `docs/design/ios/boards/`.
- `.claude/`: `agents/design-guardian.md`, `hooks/design-gate.sh`, `tools/contrast.py`, and `settings.json`,
  whose only content is the Stop hook for `design-gate.sh`. `.gitignore` has `.claude/state/` for that hook.

## Changes

### 1. iOS rules: new `docs/design/ios/README.md`

Written from the 23 Final PNGs, the 42 R90 to R92 boards, `approved-boards.txt` (every note and ruling), the motion
folder, and the code that implements them (`src/clients/Coral.iOS/Coral/UI/Theme.swift`, `Components.swift` and
the views). Where a board and the code differ, the approved board wins and the README says so.

Sections:
- **Copy**: the user's rule, word for word, and the short form (same as the web README).
- **Apple HIG**: the points that apply (safe areas, 44pt hit targets, native tab bar, sheets with a grabber,
  Dynamic Type sizes, system menus, swipe actions, Live Activity and Dynamic Island sizes).
- **Layout**: screen margin (16pt), spacing steps, section gaps, list insets, safe-area rules
  (for example search field top = safe area + 8).
- **Type**: the scale (size, weight, line height) per role: large title, section header, row title, subtitle,
  caption, button.
- **Colour**: dark and light tokens with values: surfaces, text levels, the cover-lit accent
  (light at 35% saturation, dark accent text hsl(h 85% 85%)), glass, the pill fill (rgba(17,24,33,.084) light),
  disabled (.4), the 58% disabled Sign in text, contrast minimums (4.5:1).
- **Components** with sizes and states: track rows, album cards and covers (no-cover placeholder), section
  headers (no subtext), pills and buttons (Play/Pause pill, ∞), track menu (R34/R79 labels "Go to artist",
  "Go to album", Artists submenu), sheets (download quality, add to playlist), the mini player, Now playing
  (paused, Play on, Up next, More like this), the full-screen queue, notices and banners, empty, loading and error
  states, the island and Live Activity (R89).
- **Screens and navigation**: tab bar and sideways swipe, Home, Hub, Search (pull to search), Album, Artist and
  Discography, Playlists, Settings and its pages, Downloads, Offline (downloads only, greyed rows), Play on,
  Sign in and its error copy, hidden tracks (R91), track radio (R92), load failures (R90).
- **Motion**: the R78 track change timing (from the frames and video), R69 compact bar text, R66/R70 notes.
- **Rulings**: the dated notes from `approved-boards.txt` that are rules, rewritten as rules (no canvas ids,
  rollback versions or approval quotes).

### 2. Web and Desktop: `docs/design/web/README.md` without boards

- Remove the canvas, renders and board-source lines at the top, every canvas id and rollback version, every
  board name list in headings, and image links.
- Write out what the boards showed and the text does not say: read the board CSS in `web/boards/` and the
  renders, and add the sizes, spacing, type and colours to the sections they belong to (Tokens, the
  big-screen layout, sidebar, player bar, Up next panel, cards, rows, menus, dialogs, toasts, states).
  The current CSS (`src/clients/Coral.Web/src/index.css`) and the desktop `Theme/Palette.cs` are checked against it.
- "iOS rules" now points to `docs/design/ios/README.md`. "Anything not drawn" becomes the design-in-code rule.
- Remove the mentions of the Overseer and the design guardian ("relayed by the Overseer" lines become the rule).
- Keep the round order and section names, so code comments that cite "Round W3", "Tokens" and so on still find
  their section.

### 3. Remove from the repo

- `docs/design/review/` all of it: PNGs, `review/web/`, the 158 `.diff` files. Its two text files:
  - `web-refactoring-ui-audit.md`: moves to `docs/design/web/refactoring-ui-audit.md`, board and render
    references taken out (the README links it).
  - `r61-rounds-57-58-earlier.txt`: a commit log for reverting rounds 57/58, not a rule. Deleted
    (its rules are in the iOS README).
- `docs/design/web/boards/`, `docs/design/web/art/`, `docs/design/ios/boards/`, `docs/design/motion/`,
  `docs/design/proposals/`, `docs/design/approved-boards.txt`.
- `.claude/agents/design-guardian.md`, `.claude/hooks/design-gate.sh`, `.claude/tools/contrast.py`.
  `.claude/settings.json` holds only the Stop hook, so it is removed. The `.claude/state/` line in `.gitignore`
  goes too.

After: `docs/design` holds `ios/README.md`, `web/README.md` and `web/refactoring-ui-audit.md`.

### 4. CLAUDE.md "Design rules"

Before → after:
- "- **Coral.Web and Coral.Desktop** (big screen): `docs/design/web/README.md`. Board source is in
  `docs/design/web/boards/`, renders in `docs/design/review/web/`." → "- **Coral.Web and Coral.Desktop**
  (big screen): `docs/design/web/README.md`."
- "- **Coral.iOS**: the iOS canvas's Final page. Its PNGs are … `docs/design/approved-boards.txt`." →
  "- **Coral.iOS**: `docs/design/ios/README.md`."
- Copy line: kept as is.
- "- **No board, no UI**: …" → "- **New UI is designed in code first**: a screen, state or dialog the design rules
  do not cover is designed first in code on its kiruna task (requireDesigns). The agent builds it with the real
  styles and fake data, shows screenshots, and the user approves before the rest is built. Never invent UI."
- New lines, how each app renders with fake data for those screenshots:
  - Coral.Web: run `bun dev` against the scratch server (`$KIRUNA_SERVICE_CORAL_URL`) or a scratch API, and shoot
    it with `kiruna-render` or `kiruna-browse`.
  - Coral.iOS: a `#Preview` with fake data, rendered on the simulator.
  - Coral.Desktop: a headless render from `ViewShell.Create()` in `tests/clients/Coral.Desktop.Tests`, saved with
    `CaptureRenderedFrame()`.
- The Notes from tasks section and anything else in CLAUDE.md that names the canvas, the Overseer or the guardian:
  none today beyond the lines above.

### 5. References to removed files

- `docs/design/web/README.md` and the moved audit: fixed in steps 2 and 3.
- `tests/clients/Coral.Desktop.Tests/RulingsTests.cs` cites `docs/design/web/README.md`, which stays. No change.
- `.kiruna/`, `.github/`, scripts: no references found.
- `src/` comments that cite boards or `docs/design/web/boards` (`index.css`, `icons.tsx`, `Icons.cs`,
  `Theme.swift`, `Coral.iOS/README.md`): left alone, per the user. The per-client cleanup tasks take them.
- `docs/plans/*.md`: the old plans that name the design guardian, the Overseer, the iOS canvas, its Final page,
  boards or removed files (97, 98, 99, 105, 106, 107, 118, 119, 120, 121, 148; the grep finds the full list). Each
  mention points to the matching README (`docs/design/ios/README.md` or `docs/design/web/README.md`), or is cut
  where it only described the old process (guardian checks, canvas approvals, board file lists). The plans'
  decisions stay as they are.
- `tests/lib` comments "Overseer QA: …": in tests, outside "CLAUDE.md and docs". Left as they are.

## Tests

No code changes, so no test suite runs are needed for behaviour. Checks:
- `git grep -nI -e 'docs/design' -e 'approved-boards' -e 'design-guardian' -e 'design guardian' -e 'Overseer'
  -e 'canvas' -e 'Final page' -- CLAUDE.md docs .claude .kiruna .github` (docs/plans included) finds nothing that points at a removed file.
- Every `docs/design/...` path still cited anywhere in the repo exists.
- Coverage check, iOS: a list of every approved board in `approved-boards.txt` and every Final PNG and R90 to R92
  board, each mapped to the README section that holds its rule. Web: the same for the board names in the W rounds.
  Boards I could not express in text go in the PR.
- Copy rule check on every new line of the two READMEs (no contrasts, dashes, filler, idioms).
- `du -sh docs/design` before (129 MB) and after, in the PR.
- `bunx eslint .` in Coral.Web is not affected; not run.

## Open questions

- Old plans in `docs/plans` are cleaned up by default (step 5). The user can choose to keep them as history
  instead.
- `web-refactoring-ui-audit.md` is kept as a text doc next to the web README. It could be dropped instead, since its
  rules are in the README.
- The repo has no iOS `#Preview` yet. CLAUDE.md will say to add one with fake data. That is the user's wording.

## Build notes

- Size of `docs/design` in git: before 691 files, 133,804,085 bytes (about 128 MB); after 3 files, 169,306 bytes
  (about 165 KB): `ios/README.md`, `web/README.md`, `web/refactoring-ui-audit.md`.
- `.gitignore`: the `.claude/state/` line went with the `# mpv` comment above it, which only headed that line.
- The iOS README ends with "Approved but not built": ABX test, Last.fm, Users and Add user, CarPlay. The app has no
  code for them and only their names survive, so they are designed in code on their own task.
- iOS board details not expressed in text: the exact look of the cover-lit Wash and glow on a given cover (the
  formulas are written), the hand-drawn tab bar and Play on device glyphs (named, not drawn), the boards on the old
  canvas that were never in the repo (their rules come from the approval notes and the code).
- Web board details not expressed in text: the T1 logo art, the exact SVG glyph shapes (sizes and colours are
  written), the blurred cover behind the desktop sidebar, the conic-gradient disc on the empty Home, and the
  dominant-colour result on a given cover. W17, W19 and the download-location screens existed only as renders, so
  their values are pixel reads. Not drawn on any board: the Offline popover, Windows caption hover and pressed states,
  the W20 Show more pill. The code has all three, so the README writes what the code does, marked "code:". No
  README line holds a look that has no board, ruling or code behind it.
- Where a web board and the code differ, the web README says so with "code:" (radii, sidebar spacing, pill padding,
  player bar gaps and others). Later rulings win over older boards.
- Left as they are (per the user): `src/` comments that cite boards or old paths (`index.css`, `icons.tsx`,
  `Icons.cs`, `Theme.swift`, `Coral.iOS/README.md`) and the "Overseer QA" comments in `tests/lib`.
