# 209: Design READMEs, drop the round names and describe each rule once

## Goal

Tasks 191, 192 and 193 took every design-round reference out of the code of the three apps. The design READMEs
still carry them (`Round W5`, `iOS R84`, `final46`, commit hashes, "Rulings after W6 (2026-12-04, delegated)").
No code comment points to them any more, so they only get in the way.

`docs/design/web/README.md` is also a log of rounds. A rule and its later fixes sit in different places, for
example the sign-in button (W2, then "Sign in and Sign out share one button") or the Up next panel (W1, then W13,
then "Rulings after the W12/W13 web build").

After this task:
- The two READMEs and `docs/design/web/refactoring-ui-audit.md` have no round names, final-review codes, commit
  hashes, dated rulings or approval quotes.
- The web README is ordered by what it describes, like the iOS README. Each rule is stated once, as it applies now.
- No rule is lost and no value changes.

Docs only. No code changes.

## Files

| File | Lines now | Change |
|---|---|---|
| `docs/design/web/README.md` | 902 | Rewritten in a new order, tags removed |
| `docs/design/ios/README.md` | 521 | Tags removed, the round-tag paragraph removed. Order stays. |
| `docs/design/web/refactoring-ui-audit.md` | 87 | Date, hash and round removed, link to the new section |
| `docs/plans/209-…md` | new | This plan |

Links: `CLAUDE.md` names only the two README files, not a section, so it stays. The only section link in the repo is
the audit's "Refactoring UI rules". `docs/design/web/*.md` (theme, settings, …) and `.kiruna` do not point to a
README section. Old plans in `docs/plans` (97, 98, 107, 118, 120, 121, 191, 192) name rounds such as "Round W22".
They are records of past work, so they stay as they are.

## What is removed

In all three files:
- Round names: `Round W1`–`W23`, `W2 column`, `the W4 menu`, `iOS R84`, `R17PageError`, `R32AlbumsList`,
  `Stop 14`, `Round 62`.
- Final-review codes: `final40`–`final51`.
- Commit hashes: `eaa4825`, `18552a5`, `f926754`, `6c9bac3`, `84f121f`, `1779eef`, `bec42ee`, `ea6becb`,
  `d707537`, `f9be1d5`, `54c646c`.
- Dates and sources: "(2026-12-04, delegated)", "user ruling, 2026-12-04", "revised 2026-12-06", "Added
  2026-12-04 after the desktop worker measured …", "QA found", "the Backend Agent", "the VM's QA run".
- Approval status and quotes: "user: "1. Approved."", "draft for the user's approval", "The user: "…"" lines
  that only give the reason a rule came about. A quote stays only when it is the rule itself, and then it is
  written as the rule ("Change" with no ellipsis).
- History: "The first design used 24", "replaced the earlier …", "This overrides …", "(before the W12-era removal)".
- The iOS README paragraph "The round tags in brackets (R31, final46 and so on) are the names the code comments
  use. …".

A reference by round to another part becomes the part's name: "the W4 toast" → "the toast", "the W5 dialog" →
"the dialog", "the W6 error state" → "the page error state", "iOS R71 rules" → the iOS README's section name
("Album page" in `docs/design/ios/README.md`).

## New order of the web README

The iOS README's order, with a last part for desktop:

1. **Intro**: what the file covers, the iOS README for anything not covered, the design-in-code rule.
2. **Copy**: the copy rule, "track" never "song", sentence case, "Various Artists", total lengths, track numbers,
   no file specs, toast and dialog copy rules that apply everywhere.
3. **Layout**: breakpoints, page frame, sidebar, top bar, tablet rail, narrow layout, spacing steps, corner radii.
4. **Type**: Inter, weights, type roles, type sizes.
5. **Colour**: tokens, light accent L, hue, washes and heights, cover glow (with its mask), dot grid, secondary text
   on washes, contrast, shadows, the disabled opacity.
6. **Components**: cards and the card hover, page header, track rows (playing, greyed, disc headers), player bar
   (links, tooltip, ··· menu), Up next panel, menus and keyboard, sort menus, toasts and banners, dialogs and text
   fields, the card button (Sign in / Sign out), pills and segments, cover tile (no cover, loading), progress ring
   and spinner, loading, empty and error patterns, focus.
7. **Screens**: sign-in and setup (with can't reach Coral), Home, Search, Albums, Artists, Discography, album page,
   artist page, playlist page (with More like this), Playlists, Favourites, Recently played, Tracks, Queue,
   Settings (Account, Sessions, Music folders, Manage artists, Hidden from recommendations), Play on, track radio,
   offline.
8. **Motion**: track change, toast timing, tooltip delay, the 300 ms loading delay, reduced motion.
9. **Desktop**: window and chrome (macOS, Windows caption buttons and the 92 px top bar, Linux), sidebar blur, mini
   player, Downloads, "Downloaded only", offline toasts, this computer can't play audio, the libmpv dialog, touch
   press-and-hold, system artwork, desktop-only menu items. Where a screen is the same with a small desktop change,
   the change sits in the screen's section and this part lists only what web does not have.

## Old section → new place

| Old section | New place |
|---|---|
| Title, intro, copy rule | Intro; Copy |
| Big-screen flow | Layout (regions, breakpoints); player bar, page header, track rows and cards go to Components |
| Tokens | Colour (tokens, washes, glow, dot grid, contrast); Type (Inter); Components › Focus |
| Layout and components › Type roles | Type |
| › Page frame, Sidebar, Top bar | Layout |
| › Card grid | Components › Cards |
| › Page header | Components › Page header |
| › Track rows | Components › Track rows |
| › Player bar | Components › Player bar |
| › Search page, Playlists page | Screens › Search, Playlists |
| › Tablet, Narrow | Layout › Tablet, Narrow |
| Avalonia desktop | Desktop › Window, Mini player |
| Rules carried over from iOS | Copy; Screens (album, search, Queue); Components › Up next panel (More like this) |
| Round W2: sign-in and setup | Screens › Sign in and setup |
| Round W3: library pages | Screens › Albums, Artists, Discography, playlist page, Favourites, Recently played, Tracks |
| Rulings after W3 | Components › Sort menus; Screens › Artists, Recently played; Copy (Various Artists); Components › Menus (Go to Artist) |
| Round W4: menus, toast, artist chooser | Components › Menus, Toasts, Dialogs (artist chooser) |
| Round W5: playlist dialogs, sort, Settings | Components › Dialogs, Text fields; Screens › Playlists, Settings |
| Round W6: loading, empty, error | Components › Loading, empty and error; Screens (each page's empty line) |
| Rulings after W6 | Screens › playlist page (empty), Playlists, Settings (narrow Appearance) |
| Rulings from the iOS bug report | Components › Cards; Copy; Components › Track rows; Screens › Queue |
| Catch-up from iOS rounds 77–78 | Colour (playing row, light); Motion (track change); Screens › album page (genre); Components › Player bar (Previous) |
| iOS Round 82: offline shows downloads only | Removed: the offline rules in "Round W7" replace it (see conflicts) |
| Round W7: Downloads on desktop | Desktop › Downloads; Desktop › Offline on desktop |
| iOS Round 83 on desktop: "Downloaded only" | Desktop › Downloaded only |
| iOS R75 caption update | Components › Track rows; Components › Up next panel |
| Rulings after W7 | Desktop › Downloads; Desktop › Offline on desktop |
| Shared offline rulings from iOS | Colour (disabled opacity); Desktop › Offline on desktop; Screens › Playlists |
| Round W8: Play on | Screens › Play on; Components › Toasts and banners |
| Round W9: can't play audio | Desktop › This computer can't play audio |
| Round W10: can't reach Coral before sign-in | Screens › Sign in and setup |
| Round W11: libmpv startup dialog | Desktop › libmpv dialog |
| Track rows lose the ··· button | Components › Track rows, Menus; Desktop (touch) |
| Round W12: player bar links and ··· | Components › Player bar |
| Round W13: Up next panel | Components › Up next panel |
| Rulings after the W12/W13 web build | Components › Player bar, Up next panel; Motion (tooltip) |
| Light-mode album glow | Colour › Cover glow |
| Sidebar highlight and ∞ | Layout › Sidebar; Components › Up next panel |
| Round W14: Discography pills | Screens › Discography |
| Desktop: Up next panel clears caption buttons | Desktop › Window |
| Round W16: no cover vs loading | Components › Cover tile; Desktop (system artwork) |
| Round W15: album card hover | Components › Cards; Colour › Dominant colour (with the reference code) |
| Refactoring UI rules | Layout (radii, spacing); Type (sizes); Colour (shadows, secondary on washes); Components (See all, settings groups); Screens › Playlists (empty) |
| Round W17: album page header | Components › Page header; Screens › album page (separator) |
| Sign in and Sign out share one button | Components › Card button |
| Desktop rulings | Components › Toasts, Cards (focus) |
| Rulings from the desktop Windows QA run | Components › Up next panel (drag); Screens › Sign in and setup; Screens › Settings › Music folders |
| Total lengths | Copy |
| Round W18: disc headers | Components › Track rows |
| Round W19: artist merge | Screens › Settings › Manage artists; Components › Menus (Merge with…) |
| Round W20: More like this on the playlist page | Screens › playlist page |
| Round W21 and W21 on desktop: track radio | Screens › Track radio (desktop differences inside) |
| Round W22 and W23: hide a track | Screens › Settings › Hidden from recommendations; Components › Menus, Toasts |

## Rules that a later round changed

The later rule stays, the earlier one goes:
- Sign-in button: the 50 px accent pill → the shared card button.
- Up next panel: the cover sleeve with title and heart → the panel without art.
- Row ··· on hover → no ··· on mouse layouts. The Up next panel header loses its ··· too.
- Player bar heart → the ··· menu.
- Album header text at the bottom → text at the top, buttons at the bottom.
- Toast radius 24, banner radius 20 → 12.
- "Various artists" → "Various Artists".
- Disabled text at .38 and .35 → opacity .4.
- Menu shadow `0 16px 48px …` → level 2.
- The glow mask kept upright → the turned mask with the light-mode fade.
- Offline "downloads only" (iOS) → show everything, grey what is missing.
- "X (Y under the spacing steps / type scale / radii)": Y is the rule. Each Y is checked in the code.

Cases where the README is unclear and the code decides. Each is listed in the report with the value kept:
- **Sign out colour.** The Refactoring UI part says "error-coloured text". The Settings part and the card button
  say the brand text colour. `index.css:834` (`.card-button`) uses `--brand-text`. Brand text stays.
- **See all at narrow widths.** "See all is in the brand text colour" (narrow) and "See all links are text colour,
  600, everywhere". To be checked in `index.css`.
- **Desktop "server not set up" line.** The sign-in part has "This server hasn’t been set up yet. Use Coral’s web
  UI to complete setup."; the Windows QA part has "This server isn't set up yet. Finish setting it up in a browser
  at <host:port>." To be checked in Coral.Desktop.
- **Server can't be reached.** The W6 card or the Offline pill. The README says the card stays on web (W10) and
  the pill replaces it on desktop. To be checked in both clients.
- **Discography pill list.** W3 lists seven pills, W14 four, then six types. The type list (Albums, EPs, Singles,
  Featured in, Remixer in, Appears in) is the later rule. To be checked in the code.
- **Status "draft for the user's approval"** on track radio (desktop) and hide a track (web, desktop). The code
  has them built, so they are rules like the others.
More cases found while writing go to the report.

## Values

Every value I move is checked against `src/clients/Coral.Web/src/index.css`, `src/clients/Coral.Desktop/Theme`
(`Palette.cs`, `CoverColors.cs`, `Motion.cs`) and `src/clients/Coral.iOS/Coral/UI/Theme.swift`. Existing
"code: …" notes stay. Where a README value differs from the code and no later round explains it (for example the
toast padding: README `0 8 0 10`, `index.css:430` `0 24px 0 9px`), the README value stays and the report lists it.
No value is changed and no look is added.

## Copy in the READMEs

The README prose follows the copy rule: short sentences, no "X, not Y", no "instead of", no dash asides, no
colon followed by an explanation where a full stop works. UI strings quoted in the README are exact app copy, so
they stay word for word, even where they break the rule ("What’s already loaded keeps playing, …"). Changing them
is a code change. The report lists them as a follow-up.

The web README has no "Not designed" lines. The iOS "Approved but not built" section stays.

## How I test it

- Line counts before and after (`wc -l`).
- A grep for round names, codes, hashes and dates over the three files, with no hits:
  ```
  grep -nE '\b[RW][0-9]{1,3}[A-Za-z]*\b|[Rr]ounds? [0-9W]|final ?[0-9]+|(^|[^#0-9A-Fa-f])[0-9a-f]{7,}\b|20[0-9]{2}-[0-9]{2}-[0-9]{2}|[Rr]uling|Overseer|[Ff]inding [0-9]|\bQA\b|Stop [0-9]+|delegated|\b[Bb]oards?\b'
  ```
  `\b` before "board" keeps "keyboard" and "onboarding" out, so the grep can come back empty.
- A rule check: a script lists every number with a unit, every hex and rgba/hsl colour, and every quoted string in
  the old and new web README, and diffs the two sets. Each value that is gone must be an earlier rule that a later
  one replaced, or history. The report lists them.
- Each section heading of the new web README is in the order above.
- `grep` for links to old headings in the repo, outside `docs/plans`.

## Open questions

- Old plans in `docs/plans` name rounds ("Round W22 in `docs/design/web/README.md`"). I leave them, since they are
  records of past tasks.
- UI strings in the README that break the copy rule stay as the app shows them. A later code task can change them.
