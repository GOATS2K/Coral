# 229: Web design fits the web: settle where the README and the app differ

## Goal

The user's principle (2026-12-15): the design language comes from iOS, and each app feels at home on its platform.

- From iOS: colour, materials, type feel, tone, and what makes a component Coral's.
- From the platform: density, control sizes, menus, hover, focus, keyboard, pointer, dialogs and windows.

This task:
1. Puts the principle at the top of `docs/design/web/README.md` and adds the matching line to `docs/design/ios/README.md`.
2. Settles every web value where `docs/design/web/README.md` and Coral.Web differ. After it, the README and the code say the same thing, and the web has no "(code: …)" remarks.
3. Lists places where the web app feels like a phone app on a big screen, with a proposal each. Nothing there changes in this task.

Desktop-only values (Palette.cs, window chrome, the Desktop section, Offline pill) stay for the follow-up task.

## How the choices were made

The README has its own Spacing rule (4, 8, 12, 16, 24, 32, 48, 64; values between two steps go up) and Radii rule (4 small art, 8 cards/rows/fields, 12 menus/panels/toasts, 16 dialogs). Most "(code: …)" values are the code already following those two rules, while the older line still carries an iPhone value (10, 14, 6, 20, 28). A steady 4/8 grid is how web apps are built and keeps one rhythm across the page, so where the code follows the scale, the code wins. Where the code has a stray value (toast 9, a 2px step dot) or the README's choice works better with a mouse, the README wins, and the code changes.

The narrow layout (<768) follows iOS by rule. Its two differences are listed too.

## The table

"Code" means the README line changes to match the code. "README" means the code changes. "New" means neither had it.

### Shell and sidebar

| What | README | Code | Choice | Why |
|---|---|---|---|---|
| Sidebar padding | 20 12 16 | 24 12 16 | Code | On the scale |
| Regions table: "Coral", search field, nav rows | 20/700, r10, r10 | 22/700, r8, r8 | Code | The same values as the Sidebar lines below it |
| Brand row gap | 10 | 12 | Code | On the scale |
| "Coral" in the brand row | 20/700 | 22/700 | Code | The type sizes map 20 to 22 |
| Search field | r10, padding 0 10 | r8, padding 0 12 | Code | Fields are r8; on the scale |
| Search field focus | not in the rule | inset 1.5px brand ring | Code, as a rule | A visible focus state for keyboard users |
| Nav rows | r10 | r8 | Code | Rows are r8 |
| Nav hover | not in the rule | Row hover fill | Code, as a rule | Mouse users need hover |
| Pinned rows | r10 | r8 | Code | Rows are r8 |
| Favourites tile, playlist mosaics (32px) | r6 | r4 | Code | Small art in the sidebar is r4 |
| Account row gap | 10 | 12 | Code | On the scale |
| Top bar on scroll | "Code:" remark | Glass, blur, bottom hairline | Code, as a rule | Already the behaviour |
| Sections apart (Home, album, artist) | 40 | 48 | Code | On the scale; 40 is between steps |

### Colour and surfaces

| What | README | Code | Choice | Why |
|---|---|---|---|---|
| Menu, toast, tooltip and dialog edge, light | inset .5px `rgba(17,24,33,.12)` | `.10` | Code | The same value as the Hairline token, one less colour |
| Grid/list switch fill | `.04` dark, `rgba(17,24,33,.04)` light | Row hover fill (`.06`) | Code | Uses a token; the difference is not visible |
| Token note "Code: the web keeps these as CSS variables" | remark | — | Keep as a plain pointer, without "Code:" | It names the variables; nothing differs |
| Floating glass light "(code)" | remark | values | Drop "(code)" | Nothing differs |

### Cards, headers, rows

| What | README | Code | Choice | Why |
|---|---|---|---|---|
| Card grid | 6 columns, Albums row gap 28 (code: auto-fill 150 min, gap 24) | auto-fill, 150 min, gap 24 | Code | It gives the README's 6, 4 and 4 columns at the three widths; one row gap everywhere |
| Card title | 10 below the art | 12 | Code | On the scale |
| Header pills | padding 0 18 0 14 | 0 24 0 16 | Code | On the scale; a wider click target |
| Clear pill | padding 0 18 | 0 24 | Code | Same |
| Artist header: buttons | 20 below the title | 24 | Code | On the scale |
| Artist header tile | r16, Tile fill | r8, Pill fill | Code | Same radius as album and playlist covers in that place; the Pill fill stays visible on the wash |
| Queue header layout | Same as album (title at the top, buttons at the bottom) | Everything at the bottom | README | One page header for album, playlist and Queue |
| Artist cell tile (48px) | r8 | r4 | Code | Small art in rows is r4, the same as the 48px art in the album list next to it |
| Artist cell gap | 14 | 16 | Code | On the scale |
| Tablet album header | buttons 16 below the text, 28 below the header | buttons level with the cover's bottom (the `hero top` layout), 32 below | Code | The same header as at desktop width; on the scale |

### Player bar and Up next

| What | README | Code | Choice | Why |
|---|---|---|---|---|
| Centre group gap | 6 | 8 | Code | On the scale |
| Control row gap | 20 | 24 | Code | On the scale |
| Seek row gap | 10 | 12 | Code | On the scale |
| Up next toggle on | Tile fill, accent glyph | Pill fill, text glyph | New: Pill fill, accent glyph | The fill shows "on" at a glance on the glass bar. The accent glyph matches the other on states (shuffle, repeat, autoplay) |
| Artwork hover | "darkens slightly (code: brightness(.85))" | `brightness(.85)` | Code, as the value | Nothing differs |
| Title tooltip | padding 6 10, own shadow, 8 above the bar | padding 8 12, level 2 shadow, 6 above the title | Padding and shadow: code. Position: 8 above the title (README's 8, the code's anchor) | On the scale; one shadow level for floating things; a tooltip sits next to what it names |
| Player ··· menu "Artists" header | padding 6 10 2 | 8 12 2 | Code | Lines up with the menu items |
| Up next panel padding | 16 12 0 | 16 12 24 | Code | The last row clears the bottom edge |
| More like this header | 16 above | 24 | Code | On the scale |

### Menus, toasts, banners

| What | README | Code | Choice | Why |
|---|---|---|---|---|
| Menu padding | 6 | 8 | Code | On the scale |
| Menu items padding | 0 10 | 0 12 | Code | On the scale |
| Menu separators | margin 5 10 | 8 12 | Code | On the scale; lines up with the items |
| Toast padding | 0 8 0 10 with an action, 0 16 0 10 without | 0 24 0 9 always | New: 0 4 0 8 with Undo, 0 16 0 8 without | On the scale. With Undo, the 12 inside the button plus 4 puts the text 16 from the edge, the same as without |
| Toast cover | r5 | r4 | Code | Small art is r4 |
| Toast surface and shadow | Menu glass, own shadow | Floating glass (`--float-glass`, blur 14 saturate 1.8, `--float-edge`: top highlight, 1px edge, level 2 shadow) | Code | The user's choice (design review): keep the glassy glow. Banners use it too. The README's toast line names the floating glass |
| Undo | text button 34 tall, padding 0 14 | text with padding 4 0 4 8 | New: 32 tall, padding 0 12, r8 | A real click target on the grid |
| Banner padding | 10 12 10 14 with a button, 10 20 10 14 without, 10 16 10 14 offline | 12 12 12 16 always | 12 12 12 16 with a button, 12 16 without | On the scale; one rule, no offline special case |
| Offline banner width | 480 | 520 | Code | One banner width |
| Banner button | padding 0 14 | 0 16 | Code | On the scale |
| Track radio toast | padding 0 16 0 10 | toast rule | Toast rule | Same toast |

### Dialogs and fields

| What | README | Code | Choice | Why |
|---|---|---|---|---|
| Dialog buttons | padding 0 20 | 0 24 | Code | On the scale |
| Text field | r10, padding 0 14 | r8, padding 0 16 | Code | Fields are r8; on the scale |
| Text field focus ring | accent text dark, accent fill light | fixed coral | README | It matches the dialog's primary button, which takes the cover accent |
| Caret 1.5 wide, 20 tall (field and folder add row) | rule | browser caret | Drop the rule | The browser draws its own caret |
| Artist chooser rows | gap 14, r10, tile r6, separators from 66 | gap 16, r8, tile r4, 66 | Gap, radii: code. Separators from 68 (code changes) | On the scale; 68 is where the name starts |
| Make one artist / Merge dialog width | 480 / 440 | 420 | Code | One dialog width; only the wizard needs 520 |
| Merge wizard result rows | about 54 tall | 52 | Code | Row height on the scale |
| Checkbox and radio | 20px custom, brand fill | 18px native, tinted with the accent | Code | Native controls keep the browser's keyboard and screen reader behaviour |
| Chosen radio row | Pill fill | Row hover fill (same as hover) | README | Hover and chosen must look different with a mouse |

### Pills, states, screens

| What | README | Code | Choice | Why |
|---|---|---|---|---|
| Small pills, segment pills | padding 0 14 | 0 16 | Code | On the scale |
| Search pills | 28 below | 32 | Code | On the scale |
| Discography pills | 28 below | 32 (the search pills' row) | Code | On the scale; the same pill row as Search |
| Favourites pill row, empty page | 28 below | 24 | Code | One tab-row spacing |
| Page title on list pages, Discography h1 | 20 below | 24 | Code | No page uses 20; on the scale |
| Hidden from recommendations h1 | 8 below | 12 | Code | On the scale |
| Top result | padding 20 | 24 | Code | On the scale |
| Top result tile | r12 | cover r8, person r12 | Code | Covers are r8 |
| Skeleton bars | r6 | r4 | Code | On the radius scale |
| Offline card | padding 0 8 0 16, gap 14, 28 below | 8 8 8 16, gap 16, 32 below | Code | On the scale; the vertical 8 lets it wrap |
| Sign-in field row gap, separators | 14, from 50 | 16, from 50 | Gap: code. Separators span the full width of the group (code changes) | The user's choice (design review): rules in cards run edge to edge |
| Step indicator | gap 6, full-radius pill and dot, light dot `.22` | gap 8, r2, light `.2` | Gap and light colour: code. Shape: README (code changes to full radius) | Pills and dots are round in Coral |
| Add button (setup) | padding 0 10 | 0 12 | Code | On the scale |
| Can't reach Coral line | 6 under the title | 8 | Code | On the scale |
| Development card | padding 12 14, Card fill | 12 16, `.04` dark | Padding: code. Fill: README (code uses the Card fill) | On the scale; one token |
| No music | illustration 28 below, button padding 0 28 | 32, 0 32 | Code | On the scale |
| No music button, light glow | `.2` | `.3` in both | README | The light glow rule |
| Playlists tiles | 40 below | 48 | Code | On the scale |
| No playlists row | 72 tall, 56 tile, 17/600, padding 0 4 | 56 tall, 40 tile, 15/600, padding 0 12 | Code | The same row size as other rows on the page |
| Tracks count line | 20 below | 24 | Code | On the scale |
| Find in tracks | padding 0 10, r10 | 0 12, r8 | Code | Same as the search field |
| Settings rows | gap 14, separators from 52 (16 on cards without icons) | gap 16, from 52 (16 without icons) | Gap: code. Every separator spans the full card width (code changes) | The user's choice (design review): rules in cards run edge to edge. This covers Settings, Account, Sessions, Music folders and Manage artists cards. The desktop Downloads cards follow in the desktop task |
| Streaming quality ⌄ gap | 6 | 8 | Code | On the scale |
| Account page circle gap | 20 | 24 | Code | On the scale |
| Rename footnote | 12 under the field | 8 | Code | It belongs to the field |
| Hidden track rows | gap 14, separators from 70 | 14, 70 | Gap 16; separators full width (code changes) | On the scale; rules in cards run edge to edge |
| + Merge other artists… row | gap not given | 10 | 12 (code changes) | On the scale |
| Play on pill | padding 0 12 0 10, gap 6 | 0 12, gap 8 | Code | On the scale |
| Device rows | padding 0 10 | 0 12 | Code | On the scale |
| Volume row | gap 10, padding 0 12 4 44 (lined up with the names) | gap 12, padding 0 12 4 44 | Gap: code. Padding 0 12 4 12: the speaker glyph lines up with the device glyphs (code changes) | The user's choice (design review): the volume row lines up from the icon |
| Play on hint | inset 44 (lined up with the names), 10 below | inset 44, 12 below | Padding 8 12 12: the whole menu width, from the icon edge (code changes) | The user's choice (design review): the line uses the whole width |

### Found in the build (a second check of the README against the code)

A read of the whole web README against `index.css` and the components found more values that differed. All keep the code, so nothing on screen changes.

| What | README | Code | Choice | Why |
|---|---|---|---|---|
| Tablet content padding, top bar | 0 24, top bar 0 24 0 16 | 0 32, top bar 0 32 0 24 | Code | One gutter on mouse layouts |
| Cover glow, light | opacity .35 | .5 | Code | The light mask already fades it |
| Dot grid, light | 50% | 30% | Code | One value |
| Playlist wash and glow | 600, glow from 150, 450 tall | 640, from 160, 480 tall | Code | The same as the album page |
| Page header cover shadow | `0 16px 40px rgba(0,0,0,.35)` | level 1 | Code | One of the four shadow levels |
| Recently played and Discography sections | 32 apart | 48 | Code | One section spacing |
| Your most played columns | gap 24 | 48 | Code | Two lists side by side need the wider gap |
| More like this header in the Up next panel | 16 above | 16 (an inline style over the CSS 24) | Code, 16 | The first README edit in this build wrote 24 by mistake; this puts it back |
| Floating glass shadow | `0 8px 24px rgba(0,0,0,.35)` | level 2 | Code | One of the four shadow levels; the toast line already says level 2 |
| Play on pill edge | glass pill edge | no edge | Code | No visible change on the glass bar |
| Playlist header ··· menu | 220 wide | 248 | Code | The standard menu width |
| Music folders rows (Settings) | 56 | 52 | Code | Settings rows are 52 |
| Skeleton row title bars | 200 to 360 | 140 to 260 | Code | No visible difference that matters |
| Skeleton pills | 12 below the bars | 24 | Code | The column gap plus its margin |
| Sort and ··· menus | 8 under the button | 4 | Code | One menu offset everywhere |
| Device menu | 8 above the player bar | 8 above the control | Code | It anchors to the control |
| Settings row chevron | 18px | 16px | Code | No visible change |
| Disc headers, narrow | padding 16 | 12 | Code | The rows keep 12 at every width |
| Empty playlist wash | ground at 630 | 640 | Code | The playlist wash height |
| Lit pinned row | not said | Tile fill, name in the text colour | Code, as a rule | It was not written down |

Left out on purpose: the design wash stops in "Washes" are a reference for the formula, and the back/forward circles' missing pill edge is not a contradiction.

### Narrow (<768)

| What | README | Code | Choice | Why |
|---|---|---|---|---|
| Sections apart | 28 | 32 | Code | iOS artist sections are 32 too |
| Card art | r10 | r8 | Code | Cover art is r8 at every width |
| Sign-in column top | 140 | 120 | Code | Keeps Sign in above the phone keyboard |

## What changes

### Docs
- `docs/design/web/README.md`:
  - A new first rule under the title, in the README's short words: "Coral has one look, and each app fits its platform. Colour, materials, type, tone and the look of each component come from iOS. Density, control sizes, menus, hover, focus, keyboard, pointer, dialogs and windows come from the platform." (Line: — → this.)
  - The intro drops "Where the web code … uses another value, the line says so with "code:"" for the web. The Palette.cs part stays until the desktop follow-up.
  - Every line in the table gets the chosen value. All web "(code: …)" and "Code:" remarks go. The desktop ones (Offline pill gap, Offline popover, Windows caption buttons, Palette.cs) stay for the follow-up.
- `docs/design/ios/README.md`: one line near the top (— → after): "iOS sets Coral's design language. The web and desktop apps take it and adapt it to their platform."

### Code (built already as the design, in this commit)
- `src/clients/Coral.Web/src/index.css`: toast and Undo padding (the toast keeps the floating glass); banner padding; Up next toggle; tooltip offset; field focus ring (and the unused `--coral-ring` goes); chooser separators from 68; separators in cards (Settings rows, sign-in group, hidden tracks) span the full width, and the now unneeded `left: 0 !important` on the merge-other row goes; step dots; dev card fill; no-music light glow; Play on volume row and hint from the icon edge (12); chosen radio row; merge-other gap.
- `src/clients/Coral.Web/src/pages/Queue.tsx`: the header uses `hero top`, like album and playlist.

No copy changes. No endpoints change.

## Tests

- `bunx eslint .` in Coral.Web.
- Before and after screenshots, 1440×900, dark and light, cropped to each change (on the task):
  - States with music (toast, Up next toggle, Queue header, tooltip, Play on menu, banner, dialog ring, Settings, Manage artists, Merge dialog): the coral test server.
  - First run (step dots, sign-in field separators) and Home with no music: a scratch Coral.Api with an empty data folder (`dotnet run --no-launch-profile`, `CORAL_Paths__Data` a new temp folder), shot before and after registering.
  - Can't reach Coral with the development card: `bun dev` with `CORAL_API` pointing at a port with nothing on it.
  - Lines that only change in the README (offline banner, Add button, Can't reach line spacing) have no visible change, so they have no screenshot.
- After approval: check every changed line in the README against `index.css` once more, and grep the README for "code:" (only desktop lines may remain).

## Web feel: things to pick from (no change in this task)

Most useful first.
1. **Keyboard shortcuts.** There are none outside menus. Proposal: Space play/pause, ←/→ seek, Shift+←/→ previous/next, "/" or Ctrl/Cmd+K to focus Search.
2. **Icon buttons have no hover and no name on hover.** `.ib` has no hover state and only an aria-label. Proposal: the Row hover fill on hover, and a tooltip with the label after 500 ms, using the title tooltip's look.
3. **Track rows are not links.** Only the artist names in a row are. Proposal: make the album name (or the title) a real link, so middle-click and "Open in new tab" work.
4. **No multi-select.** Proposal: Click selects a row, Shift and Ctrl/Cmd extend it. The row menu then acts on all selected rows.
5. **Hidden scrollbars** in the sidebar and the Up next panel (`scrollbar-width: none`). Proposal: thin scrollbars on mouse layouts.
6. **Text size is fixed in px.** The browser's font size setting has no effect, only page zoom does. Proposal: move type to rem with 15px as the base.
7. **No drag to playlists.** Proposal: drag rows, cards and the player's track onto a sidebar playlist to add them.
8. **Tab title** shows the track only on Now playing. Proposal: "▶ Title · Artist" in the tab title while playing, on every page.
9. **No copy on right-click.** Rows replace the browser menu, so there's no way to copy a link. Proposal: "Copy link" in the album, artist and playlist menus.
10. **Volume ignores the mouse wheel.** Proposal: the wheel over the volume slider changes it by 5%.

## Open questions

- Light mode: the chosen radio row's Pill fill (`.07`) is close to the hover fill (`.06`). Default if there is no answer: keep `.07`. The radio dot shows the choice, and the Pill fill is the token used for chosen things elsewhere.

## Design review changes (2026-12-15)

- Toasts and banners keep the floating glass with its glow. Only the padding and the Undo button change.
- Separators inside cards run the full width of the card: Settings rows, the sign-in and setup field group, hidden tracks, Manage artists. Menus, the Play on menu and the artist chooser dialog keep their inset separators, since they are not cards. The README's lines for these cards say "full width" (Settings, Account page, Sessions, Music folders, sign-in field group, Hidden from recommendations).
- The Play on volume row lines up from the device icon (left padding 12). 
- The Play on hint ("Open Coral on another device to play there.") uses the whole menu width: padding 8 12 12, from the icon edge.
