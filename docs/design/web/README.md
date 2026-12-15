# Coral big-screen design: web and Avalonia desktop (Round W1)

The user approved this for the proof of concept on 2026-12-04: "All boards are approved for the proof of concept."

This file is the whole design. There are no pictures: every size, colour and state is written here. Values come from the approved designs. Where the web code (`src/clients/Coral.Web/src/index.css`) or the desktop palette (`src/clients/Coral.Desktop/Theme/Palette.cs`) uses another value, the line says so with "code:".

- **iOS rules:** behaviour, copy and states not covered here come from `docs/design/ios/README.md`.
- **Anything not covered:** a screen, state, menu or dialog the rules do not cover is designed first in code on its kiruna task (requireDesigns). The user approves it from screenshots. Never invent UI.


- **Copy rule** (the user, 2026-12-06, for all screens): "Keep your copy brief, accessible to non-English native speakers and do not use negative contradictions like "this, not that" or "Nothing is lost; they continue when the folder is back"." Short sentences, common words, one idea each. No "X, not Y", no reassurance lines, no filler, idioms or dash asides.

## Big-screen flow (both platforms)

| Region | Spec |
|---|---|
| Sidebar | 240px. T1 logo (34px) + "Coral" 20/700. Search field 36px, r10. Nav rows Home / Artists / Albums / Playlists: 40px, r10, 22px icon + 15/600 label. The active row has a pill background and coral text. Below a hairline: Favourites, Recently played, then playlists with 32px 2×2 mosaics, rows 44px. Bottom: account initial circle, username, Settings gear. |
| Top bar | 64px over the content: back/forward circles 36px, and page actions (sort, New playlist) on the right. Transparent at rest; frosted with a hairline once content scrolls under it. |
| Player bar | 88px, full window width, frosted glass with a top hairline. Left (300px): 56px art r6, title 15/600, artist 13 link, heart. Centre (520px): shuffle, prev, 40px accent play/pause circle, next, repeat, gap 20; seek bar 4px with times 12px tabular. Right (300px): Up next toggle, volume icon + 96px slider, expand. |
| Now playing panel | 360px on the right, opened by the Up next toggle. Sleeve layout: full-bleed 360px art with close and ··· glass circles, and a glass panel attached below holding the title 22/700, artist, heart, "Up next" (4 rows, See all → Queue page), and "More like this" with the ∞ autoplay toggle. Content reflows to 4 cards per row. Round W13 replaces the sleeve. |
| Page header | Album, Artist and Queue: the cover Wash behind the top ~600px, with the blurred upside-down cover as an overlay. 232px art (Artist: person-glyph tile; Queue: 2×2 mosaic), title 48/700 −0.025em, artist 17/600, details 13. Pills: Play/Pause (accent) and Shuffle (glass), plus 40px heart and ··· circles. |
| Track rows | 52px, r8 hover background, number column 24px. On hover the number becomes ▶ and ··· shows. The playing row has an accent title and bars. Duration 13 tabular. |
| Card rows | 6 columns at desktop width, gap 24, art r8 with a 0.5px inner edge, title 15/600, subtitle 13. Section header 22/700 with a baseline "See all" / "See discography". |

Breakpoints:
- **Desktop (≥1024):** the layout above.
- **Tablet (768–1023):** a 76px icon rail replaces the sidebar, and the player bar drops volume.
- **Narrow (<768):** the iOS layout: floating glass tab bar plus a search circle, and a 56px mini player pill with a 2px progress line. The mini player's artwork matches iOS: 34px, radius 8, with 14px from the pill's left end, 10px between art and text, and 10px on the right (the user: "Artwork looks weird in the mini player compared to iOS").

## Tokens

| | Dark | Light |
|---|---|---|
| Ground | `#0F1318` | `#E3E9EF` |
| Text | `#EEF2F6` | `#111821` |
| Secondary | `#9AA3AE` (on ground), `hsl(h 16% 82%)` on washes | `#4F5A67` (on ground and on washes) |
| Accent fill | `hsl(h 85% 66%)`, dark text `#10141A` on it | `hsl(h 35% L)`, white text on it |
| Accent text | `hsl(h 85% 85%)` | `hsl(h 35% L)`, the same colour as the fill |
| Accent glow (under accent pills) | `0 6px 18px hsla(h,60%,50%,.3)` | the same at `.18` |
| Brand (nothing playing / nav) | `#FF6B5E`, active nav text `#FF8A7F` | `#7C403C` |
| Hairline | `rgba(255,255,255,.08)` | `rgba(17,24,33,.10)` |
| Glass (bars) | `rgba(22,27,34,.72)` blur 24 saturate 1.6 | `rgba(236,241,246,.80)` |
| Pill / tile | `rgba(255,255,255,.13)` / `.08` | `rgba(17,24,33,.07)` |
| Glass pill edge (pills, round buttons) | `inset 0 1px 0 rgba(255,255,255,.18)` | `inset 0 0 0 .5px rgba(17,24,33,.08)` |
| Field (search, Find in tracks) | `rgba(255,255,255,.07)` | `rgba(17,24,33,.06)` |
| Dialog text field | `rgba(255,255,255,.06)` | `#FFFFFF` |
| Row hover | `rgba(255,255,255,.06)` | `rgba(17,24,33,.06)` |
| Slider track (seek, volume) | `rgba(255,255,255,.16)` | `rgba(17,24,33,.10)` |
| Art inner edge | white 12% | `#111821` 10% |
| Sidebar (web, Linux) | `rgba(255,255,255,.025)` over the ground (`#14181D`) | `#EAEFF4` |
| Card / settings group | `rgba(255,255,255,.05)` | `rgba(255,255,255,.55)` with an inset 1px hairline |
| Menu, toast and tooltip glass | `rgba(30,35,43,.88)` blur 30 saturate 1.6, inset .5px `rgba(255,255,255,.12)` | `rgba(246,248,250,.92)`, inset .5px `rgba(17,24,33,.12)` |
| Dialog | `#1B2027`, inset .5px `rgba(255,255,255,.12)` | `#F1F4F7`, inset .5px `rgba(17,24,33,.12)` |
| Scrim | `rgba(0,0,0,.55)` | `rgba(17,24,33,.28)` |
| Error | `#FF8A80` | `#A3352E` |
| Selected segment | `#EEF2F6` fill, `#0F1318` text | `#111821` fill, `#E3E9EF` text |
| Round buttons over art | `rgba(10,12,16,.32)` blur 16, glyph `#F4F6F8` (`.55` where 3:1 must hold over white covers) | the same |
| Skeleton bars | `rgba(255,255,255,.06)` | `rgba(17,24,33,.07)` |

- **Code:** the web keeps these as CSS variables in `index.css` (`--ground`, `--pill`, `--pill-edge`, `--tile`, `--field`, `--row-hover`, `--track`, `--edge`, `--sidebar`, `--chip-on`). Palette.cs holds the fixed ones. Palette.cs `Hover` is `.08` dark and `rgba(17,24,33,.06)` light; the designs draw row hover at `.06` dark. Palette.cs has no menu glass, dialog, error, settings group or scrim colours.
- **Light accent L** starts at 36% and drops in 0.5% steps until it reaches 4.5:1 against the light Wash top `hsl(h 32% 84%)`. That leaves 36% for reds, blues and purples, and goes down to about 30% for yellows and greens (hues roughly 30–195). White on the fill then passes for every hue too. Added 2026-12-04 after the desktop worker measured about 3:1 for yellow covers.
- **Hue** comes from the cover: pick by area × colourfulness, ignoring near-black and near-white. With no colourful area, fall back to coral (hue 5).
- **Dark wash stops** at 0 / 45% / 70% / 100% of the wash height: `hsl(h 40% L)`, with L capped so luminance stays ≤ .075 / .055 / .032 before the ground. On the designs the stops are `hsl(h 40% 35%)`, `hsl(h−2 36% 30%)`, `hsl(h−6 30% 19%)`, then the ground. The hue drifts 2 and 6 degrees down the wash.
- **Light wash:** `hsl(h 32% 84%)` to `hsl(h 22% 88%)` at 55%, then the ground.
- **Wash heights:** Home 520px, album 640px, artist 560px, playlist, Queue and Discography 600px, sign-in and setup 630px. The wash starts at the sidebar's right edge and spans the content width. The Up next panel has its own wash over its full height.
- **Cover glow** (album, playlist and Queue headers): the cover image, 1200 wide and 480 tall (450 on playlist and Queue), from 160px down (150 on playlist and Queue), rotated 180°, `blur(60px) saturate(1.8)`, blend mode overlay, opacity .5 dark and .35 light. Mask: black to transparent, from 30% down. See "Light-mode album glow ends above the track list" for the mask fix.
- **Dot grid:** 20px, .5px dots `#46505c`/`#3a434e` at 30% (light: `#B9C3CD`/`#C6CED7` at 50%). The two dot colours alternate, offset by 10px. It covers the whole content area, over the wash. Sign-in and setup draw it at 35%.
- **Type:** Inter only, weights 400/600/700. Bold only at 20px and up, except short labels. Tabular figures for times and counts.
- **Contrast:** text must reach 4.5:1, measured on rendered pixels.
- **Focus:** a 2px ring, offset 2. Web code draws it in the accent (`outline: 2px solid var(--accent)`).

## Layout and components (from the W1 boards)

These are the base screens at 1440×900 (desktop), 834 wide (tablet) and 390×844 (narrow). Later rounds change some values: the Refactoring UI rules (radii, spacing steps, type sizes, shadows) win over the numbers here. Where they do, the line gives both.

### Type roles

| Role | Size / line height, weight | Extra |
|---|---|---|
| Page title (h1) | 34/41, 700 | letter spacing −.02em, 24 below (20 on list pages) |
| Header title (album, playlist, artist, Queue) | 48/56, 700 | −.025em |
| Section header (h2) | 22/28, 700 | −.01em, 16 below |
| Dialog and empty-state title | 22/28, 700 | |
| Header artist line | 17/24, 600 | text colour |
| Group header (Settings, panel) | 17/22, 600 | |
| Body, row title | 15/20, 400 | |
| Card title, button label, See all | 15/20, 600 | |
| Explainer and empty lines | 15/22, 400 secondary | |
| Subtitle, details, row second line | 13/18, 400 | secondary |
| Seek times | 12, tabular | secondary |
| Rail and tab bar labels | 10, 600 | |

The sidebar "Coral" is 20/700 on the board (code: 22, from the type scale).

### Page frame (desktop)

- The sidebar is 240 wide and runs from the top to the player bar. The content column fills the rest (1200 at 1440 wide). The player bar spans the full width under both.
- Content padding is 0 32 (the gutter). The top bar inside it has padding 0 32 0 24 and gap 8.
- The page starts at y 64, under the top bar. Headers sit 8 below the top bar.
- Sections are 40 apart (Home, album, artist). Recently played and Discography sections are 32 apart.
- Before the first play there is no player bar (W6).

### Sidebar

- Padding 20 12 16 (code: 24 12 16). Background: the Sidebar token, with a 1px hairline on its right edge (`inset -1px 0 0`).
- Brand row: 40 tall, padding 0 8, gap 10 (code: 12), 16 below. Logo 34px.
- Search field: 36 tall, padding 0 10, gap 8, r10 (code: r8 and padding 0 12), the Field fill, an 18px magnifier and "Search" 15px, both secondary. 16 below. Code: focus draws an inset 1.5px ring in the brand colour.
- Nav rows: gap 2 between rows, 40 tall, padding 0 12, gap 12, r10 (code: r8), 15/600. Icons 22px, stroke 1.75 (the active icon 1.9).
- Active nav row: the Tile fill (`.08` dark, `rgba(17,24,33,.07)` light) with brand text (`#FF8A7F` dark, `#7C403C` light). Code: hover is the Row hover fill.
- Separator: 1px hairline, margin 16 12.
- Pinned rows: gap 2, 44 tall, padding 0 12, gap 12, r10, 14px name (code: 13 and r8). The list scrolls when it is long.
  - Favourites: a 32px tile, r6 (code: r4), `#FF6B5E` (light `#7C403C`), white 16px heart.
  - Recently played: a 32px tile in the Tile fill with an 18px clock in the text colour.
  - Playlists: 32px 2×2 mosaics (16px quarters), r6 (code: r4), with the art inner edge.
- Account row: 44 tall, padding 0 4 0 8, gap 10 (code: 12), 8 above. Initial circle 28px, 14/700 (code: 13), then the username 14/600 (code: 13), then the 36px Settings gear (20px glyph, secondary) at the right end.

### Top bar

- 64 tall. Back and forward are 36px circles in the pill fill with 18px chevrons. Forward shows its chevron in the secondary colour when there is nothing to go forward to.
- Page actions sit at the right, gap 8: icon buttons are 36px with the glyph in the text colour. "New playlist" is a 36px glass pill, 14px label (code: 13), with a + glyph.
- Code: when content scrolls under it, it takes the Glass fill and blur and a 1px hairline at its bottom.

### Card grid

- At 1440 the grid has 6 columns, gap 24 both ways (Albums page row gap 28; code: auto-fill with a 150px minimum, gap 24). Cards are 169px wide.
- With the Up next panel open (840 content) the grid has 4 columns of 176px.
- Tablet (758 content) shows 4 columns of 165px.
- Art is square, r8, with the art inner edge as a .5px inset outline.
- Title 15/20 600, 10 below the art (code: 12), one line with "…". Subtitle 13/18, one line, secondary (the wash secondary on washed pages).
- Playlist cards use a 2×2 mosaic with square quarters and the subtitle "N tracks".
- Section header row: h2 and the "See all" link on a shared baseline, 16 above the cards. See all is 15/600.

### Page header (album, playlist, Queue)

- A row aligned to the bottom, gap 32, margin 8 0 32 (Artist: 40 below).
- Cover 232px, r8, the art inner edge, shadow `0 16px 40px rgba(0,0,0,.35)`.
- Text column with gap 2: title, artist link, details line (13/18, wash secondary, tabular), then the button row 20 below (Round W17 moves the text to the top of the column).
- Button row gap 12. Pills are 40 tall, padding 0 18 0 14, gap 8, r20, 15/600, 18px glyph (code: padding 0 24 0 16, full radius).
  - Play / Pause: the Accent fill with on-accent text and the accent glow.
  - Shuffle and Clear: the Pill fill with the glass pill edge. Clear has padding 0 18 and no glyph.
  - ♡ and ··· circles: 40px, the Pill fill with the glass pill edge.
- Artist header: a 232px person tile, r16, the Tile fill, the glyph in the secondary colour. No artist line, no details line.
- Queue header: a 232px 2×2 mosaic of 116px quarters, the title "Queue", the details "15 tracks · 1 h 12 min", then Pause, Shuffle and Clear.

### Track rows

- Lists have −12 side margins so row text lines up with the page edge. 48 below the list.
- Row: 52 tall, padding 0 12, gap 16, r8.
- Number column 24 wide, centred, 15px in the secondary colour.
- Title 15/20 400 in the text colour, one line with "…". A second line, when the row has one, is 13/18 secondary.
- Duration 13, tabular, secondary, at the right end.
- Rows with art (playlist, search, Queue, artist, Up next): a 40px cover, r4, with the art inner edge, in place of the number.
- **Hover:** the Row hover fill. The number becomes a ▶ glyph in the text colour.
- **Playing:** the title and the bars use the accent text colour (light: see "Playing row text, light"). The bars are three 3px bars, r1, gap 2, in a 14px box, at 55%, 100% and 70% height. On a row with art, the bars sit on the cover over a `rgba(0,0,0,.45)` layer, in white.
- **Greyed** (offline, not downloaded) and **disabled**: the whole row at .4.
- Artist page "Your most played": two columns of rows with art, column gap 24, the album name as the second line.
- Queue rows: a drag handle glyph in the secondary colour first, then the 40px art, title and artist.

### Player bar

- 88 tall, padding 0 16, gap 16, the Glass fill and blur, a 1px hairline on its top edge.
- Left group 300 wide, gap 12: 56px art r6 (code: r8, from the Refactoring UI radii), then title 15/20 600 and artist 13/18 secondary, then a 36px heart (W12 makes it ···).
- Centre group 520 wide, gap 6 (code: 8): the control row with gap 20 (code: 24), then the seek row.
  - Shuffle and repeat: 36px buttons with 18px glyphs, secondary. Previous and next: 36px with 20px filled glyphs in the text colour.
  - Play/pause: a 40px circle in the Accent fill with an 18px on-accent glyph.
  - Seek row, gap 10 (code: 12): elapsed time right-aligned in 36px, the bar, then the remaining time ("-3:03") in 36px. The bar is 4 tall, r2, the Slider track, with the elapsed part in the Accent fill.
- Right group 300 wide, gap 4: Up next (20px glyph), volume (20px glyph), the 96px volume slider (4 tall, fill in the text colour, 8 to its right), then the expand button (18px glyph). All glyphs secondary.
- Up next toggle when on: the Tile fill with the glyph in the accent text colour (light `hsl(h 35% 36%)` on `rgba(17,24,33,.07)`). Code: the Pill fill with the glyph in the text colour.

### Search page

- Scope pills first, 28 below them: 32 tall, padding 0 14, r16, 14/600 (code: 13/600, padding 0 16), gap 8. The selected pill uses the Selected segment colours. The others use the Pill fill with the glass pill edge.
- Then a two-column row (2 : 3, gap 32): "Top result" and "Tracks".
  - Top result card: 216 tall, padding 20, r12, the Pill fill with the glass pill edge. The content sits at the bottom, gap 16: a 96px tile (r12, Tile fill, person glyph for artists), then the name 28/34 700 (−.02em) and its kind ("Artist") 13px secondary.
  - Tracks: rows with art; the second line reads "Artist · Album".
- Then "Albums" as a card row with See all.

### Playlists page

- The h1, then three pinned tiles in a 3-column grid, gap 16, 40 below.
- Tile: 80 tall, padding 0 16, gap 16, r12, the Pill fill with the glass pill edge. A 48px icon tile (r8), the name 17/22 600, a 13px secondary line, and a chevron in the secondary colour at the right.
  - Favourites: a `#FF6B5E` tile with a white heart. Line: "86 tracks · 14 albums · 9 artists".
  - Recently played: a Tile-fill tile, no second line.
  - Tracks: a Tile-fill tile. Line: "12,480 tracks".
- Then "Your playlists" as a card grid.

### Tablet (834 wide)

- The rail is 76 wide: padding 16 8, gap 4, the Sidebar fill and hairline. Logo 36px with 4 above and 16 below.
- Rail items: 60×56, r12, the icon over a 10/600 label, gap 2. Home, Artists, Albums, Playlists, Search. The active item uses the active nav colours. The initial circle (28px) sits at the bottom.
- Content: padding 0 24. The top bar has padding 0 24 0 16.
- Album header: 180px cover, gap 24, title 34/41, buttons 16 below the text, 28 below the header.
- Player bar: left group 240, centre 360, right group with Up next and expand only.

### Narrow (390 wide)

- Title bar 52 tall: the page name 17/600 centred, and the 32px initial circle (15/700) 16 from the right.
- Content starts at y 64. Sections are 28 apart, padding 0 16, header 12 above the cards. See all is in the brand text colour.
- Card rows scroll sideways: 150px cards, gap 12, r10 art.
- Tab bar: 274×62 at left 16, bottom 18, r31, padding 0 4. Items fill the width, 54 tall, r27, the icon over a 10/600 label, gap 1. The active item is the Pill fill with brand text.
- Search circle: 62px at right 16, bottom 18.
- Floating glass (tab bar, search circle, mini player): `rgba(28,33,40,.42)` blur 14 saturate 1.8, edge `inset 0 1px 0 rgba(255,255,255,.28), inset 0 0 0 1px rgba(255,255,255,.12)` and shadow `0 8px 24px rgba(0,0,0,.35)`. Light (code): `rgba(236,241,246,.55)` with `inset 0 1px 0 rgba(255,255,255,.6), inset 0 0 0 1px rgba(17,24,33,.08)`.
- Mini player: left and right 16, 88 above the bottom, 56 tall, r28, gap 10. A 2px progress line in the Accent fill along its top edge. Title 15/600 and artist 13 secondary, then 40px Pause and Next buttons. The art follows the breakpoint rule above (34px, r8).

## Avalonia desktop

- Same flow and tokens as the web. Set `ExtendClientAreaToDecorationsHint=true` and draw your own chrome.
- **macOS:** `TransparencyLevelHint=AcrylicBlur` (native blur) shows behind the sidebar only; the content area paints the solid ground. Sidebar tint `rgba(22,26,32,.66)` dark, `rgba(236,240,244,.60)` light. The traffic lights take the sidebar's top 52px.
- **Windows 11:** `Mica` behind the sidebar, tint `rgba(15,19,24,.80)` / `rgba(227,233,239,.80)`. Caption buttons are 46×32 at the top right; the sidebar's top padding is 44px.
- **Linux, or no blur available:** a solid sidebar (`rgba(255,255,255,.025)` over the ground, or `#EAEFF4` light).
- **Mini player window:** 320×440. 320px art with an expand glass circle (back to the full window); panel with title, artist, heart, seek bar and the five controls.
- **Window:** drawn at 1440×900. Corners r12 on macOS and r8 on Windows. Edge and shadow: `0 0 0 .5px rgba(255,255,255,.14), 0 30px 80px rgba(0,0,0,.45)` dark; light uses a `rgba(17,24,33,.16)` edge with the same shadow. The sidebar keeps its right hairline.
- **macOS traffic lights:** three 12px circles, gap 8, at left 20 and top 20, over the sidebar. Colours `#FF5F57`, `#FEBC2E`, `#28C840`, each with an inset .5px `rgba(0,0,0,.2)` edge.
- **Windows caption buttons:** three 46×32 buttons flush at the top right, no gap and no fill at rest. Glyphs are 16px, stroke 1.2, in the text colour: minimize is a line, maximize an 11px square with r1.5, close an ×. Code: glyphs at rest are the secondary colour with stroke 1.25. Hover fills the button with `rgba(255,255,255,.10)` dark or `rgba(17,24,33,.08)` light, and the glyph turns the text colour. Close on hover is `#C42B1C` with a white glyph. Pressed looks the same as hover.
- **Sidebar blur** (how the design shows the system blur): macOS blur 60 saturate 1.7, Windows blur 90 saturate 1.3, under the tint.
- **Mini player layout:**
  - The window background is a cover-hue wash over the full 440px (stops at 0, 45%, 70%, 100%).
  - Art 320×320 at the top, square corners. A 72px scrim over its top: `rgba(8,10,14,.45)` to transparent. The traffic lights sit at 20/20 over the art.
  - Expand button ("Back to the full window"): a 32px circle at right 12, top 10, `rgba(10,12,16,.32)` with blur 16, 16px glyph in `#F4F6F8`, in both themes.
  - Panel below the art: padding 12 16 0, tint `rgba(15,19,24,.14)` dark, `rgba(236,241,246,.35)` light.
  - Title row, gap 8: title 15/20 600 with "…", artist 13/18 in the wash secondary, then a 32px heart in the text colour.
  - Seek bar 4px, r2, 10 above, the Slider track with the Accent fill. No times.
  - Controls 8 below, spread across the width: shuffle and repeat (36px, wash secondary), previous and next (36px), and the 40px accent play/pause.

## Rules carried over from iOS (don't break them)

- Say "track", never "song". Use sentence case, except "Various Artists", which is title-cased everywhere (user ruling, 2026-12-04).
- No artist images: use the person-glyph tile.
- No grey detail text on section headers, and no subtext under titles.
- No file specs in the UI, and no monospace fonts.
- **Playback context:** the album or playlist page the queue was started from shows Pause on its accent pill while playing.
- **More like this:** a tapped track plays from More like this and never joins the queue. Show 10 rows, then a "Show more" pill (+10, up to 90). Autoplay (∞) is on by default.
- **Album page:** the details line starts with the genre when more than half the tracks share it. "More by <artist>" follows the iOS R71 rules (at most 4 releases, See discography). Compilations read "Various Artists", with each track showing its own artists. With 2+ artists the artist line opens a chooser; on desktop it is the W4 artist chooser dialog.
- **Search:** pills All / Tracks / Albums / Artists, and Top result has no Play button.
- **Queue:** drag handles always shown, no ⊖ circles. Removal is the row's ··· menu on desktop (swipe on touch).
- **Covered in later rounds:** track menus (W4), Settings (W5), sign-in (W2), the Artists, Albums and playlist pages (W3), empty, loading and error states (W6), and Play on (W8). Downloads exist on desktop only (W7). The full-window Now playing exists only at narrow widths; a big-screen version needs a design first.

## Round W2: sign-in and first-run setup (2026-12-04, delegated)

- **Layout:** a centred 360px column (400px for the setup steps) on the coral (hue 5) Wash plus the dot grid. The T1 mark is 96px (120px at narrow width), with "Coral" 34/700 under it. Fields sit in one glass group: 52px rows, a 22px icon, 17px text, and separators inset to the text. The button is 50px full width; it stays disabled (pill background, 38% text) until every field is filled.
- **Position:** on a 1440×900 window the column starts at top 190. Narrow: 16 from each side, top 140.
- **Wash:** dark `hsl(5 40% 34%)` at 0, `hsl(3 36% 29.5%)` at 283, `hsl(359 30% 19%)` at 441, the ground at 630. Light `hsl(5 32% 84%)` to `hsl(5 22% 88%)` at 346, the ground at 630. Dot grid at 35%.
- **Logo block:** gap 8 between the mark and "Coral" (line height 1.2, −.02em), 32 below.
- **Field group:** r12, the Card fill (`rgba(255,255,255,.05)` with an inset 1px `.08` edge; light `rgba(255,255,255,.55)` with a `rgba(17,24,33,.10)` edge).
  - Row: 52 tall, padding 0 12 0 16, gap 14. Icon and placeholder in the secondary colour. Separators start 50 from the left.
  - Password row: a 32px eye button at the right ("Show password"). Masked dots are 20px with 4px letter spacing.
  - Error field: a 1.5px ring in the error colour around the group (r12), the field's icon in the error colour, and a trailing warning icon ("Problem with this field"). The error line is 15px in the error colour, margin 12 4 0.
- **Button (first design):** 20 below the group, 50 tall, r25, 17/600, accent with `0 8px 24px hsla(5,70%,55%,.3)` (light .2). "Sign in and Sign out share one button" replaced it on the sign-in pages.
- **Step indicator:** gap 6, 24 below. Active: a 20×6 pill, r3, `#FF8A7F` (light `#7C403C`). Inactive: a 6px dot, `rgba(255,255,255,.28)` (light `rgba(17,24,33,.22)`). The step title is 22/28 700, centred, 16 below.
- **Folder rows (setup):** 56 tall, the path 17px, the count 13px tabular secondary, a hairline under each. The add row shows a 2×20 accent caret and a text "Add" button (17/600, 40 tall, padding 0 10, .4 while disabled).
- **Web sign-in:** Username and Password only. The web app is served by the server itself, so there's no Server field. On a failed login (401), the Password field gets a 1.5px ring and a warning icon, and "Username or password is incorrect" shows under the group. Error colour is `#FF8A80` dark, `#A3352E` light.
- **Web first run (`/api/auth/status` → requiresSetup):** two steps with a step indicator (a 20px active pill and a 6px dot).
  1. "Create the admin account": Username and Password, then Continue. This calls register.
  2. "Add your music": one list of folders, each row showing its track count or "Scanning", then an add field with the placeholder "/path/to/music" and Add (disabled while the field is empty), then Done. Done goes to Home, which shows its scanning state.
- **Desktop (Avalonia) sign-in:** sits inside the window chrome. Fields are Server, Username and Password. The column sits at top 90 in a 1040×720 window.
  - An unreachable server gives a ring on Server and "Can’t reach this server".
  - When the server needs setup, a line under the group reads "This server hasn’t been set up yet. Use Coral’s web UI to complete setup.", the same copy as iOS R20. It is 15/20 secondary, and Sign in stays disabled.

## Round W3: library pages (2026-12-04, delegated)

These rules are for desktop widths. At narrow widths every page follows its iOS counterpart (`docs/design/ios/README.md`).

- **Every page:** an h1 34/700, with page actions (sort, grid/list switch) as top-bar icons.
- **Grid/list switch:** a group with padding 2, gap 2, r20, fill `rgba(255,255,255,.04)` (light `rgba(17,24,33,.04)`). Each button is 32px. The selected one has the Pill fill with the glass pill edge and a text-colour glyph; the other has a secondary glyph. The sort button is 36px with the glyph in the text colour.
- **Playlist:** like the album page. The header is a 232px 2×2 mosaic, the title 48/700, then "Playlist · N tracks · M min" and Play, Shuffle, ···. Rows have 40px art, title, artist and duration, with ··· on hover. The wash takes the hue of the first cover.
- **Favourites:** no art header. Segmented pills Tracks / Albums / Artists, with Play and Shuffle on the right of the same row. The Albums tab is the card grid; the Artists tab uses the Artists-page cells.
  - Segment pills: 32 tall, padding 0 14, r16, 14/600, gap 8, the search scope pill style. The row has 24 below (28 on the empty page).
- **Recently played:** card grids grouped by day: Today, Yesterday, then Earlier this week and Earlier this month. Playlists show their mosaic with the subtitle "Playlist".
- **Tracks:** the h1, then the count line 13px ("7,661 tracks"). A "Find in tracks" field (320px) sits left of Play and Shuffle. Sort is in the top bar. There's no letter index.
  - The h1 has 4 below, the count line 20 below. The field is 36 tall, padding 0 10, r10, the Field fill, an 18px glyph and a 15px placeholder.
- **Artists:** a 4-column grid of 64px cells: 48px person tile, name 17/400, "N albums". Sort is in the top bar.
  - Grid: column gap 24, row gap 4, −12 side margins. Cell: padding 0 12, gap 14, r8 (the Row hover fill on hover). Person tile r6 (r8 under the Refactoring UI radii), the Tile fill, glyph in the secondary colour. Name 17/22.
- **Albums:** the 6-column card grid, row gap 28. The top bar has sort plus the grid/list switch; the list view uses the iOS R32AlbumsList rows.
- **Discography:** reached from See discography. The h1, then **filter pills** All / Albums / EPs / Singles / Featured in / Remixer in / Appears in (W14 below), then sections with 22/700 headers and cards subtitled "Album · 2019". The wash is the newest release's hue. The top bar has sort plus the grid/list switch.
  - The pill row has 28 below. Sections are 32 apart. The wash is 600 tall.
- **Playlist header values:** wash 600 tall; the glow image starts 150 down and is 450 tall. Row ··· (before the W12-era removal) was 32px.

### Rulings after W3 (2026-12-04, delegated)

- **Account initial in dark mode:** `#10141A` text on the `#FF6B5E` circle (6.7:1). White on it only reached 2.8:1. Light mode keeps white on `#7C403C`.
- **Sort menus:** the iOS R32 glass menu with a checkmark.
  - Albums: Recently added / Title / Artist / Year.
  - Artists: Name / Most releases (`releaseCount`, highest first, ties by name; sorted by the server so it holds across pages).
  - Tracks: Title / Artist / Album.
  - Discography: Newest / Oldest / Title.
  - No option without data behind it.
- **Recently played, beyond "Earlier this month":** one group per month, labelled with the month name ("November"), plus the year when it isn't the current year ("November 2025").
- **Artists cells** (revised 2026-12-05; the user: "Appears on is a unnecessary specification. Releases is enough, all album types are relevant.", then "A. Approved." / "B. Yes, iOS as well."): the line under the name is "N releases" or "1 release", from the artist list's `releaseCount`. There is no "Appears on" line.
  - `releaseCount` is computed by the server: the number of distinct albums the artist is linked to in any role (album artist, track artist on a compilation, featured, remixer), of any type (album, EP, single, mini album, compilation). Every listed artist has at least 1, so there is no 0 state.
  - The apps never count from the album list: it carries only album artists, which is what made some artists look like 0.
  - Until the server field ships, the apps keep the previous count; nothing changes on screen before then.
  - iOS uses the same field and copy.
- **Various Artists is not an artist** (approved 2026-12-05; the user: "1. Yes. VA is not a valid artist."): the server leaves it out of the artist list and its sorts, on every client. Compilations stay under Albums and on each real artist's page under Appears in. A compilation's artist line reads "Various Artists" as plain text, not a link. "Go to Artist" on a compilation track opens that track's own artist (the chooser when there are several), never Various Artists (as iOS final45). On an album's menu, "Go to Artist" lists the album's artists without Various Artists. It is left out for compilations (type Compilation, or more than 3 album artists in the Main role; remixers and featured artists never count: the same test that makes the album page read "Various Artists". A remix album with 1 Main artist and 27 remixers is not a compilation), and whenever no artist remains. Each track's own artist stays reachable from the track menu.

## Round W4: menus, the queue toast and the artist chooser (2026-12-04, delegated)

These rules are for desktop and tablet. At narrow widths every menu is the iOS bottom sheet (R34TrackMenu).

- **One menu, two ways in:** a row's or card's ··· (hover) and right-click open the same menu. ··· anchors it under the button with its right edge aligned to the button's; right-click opens it at the pointer. It flips to stay inside the window. Right-click only replaces the browser menu on rows, cards, artist cells and the player bar's track; everywhere else the browser's own menu stays. Shift+F10 and the Menu key open it on the focused row.
- **Look:** 248px wide (submenus 232), padding 6, r12. Background `rgba(30,35,43,.88)` dark / `rgba(246,248,250,.92)` light, blur 30 saturate 1.6, a .5px edge and a shadow. Items are 36px, r8, an 18px icon in the secondary colour, and 15px text. The highlighted item gets the pill background. Group separators are 1px hairlines inset 10px. Destructive items use the error colour (`#FF8A80` / `#A3352E`) for text and icon. A submenu shows a chevron, opens beside its item (to the left when there's no room on the right), and lines its first item up with its parent item.
- **Menu details:**
  - Item: padding 0 10, gap 12 between icon and label. Labels stay on one line and end in "…". A submenu chevron is 16px, secondary, at the right end.
  - Highlighted item (pointer, keyboard, or an open submenu): `rgba(255,255,255,.13)` dark, `rgba(17,24,33,.07)` light. A destructive item keeps its error colour.
  - Separator: margin 5 10.
  - Edge: inset .5px `rgba(255,255,255,.12)` dark, `rgba(17,24,33,.12)` light. Shadow: level 2 from the Refactoring UI rules. The first design used `0 16px 48px rgba(0,0,0,.5), 0 2px 8px rgba(0,0,0,.3)` in dark.
- **Keyboard:** arrow keys move, Enter picks, → and ← open and close a submenu, and Esc closes and returns focus to whatever opened the menu.
- **Track:** Play next, Add to queue, Add to playlist ›, Add to favourites / Remove from favourites, a separator, then Go to Album and Go to Artist. Hide Go to Album on that album's own page. With 2+ main artists, Go to Artist becomes a submenu of their names (iOS R79). In a playlist, a last group holds "Remove from playlist" (destructive). No Download on web.
- **Add to playlist ›:** New playlist, a separator, then the playlists with 24px mosaics, most recently changed first. Mosaics have r4 and 12px quarters.
- **Queue row:** Play next, Add to playlist ›, Add to favourites, a separator, Go to Album, Go to Artist, a separator, then Remove from queue (destructive, no confirmation).
- **Album (card or page ···):** Play next, Add to queue, Add to playlist ›, Add to favourites, a separator, then Go to Artist (a submenu with 2+ artists). A focused card gets a 2px ring in the text colour while its menu is open.
- **Artist:** Play next, Add to queue, Add to favourites, a separator, then Discography.
- **Playlist header ···:** Rename, Add to queue, a separator, then Delete playlist (destructive; its confirmation dialog comes in Round W5). This menu is 220px wide.
- **Toast:** after Play next or Add to queue, a 48px glass pill centred over the content, 20px above the player bar. It shows the cover at 30px, "Playing next" or "Added to queue" in 15/600, and Undo in accent text. A toast with an action (Undo) lasts 8 seconds; one without lasts 4. Every toast stays while hovered or while its button has keyboard focus, and the timer starts again when it leaves. A new toast replaces the old one. This applies to every toast, including Merged, Kept apart and "X is one artist". Use `role="status"`.
  - **Toast details:** centred on the content area (from the sidebar's right edge to the window's right edge), its bottom 108 from the window bottom. Padding 0 8 0 10 with an action, 0 16 0 10 without. Gap 12. Cover 30px, r5. Text 15/600 on one line. Radius 12 (see "Desktop rulings"; the first design used 24).
  - Surface: the Menu glass. Shadow `0 12px 36px rgba(0,0,0,.45)` dark, `0 10px 30px rgba(17,24,33,.16)` light, plus the .5px edge.
  - Undo: a text button, 34 tall, padding 0 14, 15/600, in the accent text colour (light `hsl(h 35% L)`).
- **Album artist chooser:** clicking the artist line on an album with 2+ album artists opens a centred 400px dialog. The background is `#1B2027` dark / `#F1F4F7` light, r16, over a scrim of `rgba(0,0,0,.55)` dark / `rgba(17,24,33,.28)` light. It has the title "Artists" 22/700 and a 32px close circle. Rows are 60px: a 40px person tile, the name 17px and a chevron, with separators inset to the text. Esc, × or a click on the scrim closes it; focus is trapped inside while it's open.
  - Padding 16 12 12. Header padding 0 4 8 12. The close circle uses the Pill fill with the glyph in the text colour.
  - Rows: padding 0 12, gap 14, r10 (Row hover fill on hover). Person tile r6, the Tile fill, an 18px glyph in the secondary colour. Name 17/400. Chevron in the secondary colour. Separators start 66 from the left and stop 12 from the right.
  - The scrim covers the whole window, sidebar and player bar included.
- **Avalonia:** the same menu, drawn by the app (a styled ContextMenu, not the native one), so it looks the same on macOS and Windows.

## Round W5: playlist dialogs, playlists sort, Settings (2026-12-04, delegated)

At narrow widths these follow their iOS counterparts: R19 New playlist, R20 Settings and its pages.

- **Dialog (shared):** 420px centred, top 260. Background `#1B2027` dark / `#F1F4F7` light, r16, padding 24, over the same scrim as the artist chooser. Title 22/700, then the body, then the buttons right-aligned with gap 12. Buttons are 40px pills, 15/600: Cancel is glass, the primary is the accent fill: the playing cover's accent, or coral (hue 5) when nothing plays (shared with iOS, eaa4825), and destructive is the error colour filled, with `#10141A` text dark / white text light. Enter confirms, Esc cancels, focus is trapped, and on open focus goes to the field (or to Cancel when there's no field).
  - **Dialog details:** the title has 16 below; the body is 15/22 secondary. The button row sits 24 below the body. Buttons have padding 0 20. Edge: inset .5px `rgba(255,255,255,.12)` (light `rgba(17,24,33,.12)`). Shadow: level 4.
- **Text field:** 44px, r10, 17px. Background `rgba(255,255,255,.06)` dark / white light; a 1px hairline at rest and a 2px accent ring when focused.
  - Padding 0 14. The focus ring is the accent text colour in dark (`hsl(h 85% 85%)`) and the accent fill in light. The caret is 1.5 wide and 20 tall in the same colour.
- **New playlist:** opened from Playlists' "New playlist" pill and from Add to playlist › New playlist. A 72px tile with the note glyph sits next to the "Playlist name" field. Create stays disabled until the name has text. Opened from Add to playlist, the track goes into the new playlist and the toast reads "Added to <name>". After Create from the Playlists page, open the new playlist.
  - The tile is r8, the Tile fill, the glyph in the secondary colour, 16 from the field.
- **Rename:** the same dialog, titled "Rename playlist", with the 72px mosaic, the field prefilled and all of it selected, and Save. The mosaic has 36px quarters.
- **Delete:** "Delete <name>?" with the body "Deletes <name> on every device. The tracks stay in your library." (the iOS copy), then Cancel and "Delete playlist" (destructive). Afterwards go back to Playlists.
- **Playlists sort:** the sort icon in the top bar opens the W4 menu (220px) with a checkmark column: Recently changed (default), Recently added, Name. Its right edge lines up with the button's.
  - The menu top is 56 from the window top (8 under the button). Items are 36 tall, padding 0 10, gap 12. The check column is 18 wide and stays empty on unchecked rows.
- **Settings:** a page, not a dialog, reached from the sidebar gear. While Settings or one of its pages is open, the gear gets the active nav look (pill background, coral glyph). Content is a 640px column under the h1, made of cards: background `rgba(255,255,255,.05)` dark / `rgba(255,255,255,.55)` light, r12, hairline edge, 52px rows with a 22px icon, 15px text, value and chevron. Group headers are 17/600 in the text colour.
  - **Layout:** the h1 has 24 below. Cards are 28 apart (32 under the spacing steps). Group headers are 17/22 with 10 below (12 under the spacing steps).
  - **Rows:** padding 0 16, gap 14. The value is 15px secondary, tabular. The chevron is 18px, secondary. Separators start 52 from the left (past the icon). The account row's separator and the one before a card's last row span the full width.
  - **Account card:** a 76px row with a 52px initial circle, the username 17/600 and the role (desktop: `host · role`), leading to Account. Under it, Sessions with its count.
    - The circle is `#FF6B5E` with `#10141A` text 22/600 (light `#7C403C` with white). The username is 17/22, the role 13/18 secondary. Desktop example: "coral.home:7124 · Admin".
  - **Server (admins only):** Music folders (count) and Sound analysis ("N at once").
  - **App:** Appearance as an inline segmented control (Match system / Light / Dark), then Streaming quality with a value and a ⌄ that opens the W4 menu: Original, 320 kbps, 256 kbps, 192 kbps, 128 kbps. There's one quality, since there's no Wi-Fi/mobile split on big screens. No Equalizer and no Downloads on web.
    - The segmented control: a group with padding 2, gap 2, r17, the Pill fill. Each segment is 30 tall, padding 0 12, r15, 14/600. The selected one uses the Selected segment colours.
    - Streaming quality: the value "Original" and a ⌄, gap 6.
  - **Sign out:** its own card, centred 15/600 in the brand text colour.
- **Account page:** an 88px initial circle with the name 22/700 and the role, then a Username / Role card, then "Change password": a card with three fields (Current, New, Repeat new) and a right-aligned "Change password" pill, disabled until all three are filled and New matches Repeat.
  - The circle's letter is 34/600, gap 20 to the name. The role is 15px secondary. The Username / Role card has no icons; its separators start 16 from the left.
  - The password card has padding 16. Its three 44px fields are 12 apart, each with an inset 1px hairline.
- **Sessions page:** "This browser" (the desktop says "This computer") with no button, then "Other sessions": 64px rows with the device, a "kind · last seen" line, a glass Sign out pill, and a last row "Sign out all other sessions".
  - Each group has a 17/600 header. Row: the name 15/20, the line 13/18 tabular secondary ("Web · Active now", "iOS · 2 hours ago").
  - The Sign out pill is 32 tall, padding 0 14, r16, 14/600 (13 under the type scale), the Pill fill with the glass pill edge.
  - "Sign out all other sessions" is a 52px row, centred 15/600 in the brand text colour.
- **Music folders page:** the W2 setup list (path, count or "Scanning · n of m") ending in the add row (/path/to/music and Add), then a card with "Scan all folders now". Sound analysis follows iOS R20's page in the same column.
  - Rows are 56 tall with the path 15px. Add is a 40px glass pill, .4 while disabled. "Scan all folders now" is a 52px row, centred 15/600 in the brand text colour.
- **Sign out:** clear the session and show the sign-in screen, and stay there. Don't sign in again automatically, even when local-network sign-in would allow it. The next sign-in only happens when the user presses Sign in. On desktop, keep the Server field filled.

## Round W6: loading, empty and error states (2026-12-04, delegated)

At narrow widths these follow the iOS states (R15, R16, R17, R27). The copy matches iOS, with "Tap" changed to "Click".

- **Before the first play** there's no player bar, and the sidebar runs the full window height.
- **Home loading:** the h1, then a 22px ring spinner and "Loading your library…" 15px secondary. Show it only after 300ms; a faster load shows nothing.
  - Spinner: a 22px ring, stroke 2.4, round caps. The full circle is the hairline colour; a quarter arc on top is the secondary colour. 12 between the spinner and the text.
- **Home couldn't load:** the h1, then the server's message (or "Couldn’t reach the server.") 15px secondary, and a glass "Try again" pill; it reads "Trying…" while it runs. Every page that fails to load uses this pattern under its h1 (iOS R17PageError).
  - The message is 15/22, at most 520 wide, with 14 below (16 under the spacing steps). The pill is 40 tall, padding 0 20, 15/600, the Pill fill with the glass pill edge.
- **No music on the server (R27):** a coral (hue 5) wash, then a centred 420px column about 120px below the h1. It holds the stacked-squares illustration, "Add your music" 22/700, and "Point Coral at the folder on the server where your music lives. It finds new files on its own after that." A 50px accent pill, "Add a music folder", opens Settings › Music folders. Non-admins see the same text without the button, plus "Ask the server’s admin to add one." The sidebar has no playlists then.
  - Wash: dark `hsl(5 40% 34%)` at 0, `hsl(3 36% 29.5%)` at 279, `hsl(359 30% 19%)` at 434, the ground at 620. Light `hsl(5 32% 84%)` to `hsl(5 22% 88%)` at 341, the ground at 620.
  - Illustration: a 130×120 box with 28 below. Four shapes, back to front:
    - a 64px square, r12, at (4, 0), `#2A313A` dark / `#3A434E` light;
    - a 56px circle at (66, 22) filled with `conic-gradient(from 200deg, #cfe8ff, #f6d0ff, #d2fff0, #fff1c9, #cfe8ff)`;
    - a 64px square, r12, at (26, 22), `#FF6B5E`;
    - a 64px square, r12, at (46, 46), `#2A313A` dark / `#3A434E` light.
    - Each square has a .5px inner edge and the shadow `0 10px 24px rgba(0,0,0,.4)` (light .18).
  - The title has 8 below. The body is 15/22 secondary with 24 below. The button is 50 tall, padding 0 28, r25, 17/600, the Accent fill with `0 8px 24px hsla(5,70%,55%,.3)` (light .2).
- **Nothing played yet:** sections with data render normally. A section waiting on plays keeps its header and shows one secondary line instead. "New to you": "Play a few albums and music you haven’t heard yet that sounds like them will show up here." A section that's empty for any other reason stays hidden (W1 rule). The line is 15/22, at most 520 wide.
- **Page loading (album, artist, playlist):** a skeleton of the header (232px art block, title, details, two pills) and 8 row bars, in `rgba(255,255,255,.06)` dark / `rgba(17,24,33,.07)` light. No shimmer animation. Again, only after 300ms.
  - The page has no wash while it loads.
  - Header: the W1 header row. A 232px block, r8. A column with gap 12: a 420×44 title bar (r8), a 160×18 artist bar and a 240×14 details bar (r6). Then, 12 lower, two pills: 104×40 and 118×40 (full radius), gap 12.
  - Rows: 52 tall, padding 0 12, gap 16. Each has a 24×14 bar, a title bar between 200 and 360 wide (lengths vary per row), and a 36×14 bar at the right. All r6.
- **Server unreachable mid-session:** a 56px card above the h1 on whatever page is open. It shows a warning icon in the error colour, "**Can’t reach the server.** What’s already loaded keeps playing, and Coral reconnects on its own.", and Try again. It goes away by itself on reconnect. Controls that need the server (play something new, favourite) show the same card rather than failing silently.
  - The card has 28 below, padding 0 8 0 16, gap 14, r12, the Card fill with an inset 1px hairline. The first sentence is 600 in the text colour; the rest is 15px secondary on the same line. Try again is the glass pill.
- **Can't play a track:** the artist line in the player bar and in Now playing becomes "Can’t play this track · skipping" in the error colour, on one line. Then skip to the next track after 2 seconds (iOS behaviour). It uses the artist line's size: 13/18 in the player bar, 15/20 in the panel.
- **Now playing, nothing up next:** the Up next header with no See all, then "Nothing up next. More like this keeps playing when this track ends." With autoplay off, the line reads "Nothing up next." The More like this header keeps ∞. When the track has no analysis: "Coral hasn’t analysed how this track sounds yet. Similar tracks show up here once it has."
- **Favourites, empty tab:** the segmented control stays and Play/Shuffle hide.
  - Tracks: "Tracks you favourite show up here. Click ♡ in the player, on Now playing or in any track’s ··· menu."
  - Albums: "Albums you favourite show up here. Click ♡ on any album."
  - Artists: "Artists you favourite show up here. Click ♡ on any artist."
- **Playlists, none yet:** under "Your playlists", a "New playlist" row (56px plus tile) and "Make a playlist here, or with Add to playlist in any track’s ··· menu."
  - The row is 72 tall, padding 0 4, gap 16, 12 below. The tile is 56px, r8, the Tile fill, a + glyph in the text colour. The label is 17/600. The explainer is 15/22 secondary.
- **Search, no results:** centred, 120px down: "No results for “term”" 22/700 and "Check the spelling, or try an artist, album or track name." The column is 440 wide; the title has 8 below; the body is 15/22 secondary.
- **Queue:** "Clear" empties Up next only; the page then shows the playing track and the Up next empty line. Once the last track ends with autoplay off, the player bar stays, paused on that track.

### Rulings after W6 (2026-12-04, delegated)

- **Empty playlist page (iOS R19 pattern):**
  - **Header:** the 232px tile with the note glyph replaces the mosaic, and the wash is coral (hue 5).
  - **Details line:** "Playlist · 0 tracks".
  - **Buttons:** an accent "+ Add music" pill replaces Play/Shuffle. It focuses the sidebar Search field; every result's ··· has Add to playlist. The ··· circle stays, with Rename, then a separator, then Delete playlist. Add to queue is hidden while the playlist is empty.
  - **Body:** "You can also add tracks with Add to playlist in any track’s ··· menu." (15px secondary), 16px under the pills.
- **Narrow Playlists:** New playlist is a 36px + circle beside the sort button (iOS R19). Confirmed.
- **Narrow Appearance:** don't shrink the segments. Below 768 the row reads "Appearance › Match system" and opens an Appearance page as on iOS: two light/dark previews, then a "Match system" toggle with the footer "Follows your device’s light and dark setting." No settings text below 13px, and segment labels stay at 14px.

### Rulings from the user's iOS bug report (2026-12-04)

These apply to web and desktop.

- **Album cards:** the line under the title reads "Artist · Year" (for example "Satl · 2024"); with no year, the artist only. On a long line the artist truncates and the year stays whole. The user: "I have no way to distinguish between these collections… Please also display the year tag here."
- **"Various Artists"** is title-cased everywhere, replacing the earlier sentence-case "Various artists".
- **Track number 0** shows no number. The API will serve null instead of 0 (additive change by the Backend Agent); treat both as no number.
- **Up next and Queue** number rows by their position in the queue, not the album track number, and list them in queue order.
- **Album track order:** sort by disc number, then track number; a track with no track number falls back to its track index. The user: "Use discnumber.tracknumber by default, track index if no tracknumber is provided". The Backend Agent is adding this as a new additive sort field. Queues built from an album use the same order.

### Catch-up from iOS rounds 77–78 and findings 39/42 (2026-12-04)

- **Playing row text, light (iOS R77):** the playing track's title and bars start at hsl(h 35% 36%) and drop in 0.25% lightness steps until relative luminance is at most 0.11, so yellow, green and cyan covers clear 5:1 on the light surfaces. Reds and blues don't change.
- **Track change (iOS R78):** applies to the Now playing panel and the full Now playing view. The cover crossfades over 240 ms ease-out; title and artist go out in 120 ms and come in over 180 ms; the Wash and accent move over 400 ms ease-in-out; Up next overlaps the change. This applies to Next, Previous, autoplay and More like this clicks. With reduced motion, everything swaps instantly.
- **Album genre (finding 39):** until every server splits genre tags, cut each track's genre at the first ";", "/" or ",", trim it, then count. Travel Light reads "Dancehall · 2018 · …".
- **Previous (finding 42):** Previous restarts the track only after it has really played 3 s since the change. Ignore a late position report from the track before, otherwise Previous restarts the new track instead of going back.

### iOS Round 82: offline shows downloads only (2026-12-04)

This doesn't apply yet, because neither web nor desktop has Downloads, so there's nothing to show offline. The W6 "Can't reach the server" card stays. If desktop gains Downloads, adopt R82 as it is: lists show downloaded items only (hidden, not dimmed); albums read "<year> · N of M tracks downloaded"; Search shows an Offline pill and "Searching your downloads"; More like this and Sonically similar hide; anything not downloaded opens "This album isn't downloaded. It opens when Coral can reach <server> again." with Downloads and Try again; lists refill in place on reconnect.

## Round W7: Downloads on desktop (2026-12-04, user asked)

The user: "Desktop clients that aren't also hosting the server should be able to download music." Downloads exist only when the desktop app talks to a server on **another machine**. A server on this machine (localhost, 127.0.0.1/::1, or any of this machine's own addresses), whether hosted by the app or running as a separate process, gets no Downloads: the files are already on this disk. The user, 2026-12-05: "The Windows/Desktop is still showing the download functionality even though I'm using the localhost server." When the app hosts the server itself, everything is already on disk, so there's no Downloads row, no Download item and no offline mode. Web still has no Downloads. Behaviour follows iOS Stop 14, Round 62 and Round 82.

- **Progress ring (shared):** drawn in a 24 box: a circle of r 9, stroke 2.4, round caps, starting at 12 o'clock. The track is the hairline colour. The arc is the secondary colour in the sidebar and in track rows, and the accent text colour on the page's download circle and on the Downloads page.
- **Sidebar:** a "Downloads" row after Playlists, with a download glyph. While anything downloads, a 16px progress ring in the secondary colour sits at the row's right edge.
- **Album and playlist pages:** a 40px download circle sits after Shuffle, before ♡ and ···.
  - Idle: a ↓ glyph.
  - Downloading: an accent progress ring around a stop square. Clicking it stops the download, keeping the tracks already done.
  - Downloaded: a ✓ glyph. ··· holds "Remove download".
  - The circle is glass (the Pill fill with the glass pill edge). Glyphs are 20px. While downloading it holds a 24px ring with a 5×5 stop square (r1) in the middle, in the accent text colour.
- **Track rows:** a downloaded track shows a 16px ↓ in the secondary colour before its duration. The track downloading now shows a 16px ring there instead. The ↓ uses the fixed secondary grey `#9AA3AE`, stroke 1.75.
- **Menus:** track, album, artist and playlist menus get "Download" after Add to playlist. Once downloaded, it reads "Remove download", with no confirmation. The item is never hidden.
- **Quality dialog:** this is the W5 dialog at 440px. Its title is "Download <name>", with "N tracks · X GB free on this Mac" below it ("this PC" on Windows).
  - It offers two options: "Original quality", showing the format ("FLAC • 24-bit / 44.1kHz", or "FLAC • Mixed"), and "AAC 320 kbps" / "Converts lossless tracks". Each shows its size on the right, and the selected option has a 2px accent ring.
  - The buttons are Cancel and Download.
  - An already-lossy item offers Original quality only (iOS R62).
  - The dialog only appears when New downloads is "Ask".
  - Values: top 230. The subtitle is 15/22 secondary, 8 under the title and 20 above the options. Options are 68 tall, gap 12, padding 0 16, r12, fill `rgba(255,255,255,.06)` dark / white light, with an inset 1px hairline when not selected. The selected ring is the accent text colour in dark and the accent fill in light. Name 17/22 600, format line 13/18 secondary, size 15px secondary tabular.
- **Downloads page:** a 640px column. The h1 has 24 below. Cards use the Settings card style, 28 apart, with 17/22 600 section headers and 10 below them.
  - **Storage card:** "4.2 GB on this Mac" with a bar and a legend: Coral, Other, Free.
    - Padding 16. "4.2 GB" is 28/34 700, then "on this Mac" 15px secondary on the same baseline, gap 8.
    - The bar is 8 tall, r4, 12 above and 10 below. Coral is the Accent fill.
    - Legend: 13px secondary, gap 20. Each label has an 8px dot, 6 before the text.
  - **Downloading:** the current item shows a ring with a stop square, "5 of 8 downloaded · 4.2 MB/s", time left and a 4px bar. Waiting items show "Waiting · 188 MB" and an ×.
    - Current item: padding 12 8 14 16, 44px art (r6), gap 14, title 15/20, artist 13/18 secondary, a 36px stop button holding a 28px ring. The status line is 13px secondary, with "40 s left" at the right, margin 10 8 6 0. The bar is 4 tall, r2, track `rgba(255,255,255,.13)`, fill the Accent fill.
    - Waiting rows: 64 tall, padding 0 8 0 16. The × is a 32px button with a 16px secondary glyph.
    - Separators between items start 74 from the left (past the art).
  - **On this Mac:** 64px rows (artists get a person tile, playlists a mosaic) showing kind and count, with the size on the right. Hovering a row shows a trash button in the error colour.
    - Rows: gap 14, 44px art r6. Artists get a round 44px person tile in the Tile fill; playlists a 44px mosaic of 22px quarters. The second line reads "Kind · N tracks", plus " · 320 kbps" for converted items, 13px secondary. The size is 15px secondary.
    - Hover: the Row hover fill and a 32px trash button with an 18px glyph in the error colour. It is hidden at rest.
  - **Settings card:** "New downloads" opens a menu: Ask, Original quality or AAC 320 kbps. "Location" shows the folder path and "Change" (no ellipsis; the user: "Change... -> Change please"), which opens the system folder picker.
    - New downloads: a 52px row, the value 15px secondary, then a 14px ⌄. Location: a 56px row, padding 0 10 0 16, the label, then the path in 15px secondary (right-aligned, middle-truncated), then Use default when it shows, then Change. Separators in this card start 16 from the left.
    - Change is a 32px glass pill, padding 0 14, 14/600 (13 under the type scale).
    - When the folder isn't the default (~/Music/Coral), a quiet text button **Use default** sits before Change; it moves the files back, as Change does. It is 13/600 secondary text.
    - **Folder unavailable** (drive unplugged, no permission): downloading pauses and nothing is lost. At the top of Downloading, a notice with an alert icon: "Downloads paused. Coral can’t save to <path>. Connect the drive or choose another folder." (path middle-truncated to one line). No line under Location in this state, so the message appears once. Items read "Paused · 5 of 8 downloaded" and "Paused · 188 MB". The notice and the Paused states clear by themselves when the folder returns.
      - The notice is a card in the Pill fill, r12, a 16px alert icon in the error colour, and 13/18 text in the text colour. The paused item's ring shows a small dot in its middle in place of the stop square.
    - **Change to a folder Coral can't write:** nothing changes, no dialog. The line under Location reads "Coral can’t write to “<folder name>”. Choose another folder." until the next Change. The footnote reads "Ask shows the quality choice each time. Downloads keep playing when Coral can’t reach the server."
      - The line is 13px in the error colour, inside the card under Location. The footnote is 13/18 secondary under the card, padding 0 16, 28 below.
  - **Last:** "Remove all downloads" in the error colour, which asks for confirmation in a W5 dialog. It is a 52px card, centred 15/600.
- **Offline or server unreachable (iOS R82, revised):** the user: "Do not hide missing files, you are misrepresenting their collection." On every page an "Offline" pill (cloud-slash glyph) sits at the right of the top bar, in place of the W6 server-unreachable card, with no text beside it. Clicking the pill opens an anchored popover reading "Coral can’t reach <server>. Downloaded music plays; the rest comes back when it reconnects.", with a Try again button. The pill's accessibility label carries the same text.
  - The pill: 32 tall, padding 0 12, r16, gap 6, the Pill fill with the glass pill edge, a 16px cloud-slash glyph and "Offline" 14/600 (13 under the type scale) in the text colour. It is first in the top bar's right group.
  - Code: the popover is the W4 menu surface (r12, .5px menu edge, menu shadow), 300 wide, padding 16, 8 under the pill with its right edge on the pill's. It holds the explanation in 13/20, then Try again 16 below. Try again is the 40px W5 dialog button in the Pill fill and reads "Trying…" while it retries. The pill's glyph and label are 8 apart.
  - Every list and page shows the whole collection: the sidebar playlists, Artists, Albums, Playlists, Search, and album and artist pages. Items with no local files are greyed (opacity .4), don't play, and still open. Partly downloaded items look normal.
  - On an album or playlist page, missing tracks are greyed, and downloaded tracks keep their ↓. The details line reads "<year> · N of M tracks downloaded".
  - With nothing downloaded on the page, Play and Shuffle are disabled at .4. Play then takes the Pill fill in place of the accent.
  - More like this and Sonically similar hide, since they need the server. The download circle and server-only actions dim to .4.
  - Search shows no extra text: "Only downloaded music plays" lives only in the Offline pill's popover and accessibility label.
  - If a page's data was never cached, use the W6 error state with Downloads and Try again.
  - Everything restores in place on reconnect.

### iOS Round 83 on desktop: "Downloaded only" (2026-12-04)

The user: "Allow the user to show only offline content on those screens too." This applies to desktop in remote-server mode only.

- **Artists, Albums and Playlists:** the sort menu gets a separator, then a "Downloaded only" checkbox row. While it's on, the sort button is filled (text-colour circle with a ground-colour glyph), and its label reads "Sort and filter, Downloaded only on".
  - The "Downloaded only" row uses the same ✓ column as the sort options.
- **Search:** an icon toggle (the ↓ glyph, 36px circle, filled while on) after the scope pills.
- **Behaviour:** the setting is per screen, remembered, and works online too. By default everything is listed, with missing items greyed while offline. Home and album pages are never filtered.
- **Empty states (shared copy with iOS):** the W6 empty layout with a title and one pill button, no subtitle (the user: "Remove the subtitle copy. The button is enough.").
  - Search, nothing downloaded matches: "Nothing downloaded matches “<term>”" with a "Show everything" pill that turns the filter off.
  - Albums, Artists or Playlists with nothing downloaded: "Nothing downloaded yet" with a "Show all <albums|artists|playlists>" pill that turns the filter off.

### iOS R75 caption update (2026-12-04)

- **Untagged track numbers:** a track with no number tag shows no number, never "0" and never a made-up 1…n. Its order comes from the API's `sortIndex`.
- **Compilations:** on a Various Artists album, Up next (panel and Queue page) shows each track's own artist, as the Queue does, never "Various Artists".

### Rulings after W7 (2026-12-04, delegated)

- **Remove all downloads:** a W5 dialog. Title "Remove all downloads?". Body "This removes <size> of music from this Mac. You can download it again later." ("this PC" on Windows). Buttons: Cancel and a destructive "Remove all".
- **Playlist page offline:** the details line reads "Playlist · N of M tracks downloaded".
- **Storage bar colours:**
  - Dark: Other `rgba(255,255,255,.32)`, Free `rgba(255,255,255,.13)`.
  - Light: Other `rgba(17,24,33,.28)` (#47111821), Free `rgba(17,24,33,.07)` (#12111821). The legend labels carry the meaning, so the faint Free swatch is fine.

### Shared offline rulings from iOS (2026-12-04, iOS commit 18552a5)

- **One disabled opacity, on web and desktop:** everything greyed or disabled uses opacity .4: buttons, pills, rows, cards and icons. It replaces the W5 disabled-button text colour (`rgba(…, .38)`) and any .35.
- **Clicking a greyed item offline is never silent (desktop):** show the W4 toast (the queue toast's surface and position) with a cloud-slash glyph. The text matches iOS:
  - a track: "<title> isn’t downloaded" / "It’ll play when you’re back online.". Use the full title, including "(feat. …)". The first line wraps to at most two lines in a toast up to 480px wide, which grows past 48px when needed. If it still doesn’t fit, shorten only the title with "…", so "isn’t downloaded" always shows (for example "For Your Sampling Pleasure A. B… isn’t downloaded");
  - an album, playlist or artist with nothing local: "Nothing here is downloaded" / "It’ll play when you’re back online.".
  - The two-line toast uses the W8 banner layout: padding 10 16 10 14, a 20px glyph in the secondary colour, the first line 15/20 600, the second 13/18 secondary.
- **New playlist offline (desktop):** the Playlists "New playlist" button and row are greyed (.4), not hidden. Clicking shows the toast "You’re offline" / "You can make playlists when you’re back online.". The download circle and the Download menu item show "You’re offline" / "You can download music when you’re back online." when clicked offline.
- **Playlists page offline:** Favourites, Recently played and Tracks stay listed. Recently played and Tracks grey out when none of their tracks is downloaded.

## Round W8: Play on (remote control) (2026-12-04, user asked; revised to iOS R84)

The user: "You may re-introduce the concept of remote control again." The contract is draft 4 of `docs/plans/remote-control-api.md` on local main. Shared rules come from iOS Round 84 (commit f926754). This applies to web and desktop alike.

- **Play on control:** a 36px icon button (screen and speaker glyph, secondary colour), first in the player bar's right group, before Up next.
  - While another device plays, it becomes a 32px pill: the device's kind glyph (16px) and its name, 13/600 in the playing track's accent text, on the pill background.
  - The pill: padding 0 12 0 10, r16, gap 6, the Pill fill with the glass pill edge, one line. The glyph is 20px when it is the icon button.
  - Its label is "Play on, playing on <device>".
  - It stays at tablet width; at narrow widths, follow iOS R84.
- **Device menu:** the W4 menu surface, 280px wide, right-aligned to the control and 8px above the player bar. Its rows are 44px: a 22px kind glyph (browser, computer, phone, tablet) and the name in 15px.
  - Rows: padding 0 10, r8, gap 12. The glyph is secondary, the name 15/20 in the text colour.
  - **Order:** see "Device order in the menu" below. Web and desktop have no platform output picker, so nothing follows.
  - **Active device:** accent text with a ✓. If it supports volume, a 32px volume slider sits under its row; it's the active device's volume (SetVolume). The iPhone has none.
    - The glyph, name and an 18px ✓ at the right end take the accent text colour.
    - The volume row: 32 tall, padding 0 12 4 44 (lined up with the names), gap 10, a 16px speaker glyph in the secondary colour, then a 4px slider (r2, the Slider track, the filled part in the text colour).
  - **Offline devices:** not listed (the user, via iOS R84 commit 6c9bac3: "The "Play on" screen should not display offline clients."). There are no greyed or "Offline" rows. A device that goes offline drops out of the open menu.
  - **No other devices online:** after "This browser" / "This computer" (checked, with its volume row) comes the W4 menu separator hairline, then "Open Coral on another device to play there." It is 13/18 secondary text, not interactive, inset to line up with the device names, with 8px above and 10px below. This matches iOS R84PlayOnMenuAlone (84f121f) at desktop scale.
  - **Connecting:** clicking a row transfers playback (`Transfer(id, play: isPlaying)`). A ring replaces the ✓ position on the target row for up to 10 s.
- **While another device plays:**
  - The player bar's artist line always stays the artist (revised 2026-12-06; the user: "Aha, then I missed that when I approved the design. This design is a regression."). The device shows only in the Play on pill on the right (glyph and name in accent), never in place of the artist.
  - The controls drive that device, and seek and progress follow the pushed state.
  - The bar's volume control shows only if the device supports volume. Without it, the right group is the Play on pill, Up next and expand.
  - Track lists, the Now playing panel and Up next show the remote state as usual.
- **Banners:** these use the W4 toast as two lines with the kind glyph.
  - **Banner layout:** centred on the content, its bottom 108 from the window bottom (20 above the player bar). Padding 10 12 10 14 with a button, 10 20 10 14 without. Gap 12, at most 520 wide, r20 (12 under the Desktop rulings), the Menu glass and the toast shadow. The glyph is 20px, secondary. First line 15/20 600, second line 13/18 secondary. The button is a 32px pill, padding 0 14, r16, 14/600, 8 from the text. "Play here" uses the Accent fill; "Play on…" uses the Pill fill.
  - **Playing device went offline** (after the 20 s grace): "<device> went offline" / "Pick up where it stopped.", with a 32px accent "Play here" pill. It stays until Play here, until anything plays, until the device comes back, or until Esc dismisses it. Clicking its body does nothing. The player bar shows paused, and its Play also resumes here.
  - **Timeout:** "Couldn’t play on <device>" / "It didn’t respond. Check that Coral is open there."
  - **Any other transfer failure** (not Timeout, and NeedsUserGesture from a device that isn't a browser): "Couldn’t play on <device>" / "The music stayed on this browser." ("this computer" on desktop). If the music was playing on a third device, the line reads "The music stayed on <that device>." If nothing was playing anywhere (for example a W9 pick), the banner is the title only. Shared with iOS.
  - **NeedsUserGesture** (browsers only; from any other device it uses the line above, or "Couldn’t play this on <device>" for a whole request): "Couldn’t play on <browser name>" / "Click in the Coral tab there, then try again." The same copy is used when a Play, PlayTracks or other command reaches a tab nobody has clicked, and that tab reports a NeedsUserGesture problem (backend 1779eef). It never falls through to "Nothing here is downloaded".
  - **Nothing playable** (trackId null), shared with iOS bec42ee:
    - NotDownloaded: "Nothing here is downloaded on <device>" / "Download it there, then try again."
    - Any other reason except NeedsUserGesture: "Couldn’t play this on <device>", title only.
  - **One track couldn’t play** (a problem with a trackId, alone within 10 s): "“<title>” couldn’t play on <device>" / "Skipped to the next track." It's the same for every reason. The full title wraps to two lines, and only the title truncates (the offline toast rule).
  - If the track isn't in the queue this client knows, the line reads "A track couldn’t play on <device>" without quotes, and the second line is the same.
  - Several per-track problems in a row collapse into one: "Some tracks couldn’t play on <device>".
  - The music keeps playing where it was: the old device stops only once the new one has started.
- **This device (iOS R85):** rename lives on the W5 Sessions page, not in a Settings row. The "This browser" / "This computer" card's row gets a 32px "Rename" pill where other rows have Sign out. It opens the W5 dialog "Rename this browser" / "Rename this computer": the name field (prefilled, focused), the footnote "Your other devices show this name in Play on.", and Cancel / Save. Save calls `PATCH /api/devices/{id}`. An empty name restores the system default. Session rows show device names as Play on does (for example "iPhone 17 Pro", "saturn").
  - The dialog is 420 wide, top 260, with the W5 text field. The footnote is 13/18 secondary, 10 under the field (12 under the spacing steps). The Rename pill matches the Sessions Sign out pill.
- **A failed transfer closes the Play on menu** before its banner shows.
- **Contrast on art (iOS eaa4825):** wherever the device pill sits over cover art, its glass fill is rgba(10,12,16,.82) in every state, so the accent text keeps 4.5:1 over bright covers. That's the narrow (<768) Now playing top bar on web. On that dark glass the pill's text and glyph use the dark scheme's accent text, hsl(h 85% 85%), in both themes, as iOS does and like the fixed-light round buttons beside it. Those round buttons (collapse, ···) take a rgba(10,12,16,.55) fill on art, so their #F4F6F8 glyphs keep at least 3:1 over a white cover (measured 2.2:1 at the old fill on Amber). In the desktop player bar the pill sits on the bar's own surface, so it's unchanged. Accent pills (Play here, Save) always take the cover accent, never a fixed coral.
- **Rename fails:** the dialog stays open and the footnote is replaced by "Couldn’t rename this browser. Try again." ("this computer" on desktop) in the error colour (#FF8A80 dark / #A3352E light).
- **Desktop hosting the server:** quitting it takes the server away. Remotes then show the W7 offline state (the Offline pill), not "went offline".
- **Remote-only devices** (`canPlay` false) are left out of the menu.
- **Device order in the menu:** this device first, then the active device, then the other online devices by `lastActiveAt`, newest first. Offline devices aren't listed.
- **Narrow (<768, web touch layouts):** Play on opens as a bottom sheet (the house rule for touch, as on iOS R84), not the 280px anchored menu. It has the same rows, the volume row under the active device, and a grabber, and it scrolls inside the sheet up to 70% of the height.
- **Mini player (desktop):** no Play on control. Its artist line always stays the artist, also while another device plays (revised 2026-12-06; the user: "Aha, then I missed that when I approved the design. This design is a regression.").
- **Narrow web mini player (<768):** the artist line stays the artist too, as on desktop (the user, 2026-12-06, choosing between the device line and the artist: "3. Right, same as desktop."). The device shows in Now playing's Play on pill.

## Round W9: this computer can't play audio (2026-12-04, desktop)

This happens when the desktop app's audio engine (libmpv) doesn't load: the DLL is missing, broken or the wrong architecture. The app still opens, so the user can browse and play on other devices.

- **Hub:** register with `canPlay: false`. Other devices then leave this computer out of their Play on menus (remote-only devices aren't listed).
- **Play here:** Play, Shuffle, a track double-click or Play next/Play later with nothing playing elsewhere start nothing. No queue loads and the player bar doesn't move. Instead the W8 banner shows:
  - "This computer can’t play audio" / "Coral can’t find libmpv. Reinstall Coral to fix it." On Linux: "Coral can’t find libmpv. Install it with your package manager." When it loads but fails on Linux: "Coral can’t load libmpv. Install it with your package manager." ("Update it" for the older-version reason), following the W11 dialog's Linux rule.
  - When another device is online, it has a 32px "Play on…" pill that opens the Play on menu. With no other device online, there's no pill.
  - It shows again on each attempt and disappears like the other W8 banners.
- **Where "Play on…" opens:** from the banner itself. The W8 device menu (280px) anchors to the pill, right-aligned with it, with its bottom 8px above the banner. The banner stays while the menu is open. This works whether or not the player bar is showing; the player bar stays hidden until something plays.
- **Picking a device there** plays what the user just tried to play (the album, playlist or tracks, from the track they picked) on that device. The menu and banner then close, and the player bar appears in remote mode.
- **While another device plays,** the controls drive that device as usual (W8 remote mode), so nothing changes there.
- **Play on menu:** "This computer" stays first but is disabled at .4 with "Can’t play" trailing, so the user can see why it isn't picked. The other online devices work as usual. Picking one plays there (`Transfer` with `play: true`). "Can’t play" is 13px secondary at the row's right end.
- **No sticky banner and no Settings line.** It only shows when the user tries to play here.

## Round W10: can't reach Coral before sign-in (2026-12-05, web)

This came from a bug the user reported. Under `bun run dev` the usual cause is the dev proxy pointing at an API that isn't running.

- **Trigger:** before sign-in (on the sign-in, setup and first-user pages), `/api` answers 502, 503 or 504, or the request fails with a network error. That includes the page's first status check and a submit.
- **The state replaces the form:** the logo and "Coral" stay, then "Can’t reach Coral" (22/700), then "The server isn’t answering. It may be starting up or offline." (15/20 secondary), then a full-width accent "Try again" button, which reads "Trying…" while it runs. It uses `role="alert"`. It has no glyph, because the logo already sits above it.
  - Layout: the W2 column at top 190. The title is 22/28; the line sits 6 under it; the button is 24 under the line.
- **Coming back:** it also retries on its own every 10 s. When the server answers, the form returns with the username the user typed kept. The password is cleared.
- **Development builds only** (`import.meta.env.DEV`): under the button, a hairline card in 13/18 secondary reads "**Development build**" (in the text colour) and then "The API proxy points at <target>. Set CORAL_API to your Coral server, then restart bun dev." <target> is the proxy target that Vite logs. Production builds never show it.
  - The card is 24 under the button, padding 12 14, r12, the Card fill with an inset 1px hairline.
- **After sign-in:** keep the W6 card ("Can’t reach the server." …) as it is. It matches iOS and the Offline pill rules. Development builds add the same proxy line under that card's text.
- The wrong-password line ("Username or password is incorrect") is unchanged. "Couldn’t reach the server." no longer appears as an inline form error.
- Contrast, measured on rendered pixels: the secondary line is 5.1:1 dark and 5.2:1 light, and the dev card is 6.0:1 dark and 6.4:1 light.

## Round W11: libmpv startup dialog (2026-12-05, desktop)

The user asked in the desktop worker's session: "Please present a message box in error state if libmpv can't be found instead of crashing silently." They chose a startup dialog in addition to W9.

On the first draft they said: "That warning isn't descriptive enough. We fail to start the audio engine because the player can't find libmpv." They approved the revision: "1, Much better."

- **When and where:** every launch where libmpv fails. It's the W5 dialog (440px, r16) on the scrim over Home, after the main window appears. The dialog top is 250. No player bar shows behind it.
- **Error look:** a 32px warning glyph in the error colour above the title, 12 above it. The title is in the text colour, with 16 below.
- **Body:** 15/21 secondary text, then a hairline detail box (13/18 secondary, first line 600 in the text colour, wrapping anywhere, no monospace), then "Reinstall Coral to fix it." On Linux, where libmpv comes from the distribution, the last line is "Install libmpv with your package manager, then reopen Coral." (NotFound and LoadFailed) or "Update libmpv with your package manager, then reopen Coral." (the older-version reason). No distro-specific command: package names differ (libmpv2, mpv-libs, mpv). StartFailed keeps "Reinstall Coral to fix it." everywhere.
  - The detail box: 12 above, padding 10 12, r10 (r8 under the Refactoring UI radii), the Card fill with a hairline edge. The last line has 12 above.
- **Copy by the engine's `Kind`:**
  - **NotFound:** title "Coral can’t find libmpv". Body: "libmpv is the library Coral plays audio with. Without it, music can’t play on this computer, but you can still browse and play on your other devices." Box: "Looked for libmpv-2.dll in" / "<Coral’s folder> and the system’s library path". The file name follows the platform.
  - **LoadFailed:** title "Coral can’t load libmpv". Body: "libmpv is the library Coral plays audio with. It’s installed but didn’t load, so music can’t play on this computer. You can still browse and play on your other devices." Box: the path, then a plain reason ("It was built for a different processor." / "It’s missing a library it needs." / "The system blocked it."). The raw loader text goes to the log only. An unrecognised error shows the path alone. A missing symbol (an older libmpv) gives the reason "It’s an older version Coral can’t use."
  - **StartFailed:** title "Coral can’t start libmpv". Body: "libmpv is the library Coral plays audio with. It loaded but didn’t start, so music can’t play on this computer. You can still browse and play on your other devices." Box: "libmpv said" / the mpv error string. With no error string, the box is the single line "It couldn’t create a player."
- **Buttons:** "Show log" (glass) opens the log folder with coral-desktop.log selected, and the dialog stays open. "Continue" (accent) closes it. Enter and Esc close it, and focus starts on Continue.
- **Afterwards:** W9, whose banner now reads "This computer can’t play audio" / "Coral can’t find libmpv. Reinstall Coral to fix it." (for LoadFailed: "Coral can’t load libmpv. …"; for StartFailed: "Coral can’t start libmpv. …").

## Track rows lose the ··· button (2026-12-05, web and desktop)

The user: "1. All rows should lose the menu, it's not idiomatic on the web and users expect to be able to right click on most items. Let me know if you disagree."

- **Mouse layouts (web ≥768px, all desktop):** no hover ··· on any track row. That covers album, playlist, artist, search, favourites, recently played, Queue, the playing row, and Up next in the Now playing panel. Right-click opens the same W4 menu, anchored at the pointer. Rows don't reserve the button's space, so the duration sits at the row's right edge.
- **Keyboard:** on a focused row, the Menu key or Shift+F10 opens the same menu, anchored at the row. The row's accessible description mentions it ("Actions: Shift+F10").
- **Kept:**
  - The narrow (<768) web layouts keep the ··· on rows, because touch has no right-click. A long press also opens the menu there, and right-click works too (the user: "Web on phone sized screens is fine, but allow for right click functionality too."). Every way in (···, long-press, right-click) opens the same narrow R34-style menu, anchored at the ··· or at the finger or pointer. It isn't a docked sheet.
  - Page headers (album, playlist, artist) and the Now playing panel's header keep their round ··· button. The user: "Yes, they should."
- **Touch screens on desktop (Windows):** press-and-hold, Windows' own right-click gesture, opens the same anchored W4 menu at the finger, like right-click.
- This section overrides the hover ··· described for track rows in W1, W3 and W4.

## Round W12: player bar links and the ··· menu (2026-12-05, web and desktop)

The user asked: "Clicking on the artwork should take you to the album, clicking on the title should take you to where the play was initiated from, clicking on the artist should take you to the artist page. Replace the heart icon with a menu item that contains a context menu that has the same items as the iOS app." They approved the draft: "The designs look great!" Their answers to the menu choices were "1. Yes. 2. Yes. 3. Add to Playlist is relevant.", "Play next is irrelevant as it's currently playing. Download is relevant only if the desktop client isn't running its own server." and "No download on web please."

- **Artwork** opens the track's album.
- **Title** opens where playback started (`context` in the playback state): the album, playlist, artist, Favourites, Tracks, discography, or search (with the query restored). A tooltip names it, e.g. "Playing from Late night rollers". If that place has no page or is gone (a deleted playlist, recommendations, `None`), the title opens the album and has no tooltip.
  - **Tooltip look:** padding 6 10, r8, 13/18 in the text colour, the Menu glass with its .5px edge and the shadow `0 6px 18px rgba(0,0,0,.25)`. It sits 8 above the player bar, its left edge on the title's left edge.
- **Artist line:** each artist name is its own link to that artist, so no chooser is needed. It stays the artist line while another device plays (W8, revised 2026-12-06).
- **Hover and keyboard:** the title and artist names underline on hover, and the artwork darkens slightly. Each has a focus ring. Tab order: artwork, title, artists, ···. The underline sits 3px under the text. Code darkens the art with `brightness(.85)`.
- **The heart becomes ···** ("More options for <title>"). It opens the W4 menu (300px, anchored above the button), with these rows:
  - Find similar tracks (sparkle glyph)
  - Add to queue
  - Add to playlist (opens the playlist submenu, as in W4)
  - Download (**desktop only, and only when the server is on another machine**, as with W7; never on web). It downloads the playing track alone, and reads "Remove download" once that track is on this computer. This matches iOS R86, where the user said: "Users should be able to download single tracks if they like them."
  - separator
  - Go to album (album name as detail)
  - Add to favourites / Remove from favourites
  - separator
  - an "Artists" header, then each artist with their role as detail (Main, Featured, …)
- **Menu details:** the ··· is a 36px button with the glyph in the secondary colour. Detail text sits at the row's right end: 13px secondary, 12 from the label, one line with "…"; the label never shrinks. The "Artists" header is 13/18 secondary with padding 6 10 2.
- **Not in the menu:** Play next (the track is already playing) and Equalizer (web and desktop have none).
- Phone-sized web keeps the mini player; Now playing there keeps its own iOS-style ··· menu.
- The final menu: web without Download, desktop (server on another machine) with it.

## Round W13: the Up next panel drops the artwork (2026-12-05, web and desktop)

The user, from a screenshot of the desktop app: "The artwork should not be duplicated in the queue screen." They approved the draft: "Looks great."

- **Replaces the W1 Now playing panel** (360px right column, mouse layouts). It has no cover sleeve and no title / artist / heart block. The player bar already shows them, and its ··· (W12) has favourites.
- **Panel surface:** the ground with a full-height wash (dark stops at 0, 45%, 70%, 100%; light `hsl(h 32% 84%)` to `hsl(h 22% 88%)` at 55%, then the ground). A 1px hairline on its left edge. Padding 16 12 0.
- **Header row** (40px, top padding 16): "Up next" (22/28, 700), then a **See all** link (15/600, accent) to the Queue page, then the round × button ("Close Up next"). The panel's ··· button is gone, and W12's player bar ··· replaces it. This overrides the "Now playing panel's header keeps ···" line under "Track rows lose the ··· button".
  - The header has padding 0 4 0 12, gap 8, 4 below. See all has 4 on its right. The × is a 36px circle in the Pill fill with the glyph in the text colour.
- **Then:** the next six tracks (autoplay items hidden), then "More like this" (17/22) with the ∞ autoplay toggle and its tracks, as before. The cover-tinted wash background stays.
  - Rows are the 52px rows with 40px art (r4), the title 15/20 400 and the artist 13/18 in the wash secondary.
  - The More like this header has 16 above and 4 below (code: 24 above), padding 0 12. The ∞ toggle is 32px.
- **Nothing queued after the current track:** the header stays, then one line, "Nothing up next." (15/20 secondary), then More like this.
- The player bar's toggle, ×, and Esc open and close it as before. At tablet width it still overlays.
- **Phone-width web** keeps the full-screen iOS-style Now playing with the big cover.
- Contrast, measured on rendered pixels: See all is 5.3:1 dark and light. Track titles are 8.2:1 dark and 12:1 light.

### Rulings after the W12/W13 web build (2026-12-05, both clients)

These are behaviour details the spec left open. The web build settled them, and desktop follows them too.
- **Find similar tracks** opens the Up next panel and scrolls to More like this. This is the counterpart of iOS scrolling Now playing to its similar tracks.
- **Title tooltip:** shows after 500 ms of hover, or at once on keyboard focus. Hides on leave, blur or click. Screen readers get "Playing from …" as the link's description.
- **Tooltip names:** an album, playlist or artist context uses its name. Favourites, Tracks, Search and Discography use those words. When the artist context isn't one of the track's artists, the title still opens that artist, with no tooltip.
- **Artists in the menu:** ordered Main, then Featured (the API's Guest), then Remixer.
- **Right-click** on the player bar's track opens the same W12 menu.
- **Menu position:** right-aligned to the ···, kept 8px from the window edge.
- **W13 empty lines** ("Nothing up next." and the not-analysed line): 15/20 secondary, aligned with the row text. See all stays visible when nothing is queued.

### Light-mode album glow ends above the track list (2026-12-05, web and desktop)

QA on desktop found this. In light mode, on a dark cover (e.g. Double Cup), the glow (blurred cover at .5) darkened the band behind the track list. Secondary text there measured 2.4–4.3:1. The user approved the fix: "2. Yes."

- **Light only:** the glow's mask fades to 0 by the bottom of the page header (the Play / Shuffle row). The track list and everything below it sit on the plain light wash.
- **Dark** is unchanged.
- This applies to album, playlist and artist headers, wherever the glow is drawn.
- **Glow mask:** the glow image is turned 180°. Turn its mask with it. The first design kept the mask upright, so the glow was strongest at its bottom edge (the end of the wash box, y≈640 on an album) and left a hard step there.
  - Light: the mask is 0 at the glow's top, full by 60% of the header's height, and 0 at the header bottom.
  - Dark: keep today's look, but fade the last ~20% of the glow box to 0 so there's no step.
  - No visible one-row step bigger than 2 levels (web d707537).
- Desktop blur matches the web's blur(60px). Avalonia's σ = 0.289·r + 0.5, so set the radius to match.

### Sidebar highlight and the ∞ button (2026-12-05, both clients)

- **One sidebar row lights at a time: the most specific one.** On a playlist page, the playlist's own pinned row lights, not Playlists (as Favourites and Recently played already do). Playlists lights only on the Playlists list. An album or artist page reached from a playlist lights Albums or Artists.
- **∞ (autoplay) in Up next and Now playing:** on is the accent fill with the on-accent glyph. Off is the pill fill with the text-colour glyph (≥3:1). It is never white on a pale fill. A track not yet analysed doesn't disable it: the autoplay setting is shown as it is.

## Round W14: Discography pills filter (2026-12-05, web and desktop)

The user, about iOS: "The discography section of the artist page is designed poorly, show all types by default and only use the pills to filter." They approved this version for web and desktop: "Discography pill filters are approved."

- **Pills:** All, then Albums / EPs / Singles / Featured in. A type only gets a pill if the artist has releases of it. They use the W3 segment style: the selected pill has the text colour fill, the others the pill fill. They're single-select, with `aria-pressed`.
  - Size: 32 tall, padding 0 14, r16, 14/600 (code: 13/600, padding 0 16), gap 8. The h1 has 20 below; the pill row has 28 below.
- **All**, the default, lists every type under its 22/700 heading, in that order. Sections are 32 apart.
- **One type** shows only that type's cards, without a heading. Selecting the active pill again does nothing; All goes back.
- Sort and the grid/list switch apply to what's shown. The filter resets to All each time the page opens. Back/forward restores it within the session.
- **Types and order (matches iOS R87, approved: "Yes. This is needed."):** Albums, EPs, Singles, Featured in, Remixer in, Appears in. A type with no releases gets no pill and no section. There's no separate Compilations type: compilations the artist is on go under Appears in.
- **Card subtitles:** the artist's own releases read "Album · 2019" (or EP, Single). Releases by other artists (Featured in, Remixer in) read "<main artist> · year", e.g. "Charli Brix · 2023". Compilations read "Compilation · year". Mini albums are listed under EPs and read "EP · year", like iOS's type label, so a card's word matches its pill. "<main artist>" is the release's full artist line ("A, B · 2019", trimmed with the year kept), like iOS's artistLine; a remixed compilation reads "Various Artists · year".
- **Platform difference, intended:** web and desktop keep the All pill. iOS collapses the chip row to ✕ plus the chosen chip, where ✕ means All. The behaviour is the same.
- **Fewer than 2 types:** no pill row, because All and the single type would show the same thing.
- If iOS settles a detail differently, web and desktop follow it after a new approval.

### Desktop: the Up next panel clears the window's caption buttons (2026-12-05, desktop)

The user: "Desktop - Queue: Up Next / Exit is too close to the app's min/max/close decoration." On Windows, the docked panel's header began at y≈36, so its × sat right under the window's ×.

- **The panel's header row lines up with the page's back/forward row.** Same top inset, with the row's centre on the same line, on Windows and macOS. On Windows that inset must also clear the caption strip: the header's top is at least 8 px below the caption buttons' bottom edge.
- The header itself is unchanged: "Up next", See all, ×. The rows below move down by the same amount.
- **On Windows the whole page's top bar moves below the caption strip** (ruling after ea6becb). The caption buttons are 46×32, so on Windows the top bar is 92 px tall (28 px more than macOS's 64): the back/forward row and the panel header both centre at y=60, with the header's top at 40 (8 px below the caption buttons) and the back/forward buttons at 42–78. macOS keeps the top bar at 0, so both centre at y=32 and the header's top is 12. The strip above the bar on Windows stays draggable, with the page background.
- Web is unchanged. A browser tab has no caption buttons.

## Round W16: no cover vs loading (2026-12-05, web and desktop)

The user: "Web / Desktop doesn't have a default placeholder artwork for releases with no artwork like the iOS app does." They approved this: "Yes, covers are approved." It ports iOS R16NoCover (`NoCover`, Images.swift).

- **The tile:**
  - Fill: dark `rgba(30,36,44,.36)`, light `rgba(255,255,255,.34)`, with `backdrop-filter: blur(30px) saturate(1.4)` over the page's wash. Desktop uses the same fill over its blurred band.
  - Edge: a 1 px inner edge plus a 1 px top highlight, in white at .10 dark and .75 light.
  - Corners: each place keeps its own radius, following the Refactoring UI radii: header, cards and the 56 px player-bar art 8; panel rows, track rows, the sidebar and other small art 4; mosaic quarters 0. Covers are never round, the mini player included.
- **No cover** is the tile with the iOS outline note (24-unit viewBox, stroke 1.5: `M9 18V6l10-2v12`, circles at 6.5,18 and 16.5,16, r 2.5), centred.
  - Size: min(30 px, 40% of the tile's width), drawn only on tiles at least 28 px wide.
  - Colour: #B8C1CC dark, #4F5A67 light.
  - Accessibility: `role="img"`, `aria-label="No cover"`.
- **Loading** is the same tile without the note, with `aria-hidden`.
  - A release with no artwork URL is "No cover" at once.
  - A cover that fails to load (error or 404) switches to "No cover". This replaces f9be1d5's empty tile.
- **Everywhere covers appear:**
  - album header (232);
  - cards (169 at 1440);
  - Up next rows (40) and the player bar (56);
  - track rows with art (40);
  - sidebar (32);
  - the desktop mini player;
  - phone-width Now playing (full width);
  - search results;
  - the menus' and dialogs' small art.
- **Playlist mosaics:** each missing quarter is the tile with square corners, and the note follows the 28 px rule. A playlist with no covers at all is a single no-cover tile.
- **Wash:** a release without a cover uses the coral default hue, the same as when nothing is playing.
- **Desktop system surfaces** (Windows SMTC thumbnail, macOS Now Playing artwork): the flat iOS image, a #2A3039 → #1A1F26 vertical gradient with the note at 36% of the width in #9AA3AE.

## Round W15: album card hover, play and ··· (2026-12-05, web and desktop; user: "1. Approved.")

The user asked: "On web/desktop, show a play button + menu like the old React Native codebase used to when hovering over an album card." The first draft (a white button) was rejected ("The background is too bright and the play glyph is not centered"). Muted corals were tried, then: "Take the dominant color from the artwork instead." The final design was approved.

Mouse layouts only (touch has no hover; cards there are unchanged). Applies to album cards and playlist cards.
- **Hover** over the artwork: a black overlay at 30% on the artwork (radius as the art). Keyboard focus on the card shows the same state. The overlay and the ··· circle are the same in light mode.
- **Play** is a 48 px circle in the middle. Clicking it plays the release from the start without opening it. If that release is playing, it shows pause and stays visible without hover.
  - **Colour:** the cover's dominant colour. Bin the cover's pixels (ignore L < 8% and L > 95%) into 18 hue bins plus grey (chroma < .08) and take the bin with the most area, counting half of each neighbour bin. Use grey only when coloured pixels are under 12% of the cover. Average the hue of that bin. Then cap saturation at 40% and clamp lightness to 32–72%. Playlist cards use their mosaic image. The reference code is below.
  - **Triangle:** 22 px, dark #10141A or white, whichever has more contrast on the circle (the lowest across the test library is 4.6:1). The glyph's bounding box is centred in the circle: the path is nudged left (translate(-0.9 0) in a 24 box), since the play path's box sits right of centre.
  - **Edge:** inset 0 0 0 .5px rgba(255,255,255,.14) and shadow 0 4px 14px rgba(0,0,0,.3).
- **···** is a 32 px round button 8 px from the top-right corner, rgba(10,12,16,.55), white glyph; .75 while its menu is open. It opens the album menu below it, right-aligned: Play next, Add to queue, Add to playlist ›, Add to favourites, separator, Go to Artist (W4 menu, 248 px wide). The menu may overlap the card's art. Right-click on the card opens the same menu at the pointer.
- Clicking anywhere else on the card opens the release, as today.

```python
# dominant colour (reference)
for each pixel (48x48 thumbnail): h, l, s = HLS
  skip if l < .08 or l > .95
  key = "grey" if s * (1 - abs(2l - 1)) < .08 else int(h * 18) % 18
pick the hue bin with max count + .5 * each neighbour, unless coloured pixels < 12% of counted pixels -> grey
hue = circular mean of that bin; s = min(mean s, .40); l = clamp(mean l, .32, .72); grey: s = 0
glyph = #10141A or #FFFFFF, whichever contrast is higher
```

## Refactoring UI rules (2026-12-05, web and desktop; audit [`refactoring-ui-audit.md`](refactoring-ui-audit.md); user approved by screen)

The user reviewed before and after designs of Home, Up next, Settings, empty Playlists, the album menu and the delete dialog, and approved them, except where noted. These rules apply everywhere, not only on those screens.
- **Corner radii:** 4 (small art in rows and the sidebar), 8 (cards, cover art, rows, fields, buttons with text in a rectangle), 12 (menus, panels, toasts, settings groups), 16 (dialogs), full (pills, round buttons). Pills use a full radius instead of half their height. 1–2 px stays only on hairline bars (progress, sliders).
- **Spacing:** gaps and padding come from 4, 8, 12, 16, 24, 32, 48, 64. Values between two steps go to the larger one (10→12, 14→16, 20→24, 28→32). Fixed sizes (52 px rows, 36 px menu rows, 64 px top bar) are sizes, not spacing, and stay.
- **Type sizes:** 12, 13, 15, 17, 22, 28, 34, 48 (plus 10 for tablet rail labels), matching iOS. 14 becomes 13 (sidebar playlist names, avatar initials), 20 becomes 22, 37 becomes 34.
- **Shadows**, four levels; inner hairlines are separate and unchanged:
  - 1, raised (buttons, art): dark `0 1px 2px rgba(0,0,0,.30), 0 4px 12px rgba(0,0,0,.22)`; light `0 1px 2px rgba(17,24,33,.10), 0 4px 12px rgba(17,24,33,.10)`.
  - 2, menus and toasts: dark `0 2px 6px rgba(0,0,0,.28), 0 12px 40px rgba(0,0,0,.45)`; light `0 2px 6px rgba(17,24,33,.08), 0 12px 40px rgba(17,24,33,.18)`.
  - 3, panels over content (tablet widths): dark `0 1px 4px rgba(0,0,0,.20), 0 20px 56px rgba(0,0,0,.50)`; light `0 1px 4px rgba(17,24,33,.06), 0 20px 56px rgba(17,24,33,.22)`.
  - 4, dialogs: dark `0 24px 72px rgba(0,0,0,.60)`; light `0 24px 72px rgba(17,24,33,.28)`.
  - Accent glows under coloured buttons are not elevation and stay as they are.
  - Code: `--shadow-1` to `--shadow-4` in `index.css` hold these values.
- **See all** links are text colour, 600, everywhere (Up next's was accent).
- **Settings groups** in dark keep their fill and lose the 1px border; light keeps the hairline.
- **Empty Playlists:** with no playlists, the sort button and the top-right New playlist button are hidden. The New playlist row with its explainer is the only call to action.
- **Not adopted:** the quiet Sign out (the user: "Settings, I prefer the old sign out button", so it keeps its full-width card with error-coloured text) and the 960 px track-list cap (the user: "Keep the tracklisting full width"). The delete dialog already used the error colour and is unchanged.
- **Secondary text on cover-tinted surfaces** (album, playlist and artist pages, Home's wash, the Up next and Now playing panels, and the sign-in and setup screens, whose wash uses Coral's own hue) takes the cover's hue instead of the fixed grey: dark hsl(h 22% L), with L the lowest value at which it measures ≥4.6:1 on the wash's top band (lum .075, where the header's details line sits; corrected from .055 after the web build measured 4.18–4.37:1 on real covers); light hsl(h 25% L), with L the highest value at which it measures ≥4.6:1 on the wash top hsl(h 32% 84%). Check it on the pixels: the lowest measured on the approved designs is 4.9:1.

## Round W17: album page header (2026-12-05, web and desktop; user: "Revised album page is approved.")

From the user's review: "Move the album title / artist / metadata to the top of the artwork like the old Coral design and keep the buttons where they are." "Keep the tracklisting full width." "A separator of sorts between Sonically similar and More by Lenzman might be worth having."
- **Header:** the 232 px cover, then a column the cover's height. The title (48/56, 700), the artist (17/24, 600) and the details line (13/18, secondary, gap 4) sit at the top of the column. The title's cap height lines up with the cover's top edge (margin-top −6 px). The buttons (Play/Pause, Shuffle, ♡, ···) sit at the bottom, level with the cover's bottom edge (justify-content: space-between). Titles wrap to at most two lines, then end in "…".
- **Track list:** full width, unchanged. There's no width cap.
- **Separator:** between Sonically similar and More by <artist>, a 1 px rule in the divider colour (dark rgba(255,255,255,.08), light rgba(17,24,33,.10)) across the content width, 32 px above the next heading. It's decorative (aria-hidden).
- Playlist pages use the same header layout. The artist page header is unchanged.

## Sign in and Sign out share one button (2026-12-05, web and desktop; the user: "One thing I noticed was that the sign in / out buttons were inconsistent. Both should use the design of the sign out button in settings.")

- **The button:** a full-width card, 52 px tall, radius 12, in the settings-group fill (dark rgba(255,255,255,.05) with no border; light rgba(255,255,255,.55) with an inset 1 px rgba(17,24,33,.10) hairline). The label is centred, 15/600, in Coral's text colour (dark #FF8A7F, light #7C403C), the same colour Sign out already uses. Neither is styled as destructive: signing out loses nothing.
- **Pressed and hover:** the fill gets the row hover overlay. **Disabled** (Sign in before both fields are filled): the label at .4 opacity; the card stays. **Busy:** the label is replaced by a small spinner in the same colour; the button keeps its size. **Keyboard focus:** a 2 px focus ring, offset 2, radius 14.
- **Where:**
  - Sign in: the web sign-in page at every width (it replaces the 50 px coral pill), its error state, desktop's sign-in and server setup, and the sign-in page shown after a session expires.
  - Sign out: Settings (web and desktop), unchanged apart from following these rules.
- **Not changed:**
  - Onboarding's "Continue" buttons (account and music steps). They're step buttons, not sign-in.
  - Dialog buttons, such as "Sign out" for another device in Sessions. Those stay dialog button pairs.
- Enter in the password field still submits.

### Desktop rulings (2026-12-05)
- **Toasts** use radius 12 (they're surfaces like menus and panels, not pills), at their 48 px height.
- **Card keyboard focus** (W15): a 2 px focus ring around the artwork only, offset 2, radius 10 (the art's 8 plus the offset). It's the same whether the card is focused or its menu was opened from the keyboard. Never the generic square border around art and text, and never shown for the pointer.

### Rulings from the desktop Windows QA run (2026-12-05, both clients)
- **Up next panel rows reorder by dragging the whole row** with the pointer (no handle; the panel stays clean). It uses the Queue page's drop line and auto-scroll, and only within the Up next list (More like this can't be reordered; dragging a More like this row into Up next queues it there). On touch, press and hold opens the row menu as before, so drag starts only with a mouse or pen. The Queue page keeps its handles. Panel rows use the Queue row menu (W4): Remove from queue, Go to Album, and Play next moves the item.
- **Server not set up (sign-in):** "This server isn't set up yet. Finish setting it up in a browser at <host:port>." The address is a link that opens the default browser, in Coral's text colour and underlined, using exactly what the user typed (with http:// added if they left it out).
- **Music folder placeholder** (onboarding and Settings › Music folders) follows the server's OS from system-info: Windows "C:\Music", macOS "/Users/you/Music", Linux "/srv/music"; "/path/to/music" if the OS is unknown. Placeholder only: nothing is pre-filled.

### Total lengths (2026-12-05, both clients; matches iOS final46)
Album and playlist headers, and anywhere else a total length shows. QA found a 24-second album reading "0 min".
- **Under a minute:** seconds, "24 sec".
- **Under an hour:** whole minutes, rounded down: "39 min".
- **An hour or more:** "1 h 15 min", with minutes rounded down; a whole hour is "2 h", never "2 h 0 min". Never "hr".
- An empty playlist leaves the length out: "Playlist · 0 tracks".
- Track-row durations (3:41) don't change.

## Round W18: disc headers on multi-disc albums (2026-12-05, web and desktop; matches iOS AlbumView; the user: "Disc headers are approved.")
The VM's QA run found a two-disc album listing tracks 1…14, 1…15 with nothing between the discs.
- **When:** only when the album's tracks have more than one distinct `discNumber`. A one-disc album has no header (as now).
- **Text:** "Disc 1", "Disc 2". The API has no disc titles, so there are none.
- **Style:** 13/18, 600, secondary colour (the cover-hue secondary on the album wash), left edge aligned with the track numbers (row padding 12; 16 at narrow widths). A 32 px tall heading (`h3`, so screen readers can jump between discs).
- **Spacing:** 8 above the first disc's header, 24 above each later one; the rows follow directly.
- **Untagged discs:** discNumber 0 or missing counts as disc 1, as the server's sort does (so a 0/1 album never shows "Disc 0").
- **Numbers** restart per disc, from each track's own track number, as now. Play order is unchanged (disc, then track, the server's `sortIndex`).
- **Narrow (<768):** the same header, inside the list, scrolling with it (not sticky).
- Playlists never show disc headers.

## Round W19: artist merge and "never split" names, chosen by the user (2026-12-05, web and desktop, admin only; revised after the user's note; user: "2. Yes." (approved) and "3. Yes." (push))
The user, on the backend's automatic merge of spelling variants: "3. No, tell the designers to design an explicit artist merging feature." Then: "I want this feature to also allow us to merge together artists who frequently appear together, like "Pola & Bryson" and include them in a "no-split" rule". Nothing changes unless an admin chooses it.
- **Settings › Server › Manage artists** (admin only, after Sound analysis; was "Artist names"). Redrafted 2026-12-06 to the user's outline ("The copy and instructions are hard to parse. # Manage artists …").
  - **Header:** the 34/700 title "Manage artists", no button. Under it, 15/22 secondary: "Coral found artists you can merge." (the user)
  - **Cards:** 640 wide, the Settings card style.
  - **Different spellings for the same artist:** 17/600 heading, no count (the user: "Please remove the numbers after the headings"). One 56px row per group: the names (most releases first) joined with " · ", under them "5 releases". On the right **Keep apart** (quiet text button) and **Merge** (pill; opens the Merge dialog, which asks which name to keep). The card ends with a 48px row "+ Merge other artists…" (15/600, accent, plus icon, hairline above) that opens the merge wizard with nothing ticked (the user chose this entry point: "A is the one!"). With no spelling suggestions, the card holds only this row.
    - Row text: the names 15px in the text colour, the second line 13px secondary. Keep apart is 13/600 secondary text. Merge is a 32px glass pill, 13/600. The + rows use the brand text colour (`#FF8A7F` dark, `#7C403C` light) for the glyph and label.
  - **Frequent collaborators:** same rows for names the indexer splits ("Pola & Bryson"), under it "Credited together on 84 tracks", most first. **Keep apart** and **Merge** (opens the Make one artist dialog). The card ends with a "+ Make one artist…" row, styled like "+ Merge other artists…", which opens the Make one artist dialog with an empty name. The section is always shown.
  - **Merged artists:** every merge and make-one-artist together, newest first, showing the latest 3. Row: the kept name; "From <other names, joined with and> · 5 Dec"; **Undo** as a quiet accent text button (unmerges, or splits again). Under the card, left: "N groups kept apart · **Show**" ("1 group kept apart"; a group can hold 2 or more names); right: **Show all N** when there are more than 3. Both expand in place and change to **Hide** / **Show fewer**. Show adds a "Kept apart" card below with the same rows (the names joined with " · "; the date; Undo, which returns the group to its suggestions list).
    - Undo, Show, Hide, Show all N and Show fewer are 13/600 in the brand text colour. "N groups kept apart" is 13px secondary. The "Kept apart" heading is 17/600.
  - With no suggestions in a list, its card holds only its + row; with none in either, the intro reads "Coral checks your library for artists you can merge." (the user: "No duplicates found can be removed."). Sections are 48px apart; rows inside a card touch.
  - Toasts: "Merged into X", "X is one artist", "Kept apart: <names>", each with Undo. They are the W4 toast: 48 tall, r12, 15/600, Undo 15/600 in the accent text colour.
- **Merge wizard** (the user: "Design a wizard where users can search for artists to merge together which shows which releases get affected."). A W5 dialog, 520px, with "Step N of 3" (13/600 secondary) above each title. Launched from "Merge with…" in an artist's menu, with that artist already ticked, and from "+ Merge other artists…" on Manage artists, with nothing ticked.
  - The dialog top is about 120. The search field is the W5 text field with its focus ring.
  1. **Choose artists to merge:** "Search for artists. Tick the ones to merge." A search field, then up to 8 results: checkbox, person tile, name, release count. Ticked artists stay ticked when the search changes. Footer left: "N artists chosen". Cancel / Next; Next is disabled until two are ticked.
     - Result rows are about 54 tall: a 20px checkbox (ticked: the brand coral fill `#FF6B5E` with a dark ✓; empty: a 1.5px secondary outline), a 36px round person tile, the name 15px, and the count 13px secondary at the right. "N artists chosen" is 13px secondary.
  2. **Choose the name to keep:** "The merged artist gets this name." Radios with release counts; the name with the most releases is preselected. Back / Next.
     - Rows are about 44 tall with a 20px radio. The selected row has the Pill fill at r8 and a coral dot.
  3. **Merge into <name>:** "M of N releases will change artist." Two groups, each newest first, under 13/600 secondary labels: "Changes artist" (title; "2022 · Single · 1 track"; on the right "<old name> → <kept name>") then "No change · N" (the rest, nothing on the right). The list scrolls inside the dialog (max 400px). Back / Merge.
     - Rows have a hairline between them. "<old name> → <kept name>" is 13px secondary.
  - After Merge: the dialog closes and the toast "Merged into <name>" with Undo shows; the merge is listed under Merged artists.
- **Make one artist dialog** ("Make Pola & Bryson one artist"): a Name field, prefilled with the tag's spelling and editable; a checked box "Also merge “Pola and Bryson”" (with "Same duo, spelled differently · 1 release") when another spelling exists; then "84 tracks move to Pola & Bryson. Pola and Bryson keep their solo tracks." Cancel / Make one artist (accent). Toast: "Pola & Bryson is one artist" with Undo.
  - The dialog is 480 wide. The label "Name" is 13/600 above a 44px field. The checkbox row has a 15px label and a 13px secondary line under it.
- **Make one artist by name** (was Add a name…) uses the same dialog without the count or the Also merge box. The title is "Make one artist" while the name is empty and "Make <name> one artist" once typed. The body reads "Tracks tagged “<name>” will show as one artist.", and is hidden while the name is empty. Make one artist is disabled while the name is empty. If no tags contain the name, the field shows "No tracks have an artist tag containing “<name>”." in the error colour, and nothing is saved.
- **Merge dialog** ("Merge 3 artists"): "Keep the name" radio rows, each with its release count, the one with the most releases selected first. Then "All 5 releases will be under L-Side." Cancel / Merge (accent). The dialog is 440 wide; "Keep the name" is a 13/600 label.
- **Merge with…** (admin only): the last item of an artist's ··· / right-click menu, after Discography, behind a separator, with a merge glyph. It opens the merge wizard with that artist ticked.
- **After merging:** a toast "Merged into L-Side" with Undo (same as Unmerge). Links to a merged-away artist open the kept one.
- **Merges are per server**, so every client shows the result after a refresh. The merged-away spellings stay searchable: "Dj Marky" finds DJ Marky.
- Desktop: the same screens in its Settings and menus. iOS: no merge controls; merged artists and never-split names show as one artist everywhere, and Undo/Unmerge/Split again happen on web/desktop. The kept artist's `releaseCount` counts the releases of all merged artists together, from the server.

## Round W20: More like this on the playlist page (2026-12-14, desktop, approved; the user: "The designs are approved.")

The desktop counterpart of iOS R19PlaylistRecs (plan `docs/plans/98-desktop-show-more-like-this-when-playing.md`).
- **Where:** under the playlist's track list, 48 above. Hidden for an empty playlist and offline.
- **Header:** "More like this" 22/700, with a 36px glass refresh circle on the right ("New recommendations"). The refresh glyph is 18px. The header row centres its items.
- **Rows:** the playlist's 52px rows (40px art, title, artist, duration), then a 32px glass + circle ("Add <title> to this playlist"). Once added it is an accent circle with ✓ ("<title> added") until refresh. Click plays the track (open question in the plan: replace the queue, as iOS, or play without queuing). Right-click opens the W4 track menu.
  - The + glyph is 16px. The added circle is the Accent fill with an on-accent ✓ (`#10141A` dark, white light). Hovered rows get the Row hover fill.
- **Count:** 10 rows, then the "Show more" pill (+10, up to 50). Code: a 40px pill in the Pill fill (the web adds the pill edge), padding 0 24, 15/600, left-aligned, 8 under the rows. Now playing's More like this uses the same pill.
- **Empty:** "Coral hasn’t analysed these tracks yet." (15/20 secondary).

## Round W21: track radio (2026-12-14, web; approved)

The user: "Missing ability to start 'track radio', an ephemeral playlist created from the track recommendations for a single track."
- **Track menu:** "Start radio" (radio glyph) after Add to queue. It replaces the queue with the track, then up to 50 similar tracks, and plays the track. Nothing is saved.
- **Playing from:** the title tooltip reads "Playing from <track title> radio". A radio has no page, so the title opens the playing track's album. Pages show Play, not Pause, while a radio plays.
- **Radio can't start:** the W4 toast with the track's cover, no action, 4 seconds. No similar tracks (404): "No similar tracks yet". Sound analysis unavailable (503) or another error: "Can’t start radio right now". The queue stays as it was. The toast has padding 0 16 0 10.

## Round W21 on desktop: track radio (2026-12-14, desktop; draft for the user's approval)

The desktop counterpart of W21 (plan `docs/plans/120-desktop-track-radio.md`). Same copy and behaviour as the web.
- **Track menu:** "Start radio" (radio glyph) after Add to queue in the right-click menu of library rows; not on queue or Up next rows, as on web. Not in the player bar ···.
- **Offline (W7):** the entry stays, greyed to .4. Clicking it shows the cloud-slash toast "You’re offline" / "You can start a radio when you’re back online.", as Download and New playlist do (shared offline rulings).
- **Playing from:** the player bar title tooltip reads "Playing from <track title> radio", and the title opens the playing track's album. Pages show Play, not Pause.
- **Radio can't start:** the W4 toast with the track's cover, no Undo, 4 seconds: "No similar tracks yet" (404) or "Can’t start radio right now" (503 or anything else). The queue stays as it was.

## Round W22: hide a track from recommendations (2026-12-14, web; draft for the user's approval)

The user (QA): users want to exclude a track from recommendations, and manage the excluded tracks in Settings. Plan: `docs/plans/107-exclude-a-track-from-recommendations-ser.md`. Track radio (#97) is Round W21.
- **Track menu:** a last group with "Don’t recommend this track" (circle-slash glyph). On a hidden track it reads "Recommend this track again" (sparkle glyph). In a playlist it comes before the "Remove from playlist" group. The track menu is 272px wide (was 248) so the label fits; its right edge stays on the button's.
- **Toast:** the W4 toast with the track's cover. Hiding: "Hidden from recommendations" with Undo. Recommending again (menu or Settings): "Recommended again" with Undo. The track leaves More like this at once, and autoplay items of it that haven't played yet leave the queue.
- **Settings:** a row "Hidden from recommendations" (circle-slash glyph, count, chevron) under Sessions in the account card. It opens a W5 Settings page with the h1, then 15/22 secondary "Coral leaves these tracks out of More like this, radio and playlist suggestions.", then a card of 64px rows, newest first: 40px cover (r4), title 15px, "Artist · Album" 13px secondary, and a glass 32px "Recommend again" pill. The row leaves the list at once and the toast shows.
  - The h1 has 8 below and the intro 24 below. Rows have padding 0 16 and gap 14. The title is 15/20 and the detail 13/18, each on one line with "…". Separators start 70 from the left (past the cover). The pill is 32 tall, padding 0 14, 14/600 (13 under the type scale), the Pill fill with the glass pill edge.
- **Empty:** the h1, then "To hide a track, open its menu and choose “Don’t recommend this track”." 15/22 secondary. The Settings row shows no count.
- **Narrow:** the menu item is in the iOS bottom sheet at the same place; the Settings page follows the same column.

## Round W23: hide a track from recommendations on desktop (2026-12-14, desktop; draft for the user's approval)

The desktop counterpart of W22, with the same copy and API. Plan: `docs/plans/118-desktop-exclude-a-track-from-recommendat.md`. These are the W22 screens in the desktop window (macOS for the menu and toast, Windows for Settings).
- **Track menu:** the W4 right-click menu (272px) with the W22 last group: "Don’t recommend this track" (circle-slash), or "Recommend this track again" (sparkle) on a hidden track. It comes before "Remove from playlist" and "Remove from queue". Rows have no ··· (rule "Track rows lose the ··· button").
- **Toast:** the W4 toast with the track's cover, as W22: "Hidden from recommendations" or "Recommended again", each with Undo.
- **Settings:** the W22 row under Sessions, and the W22 page and empty state, unchanged. The account line keeps the desktop's `host · role`.
- **Failed load:** the h1, then "Couldn’t load your hidden tracks." 13/18 secondary.
- **Not in the player bar ···** (W12), as on the web.
- **Offline** (shared offline rulings): the menu item, the Settings row and the "Recommend again" pills are greyed (.4). A click shows the W4 toast with the cloud-slash: "You’re offline" / "You can change recommendations when you’re back online." This two-line toast is at most 480 wide.
