# Coral big-screen design: web and Avalonia desktop

These rules and the code are the design of Coral.Web and Coral.Desktop. Read them before you change any UI. There are no pictures: every size, colour and state is written here. Where the web code (`src/clients/Coral.Web/src/index.css`) or the desktop palette (`src/clients/Coral.Desktop/Theme/Palette.cs`) uses another value, the line says so with "code:".

- **iOS rules:** behaviour, copy and states not covered here come from `docs/design/ios/README.md`.
- **Anything not covered:** a screen, state, menu or dialog the rules do not cover is designed first in code on its kiruna task (requireDesigns). The user approves it from screenshots. Never invent UI.
- **Narrow widths:** below 768 every page, menu and dialog follows its iOS counterpart, unless a line here says more.
- **Desktop:** the same flow and tokens as the web. "Desktop" at the end lists what only the desktop app has.

## Copy

The user's rule, for every screen of every Coral app: "Keep your copy brief, accessible to non-English native speakers and do not use negative contradictions like "this, not that" or "Nothing is lost; they continue when the folder is back"."

- Short sentences. Common words. One idea per sentence. Labels and buttons are 1 to 3 words.
- Never write contrasts ("X, not Y"), reassurance lines, filler, idioms or dash asides.
- Say "track", never "song". Use sentence case.
- "Various Artists" is title-cased everywhere.
- No file specs in the UI, and no monospace fonts.
- No grey detail text on section headers, and no subtext under titles.
- Copy on big screens matches iOS, with "Tap" changed to "Click".
- On desktop, "this browser" reads "this computer", and "this Mac" reads "this PC" on Windows.
- **Total lengths** (album and playlist headers, the Queue, anywhere a total length shows):
  - Under a minute: seconds, "24 sec".
  - Under an hour: whole minutes, rounded down: "39 min".
  - An hour or more: "1 h 15 min", with minutes rounded down. A whole hour is "2 h", never "2 h 0 min". Never "hr".
  - An empty playlist leaves the length out: "Playlist · 0 tracks".
  - Track-row durations (3:41) keep their format.
- **Track numbers:** a track with no number tag, or number 0, shows no number. Never "0", and never a made-up 1…n. The API serves null for it. Treat null and 0 the same.

## Layout

### Regions (desktop, 1440×900)

| Region | Spec |
|---|---|
| Sidebar | 240px. Logo (34px) + "Coral" 20/700. Search field 36px, r10. Nav rows Home / Artists / Albums / Playlists: 40px, r10, 22px icon + 15/600 label. The active row has a pill background and coral text. Below a hairline: Favourites, Recently played, then playlists with 32px 2×2 mosaics, rows 44px. Bottom: account initial circle, username, Settings gear. |
| Top bar | 64px over the content: back/forward circles 36px, and page actions (sort, New playlist) on the right. Transparent at rest. Frosted with a hairline once content scrolls under it. |
| Player bar | 88px, full window width, frosted glass with a top hairline. Left (300px): art, title, artist, ···. Centre (520px): controls and the seek bar. Right (300px): Play on, Up next, volume, expand. |
| Up next panel | 360px on the right, opened by the Up next toggle. Content reflows to 4 cards per row. |
| Page header | Album, playlist, artist and Queue: the cover wash behind the top of the page, with the blurred upside-down cover as an overlay. |
| Track rows | 52px rows. |
| Card rows | 6 columns at desktop width. |

### Breakpoints

- **Desktop (≥1024):** the layout above.
- **Tablet (768–1023):** a 76px icon rail replaces the sidebar, and the player bar drops volume.
- **Narrow (<768):** the iOS layout: a floating glass tab bar plus a search circle, and a 56px mini player pill with a 2px progress line.

### Page frame

- The sidebar is 240 wide and runs from the top to the player bar. The content column fills the rest (1200 at 1440 wide). The player bar spans the full width under both.
- Before the first play there is no player bar, and the sidebar runs the full window height.
- Content padding is 0 32 (the gutter). The top bar inside it has padding 0 32 0 24 and gap 8.
- The page starts at y 64, under the top bar. Headers sit 8 below the top bar.
- Sections are 40 apart (Home, album, artist). Recently played and Discography sections are 32 apart.
- Every library page has an h1 34/700. Page actions (sort, grid/list switch) are top-bar icons.

### Sidebar

- Padding 20 12 16 (code: 24 12 16). Background: the Sidebar token, with a 1px hairline on its right edge (`inset -1px 0 0`).
- Brand row: 40 tall, padding 0 8, gap 10 (code: 12), 16 below. Logo 34px. "Coral" is 20/700 (code: 22, from the type sizes).
- Search field: 36 tall, padding 0 10, gap 8, r10 (code: r8 and padding 0 12), the Field fill, an 18px magnifier and "Search" 15px, both secondary. 16 below. Code: focus draws an inset 1.5px ring in the brand colour.
- Nav rows: gap 2 between rows, 40 tall, padding 0 12, gap 12, r10 (code: r8), 15/600. Icons 22px, stroke 1.75 (the active icon 1.9).
- Active nav row: the Tile fill (`.08` dark, `rgba(17,24,33,.07)` light) with brand text (`#FF8A7F` dark, `#7C403C` light). Code: hover is the Row hover fill.
- **One row lights at a time: the most specific one.** On a playlist page, the playlist's own pinned row lights, as Favourites and Recently played do. Playlists lights only on the Playlists list. An album or artist page reached from a playlist lights Albums or Artists.
- While Settings or one of its pages is open, the gear gets the active nav look (pill background, coral glyph).
- Separator: 1px hairline, margin 16 12.
- Pinned rows: gap 2, 44 tall, padding 0 12, gap 12, r10, 13px name (code: r8). The list scrolls when it is long.
  - Favourites: a 32px tile, r6 (code: r4), `#FF6B5E` (light `#7C403C`), white 16px heart.
  - Recently played: a 32px tile in the Tile fill with an 18px clock in the text colour.
  - Playlists: 32px 2×2 mosaics (16px quarters), r6 (code: r4), with the art inner edge.
  - With no music on the server, the sidebar has no playlists.
- Account row: 44 tall, padding 0 4 0 8, gap 10 (code: 12), 8 above. Initial circle 28px, 13/700, then the username 13/600, then the 36px Settings gear (20px glyph, secondary) at the right end.
- **Account initial:** `#10141A` text on the `#FF6B5E` circle in dark (6.7:1). White on it reaches only 2.8:1. Light mode has white on `#7C403C`.

### Top bar

- 64 tall. Back and forward are 36px circles in the pill fill with 18px chevrons. Forward shows its chevron in the secondary colour when there is nothing to go forward to.
- Page actions sit at the right, gap 8: icon buttons are 36px with the glyph in the text colour. "New playlist" is a 36px glass pill, 13px label, with a + glyph.
- Code: when content scrolls under it, it takes the Glass fill and blur and a 1px hairline at its bottom.

### Spacing

- Gaps and padding come from 4, 8, 12, 16, 24, 32, 48, 64. Values between two steps go to the larger one (10→12, 14→16, 20→24, 28→32).
- Fixed sizes (52 px rows, 36 px menu rows, 64 px top bar) are sizes and stay as they are.

### Corner radii

- 4: small art in rows and the sidebar.
- 8: cards, cover art, rows, fields, buttons with text in a rectangle.
- 12: menus, panels, toasts, settings groups.
- 16: dialogs.
- Full: pills and round buttons. Pills use a full radius at any height.
- 1–2 px stays only on hairline bars (progress, sliders).

### Tablet (834 wide)

- The rail is 76 wide: padding 16 8, gap 4, the Sidebar fill and hairline. Logo 36px with 4 above and 16 below.
- Rail items: 60×56, r12, the icon over a 10/600 label, gap 2. Home, Artists, Albums, Playlists, Search. The active item uses the active nav colours. The initial circle (28px) sits at the bottom.
- Content: padding 0 24. The top bar has padding 0 24 0 16.
- Album header: 180px cover, gap 24, title 34/41, buttons 16 below the text, 28 below the header.
- Player bar: left group 240, centre 360, right group with Up next and expand only.
- The Up next panel overlays the content at this width.

### Narrow (390 wide)

- Title bar 52 tall: the page name 17/600 centred, and the 32px initial circle (15/700) 16 from the right.
- Content starts at y 64. Sections are 28 apart, padding 0 16, header 12 above the cards. See all is in the text colour.
- Card rows scroll sideways: 150px cards, gap 12, r10 art.
- Tab bar: 274×62 at left 16, bottom 18, r31, padding 0 4. Items fill the width, 54 tall, r27, the icon over a 10/600 label, gap 1. The active item is the Pill fill with brand text.
- Search circle: 62px at right 16, bottom 18.
- Floating glass (tab bar, search circle, mini player): `rgba(28,33,40,.42)` blur 14 saturate 1.8, edge `inset 0 1px 0 rgba(255,255,255,.28), inset 0 0 0 1px rgba(255,255,255,.12)` and shadow `0 8px 24px rgba(0,0,0,.35)`. Light (code): `rgba(236,241,246,.55)` with `inset 0 1px 0 rgba(255,255,255,.6), inset 0 0 0 1px rgba(17,24,33,.08)`.
- Mini player: left and right 16, 88 above the bottom, 56 tall, r28, gap 10. A 2px progress line in the Accent fill along its top edge. Title 15/600 and artist 13 secondary, then 40px Pause and Next buttons.
  - The art matches iOS: 34px, radius 8, with 14px from the pill's left end, 10px between art and text, and 10px on the right.
  - The artist line always stays the artist, also while another device plays. The device shows in Now playing's Play on pill.
- The full-window Now playing exists only at narrow widths, with the big cover and its own iOS-style ··· menu. A big-screen version needs a design first.

## Type

- Inter only, weights 400/600/700. Bold only at 20px and up, except short labels. Tabular figures for times and counts.
- **Sizes:** 12, 13, 15, 17, 22, 28, 34, 48, plus 10 for tablet rail labels, matching iOS. 14 becomes 13 (sidebar playlist names, avatar initials, small pills), 20 becomes 22, 37 becomes 34.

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

## Colour

### Tokens

| | Dark | Light |
|---|---|---|
| Ground | `#0F1318` | `#E3E9EF` |
| Text | `#EEF2F6` | `#111821` |
| Secondary | `#9AA3AE` (on ground), cover-tinted on washes (see below) | `#4F5A67` on ground, cover-tinted on washes |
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
| Card / settings group | `rgba(255,255,255,.05)`, no border | `rgba(255,255,255,.55)` with an inset 1px hairline |
| Menu, toast and tooltip glass | `rgba(30,35,43,.88)` blur 30 saturate 1.6, inset .5px `rgba(255,255,255,.12)` | `rgba(246,248,250,.92)`, inset .5px `rgba(17,24,33,.12)` |
| Dialog | `#1B2027`, inset .5px `rgba(255,255,255,.12)` | `#F1F4F7`, inset .5px `rgba(17,24,33,.12)` |
| Scrim | `rgba(0,0,0,.55)` | `rgba(17,24,33,.28)` |
| Error | `#FF8A80` | `#A3352E` |
| Selected segment | `#EEF2F6` fill, `#0F1318` text | `#111821` fill, `#E3E9EF` text |
| Round buttons over art | `rgba(10,12,16,.32)` blur 16, glyph `#F4F6F8` (`.55` where 3:1 must hold over white covers) | the same |
| Skeleton bars | `rgba(255,255,255,.06)` | `rgba(17,24,33,.07)` |

- **Code:** the web keeps these as CSS variables in `index.css` (`--ground`, `--pill`, `--pill-edge`, `--tile`, `--field`, `--row-hover`, `--track`, `--edge`, `--sidebar`, `--chip-on`). Palette.cs holds the fixed ones. Palette.cs `Hover` is `.08` dark and `rgba(17,24,33,.06)` light. The designs draw row hover at `.06` dark. Palette.cs has no menu glass, dialog, error, settings group or scrim colours.
- **Disabled:** everything greyed or disabled uses opacity .4, on web and desktop: buttons, pills, rows, cards and icons.

### Accent

- **Hue** comes from the cover: pick by area × colourfulness, ignoring near-black and near-white. With no colourful area, fall back to coral (hue 5). A release without a cover uses coral too, the same as when nothing is playing.
- **Light accent L** starts at 36% and drops in 0.5% steps until it reaches 4.5:1 against the light Wash top `hsl(h 32% 84%)`. That leaves 36% for reds, blues and purples, and goes down to about 30% for yellows and greens (hues roughly 30–195). White on the fill then passes for every hue too.
- **Playing row text, light:** the playing track's title and bars start at hsl(h 35% 36%) and drop in 0.25% lightness steps until relative luminance is at most 0.11. Yellow, green and cyan covers then clear 5:1 on the light surfaces. Reds and blues stay as they are.
- Accent pills (Play here, Save) always take the cover accent. They never use a fixed coral.

### Washes

- **Dark wash stops** at 0 / 45% / 70% / 100% of the wash height: `hsl(h 40% L)`, with L capped so luminance stays ≤ .075 / .055 / .032 before the ground. On the designs the stops are `hsl(h 40% 35%)`, `hsl(h−2 36% 30%)`, `hsl(h−6 30% 19%)`, then the ground. The hue drifts 2 and 6 degrees down the wash.
- **Light wash:** `hsl(h 32% 84%)` to `hsl(h 22% 88%)` at 55%, then the ground.
- **Wash heights:** Home 520px, album 640px, artist 560px, playlist, Queue and Discography 600px, sign-in and setup 630px. The wash starts at the sidebar's right edge and spans the content width. The Up next panel has its own wash over its full height.
- **Coral wash** (sign-in, setup, no music, empty playlist): hue 5. Dark `hsl(5 40% 34%)` at 0, `hsl(3 36% 29.5%)` at 283, `hsl(359 30% 19%)` at 441, the ground at 630. Light `hsl(5 32% 84%)` to `hsl(5 22% 88%)` at 346, the ground at 630.

### Cover glow

- Album, playlist and Queue headers: the cover image, 1200 wide and 480 tall (450 on playlist and Queue), from 160px down (150 on playlist and Queue), turned 180°, `blur(60px) saturate(1.8)`, blend mode overlay, opacity .5 dark and .35 light.
- **Mask:** turned 180° with the image. The mask rules apply wherever the glow is drawn.
  - Light: 0 at the glow's top, full by 60% of the header's height, and 0 at the header bottom (the Play / Shuffle row). The track list and everything below it sit on the plain light wash.
  - Dark: black to transparent from 30% down, with the last ~20% of the glow box faded to 0 so there's no step.
  - No visible one-row step bigger than 2 levels.
- Desktop blur matches the web's blur(60px). Avalonia's σ = 0.289·r + 0.5, so set the radius to match.

### Dot grid

- 20px, .5px dots `#46505c`/`#3a434e` at 30% (light: `#B9C3CD`/`#C6CED7` at 50%). The two dot colours alternate, offset by 10px. It covers the whole content area, over the wash. Sign-in and setup draw it at 35%.

### Secondary text on washes

- Album, playlist and artist pages, Home's wash, the Up next and Now playing panels, and the sign-in and setup screens (whose wash uses Coral's own hue) take the cover's hue for secondary text.
- Dark: hsl(h 22% L), with L the lowest value at which it measures ≥4.6:1 on the wash's top band (lum .075, where the header's details line sits).
- Light: hsl(h 25% L), with L the highest value at which it measures ≥4.6:1 on the wash top hsl(h 32% 84%).
- Check it on the pixels. The lowest measured on the approved designs is 4.9:1.

### Contrast

- Text must reach 4.5:1, measured on rendered pixels.

### Shadows

Four levels. Inner hairlines are separate.
- 1, raised (buttons, art): dark `0 1px 2px rgba(0,0,0,.30), 0 4px 12px rgba(0,0,0,.22)`; light `0 1px 2px rgba(17,24,33,.10), 0 4px 12px rgba(17,24,33,.10)`.
- 2, menus and toasts: dark `0 2px 6px rgba(0,0,0,.28), 0 12px 40px rgba(0,0,0,.45)`; light `0 2px 6px rgba(17,24,33,.08), 0 12px 40px rgba(17,24,33,.18)`.
- 3, panels over content (tablet widths): dark `0 1px 4px rgba(0,0,0,.20), 0 20px 56px rgba(0,0,0,.50)`; light `0 1px 4px rgba(17,24,33,.06), 0 20px 56px rgba(17,24,33,.22)`.
- 4, dialogs: dark `0 24px 72px rgba(0,0,0,.60)`; light `0 24px 72px rgba(17,24,33,.28)`.
- Accent glows under coloured buttons are separate from these levels and stay as they are.
- Code: `--shadow-1` to `--shadow-4` in `index.css` hold these values.

### Dominant colour

The album card's play button takes the cover's dominant colour.
- Bin the cover's pixels (ignore L < 8% and L > 95%) into 18 hue bins plus grey (chroma < .08). Take the bin with the most area, counting half of each neighbour bin.
- Use grey only when coloured pixels are under 12% of the cover.
- Average the hue of that bin. Then cap saturation at 40% and clamp lightness to 32–72%.
- Playlist cards use their mosaic image.

```python
# dominant colour (reference)
for each pixel (48x48 thumbnail): h, l, s = HLS
  skip if l < .08 or l > .95
  key = "grey" if s * (1 - abs(2l - 1)) < .08 else int(h * 18) % 18
pick the hue bin with max count + .5 * each neighbour, unless coloured pixels < 12% of counted pixels -> grey
hue = circular mean of that bin; s = min(mean s, .40); l = clamp(mean l, .32, .72); grey: s = 0
glyph = #10141A or #FFFFFF, whichever contrast is higher
```

## Components

### Focus and keyboard

- **Focus:** a 2px ring, offset 2. Web code draws it in the accent (`outline: 2px solid var(--accent)`).
- **Card focus:** a 2px ring around the artwork only, offset 2, radius 10 (the art's 8 plus the offset). It's the same whether the card is focused or its menu was opened from the keyboard. Never a square border around art and text, and never shown for the pointer.
- Rows, cards, artist cells and the player bar's track open their menu with the Menu key or Shift+F10.

### Cards

- At 1440 the grid has 6 columns, gap 24 both ways (Albums page row gap 28; code: auto-fill with a 150px minimum, gap 24). Cards are 169px wide.
- With the Up next panel open (840 content) the grid has 4 columns of 176px.
- Tablet (758 content) shows 4 columns of 165px.
- Art is square, r8, with the art inner edge as a .5px inset outline.
- Title 15/20 600, 10 below the art (code: 12), one line with "…". Subtitle 13/18, one line, secondary (the wash secondary on washed pages).
- **Album cards:** the subtitle reads "Artist · Year" (for example "Satl · 2024"). With no year, the artist only. On a long line the artist truncates and the year stays whole.
- **Playlist cards** use a 2×2 mosaic with square quarters and the subtitle "N tracks".
- **Section header row:** h2 and the "See all" (or "See discography") link on a shared baseline, 16 above the cards.
- **See all** links are text colour, 600, everywhere: 15/600.
- A section that is empty stays hidden, unless a line here gives it an empty line.

### Card hover (album and playlist cards)

Mouse layouts only. Touch has no hover, so cards there have no hover state.
- **Hover** over the artwork: a black overlay at 30% on the artwork (radius as the art). Keyboard focus on the card shows the same state. The overlay and the ··· circle are the same in light mode.
- **Play** is a 48 px circle in the middle. Clicking it plays the release from the start without opening it. If that release is playing, it shows pause and stays visible without hover.
  - **Colour:** the cover's dominant colour (see "Dominant colour").
  - **Triangle:** 22 px, dark #10141A or white, whichever has more contrast on the circle (the lowest across the test library is 4.6:1). The glyph's bounding box is centred in the circle: the path is nudged left (translate(-0.9 0) in a 24 box), since the play path's box sits right of centre.
  - **Edge:** inset 0 0 0 .5px rgba(255,255,255,.14) and shadow 0 4px 14px rgba(0,0,0,.3).
- **···** is a 32 px round button 8 px from the top-right corner, rgba(10,12,16,.55), white glyph, .75 while its menu is open. It opens the album menu (248 px wide) below it, right-aligned. The menu may overlap the card's art. Right-click on the card opens the same menu at the pointer.
- Clicking anywhere else on the card opens the release.

### Page header (album, playlist, Queue)

- A row aligned to the bottom, gap 32, margin 8 0 32 (Artist: 40 below).
- Cover 232px, r8, the art inner edge, shadow `0 16px 40px rgba(0,0,0,.35)`.
- **Text column:** a column the cover's height. The title (48/56, 700, −.025em), the artist (17/24, 600, text colour) and the details line (13/18, wash secondary, tabular, gap 4) sit at the top of the column. The title's cap height lines up with the cover's top edge (margin-top −6 px). Titles wrap to at most two lines, then end in "…".
- **Buttons** sit at the bottom, level with the cover's bottom edge (justify-content: space-between). Button row gap 12. Pills are 40 tall, padding 0 18 0 14, gap 8, full radius, 15/600, 18px glyph (code: padding 0 24 0 16).
  - Play / Pause: the Accent fill with on-accent text and the accent glow. The album or playlist page the queue was started from shows Pause on it while playing.
  - Shuffle and Clear: the Pill fill with the glass pill edge. Clear has padding 0 18 and no glyph.
  - ♡ and ··· circles: 40px, the Pill fill with the glass pill edge.
- Page headers (album, playlist, artist) keep their round ··· button on every layout.
- **Artist header:** a 232px person tile, r16, the Tile fill, the glyph in the secondary colour. No artist line, no details line. The title and the button row sit at the bottom of the header row: a text column with gap 2, then the button row 20 below the title.
- **Queue header:** a 232px 2×2 mosaic of 116px quarters, the title "Queue", the details "15 tracks · 1 h 12 min", then Pause, Shuffle and Clear.

### Track rows

- Lists have −12 side margins so row text lines up with the page edge. 48 below the list.
- Row: 52 tall, padding 0 12, gap 16, r8.
- Number column 24 wide, centred, 15px in the secondary colour.
- Title 15/20 400 in the text colour, one line with "…". A second line, when the row has one, is 13/18 secondary.
- Duration 13, tabular, secondary, at the right end.
- Rows with art (playlist, search, Queue, artist, Up next): a 40px cover, r4, with the art inner edge, in place of the number.
- **Hover:** the Row hover fill. The number becomes a ▶ glyph in the text colour.
- **Playing:** the title and the bars use the accent text colour (light: see "Playing row text, light"). The bars are three 3px bars, r1, gap 2, in a 14px box, at 55%, 100% and 70% height. On a row with art, the bars sit on the cover over a `rgba(0,0,0,.45)` layer, in white.
- **Greyed** (offline, not downloaded) and **disabled:** the whole row at .4.
- **No ··· on mouse layouts** (web ≥768px, all desktop). That covers album, playlist, artist, search, favourites, recently played, Queue, the playing row, and Up next. Right-click opens the row's menu, anchored at the pointer. Rows keep no space for a button, so the duration sits at the row's right edge.
  - On a focused row, the Menu key or Shift+F10 opens the same menu, anchored at the row. The row's accessible description mentions it ("Actions: Shift+F10").
  - Narrow (<768) web keeps a 32px ··· on rows, since touch has no right-click. A long press and right-click open the menu there too. Every way in opens the same narrow menu, anchored at the ···, the finger or the pointer. It is an anchored menu, never a docked sheet.
- **Album track order:** by disc number, then track number. A track with no track number falls back to its track index. The order comes from the API's `sortIndex`. Queues built from an album use the same order.
- **Disc headers:** only when the album's tracks have more than one distinct `discNumber`. A one-disc album has no header. Playlists never show disc headers.
  - Text: "Disc 1", "Disc 2". The API has no disc titles, so there are none.
  - Style: 13/18, 600, secondary colour (the cover-hue secondary on the album wash), left edge aligned with the track numbers (row padding 12; 16 at narrow widths). A 32 px tall heading (`h3`, so screen readers can jump between discs).
  - Spacing: 8 above the first disc's header, 24 above each later one. The rows follow directly.
  - discNumber 0 or missing counts as disc 1, as the server's sort does, so a 0/1 album never shows "Disc 0".
  - Numbers restart per disc, from each track's own track number. Play order is disc, then track (the server's `sortIndex`).
  - Narrow (<768): the same header, inside the list, scrolling with it. It is never sticky.
- **Two columns:** the artist page's "Your most played" has two columns of rows with art, column gap 24, the album name as the second line.
- **Queue rows:** a drag handle glyph in the secondary colour first, then the 40px art, title and artist.

### Player bar

- 88 tall, padding 0 16, gap 16, the Glass fill and blur, a 1px hairline on its top edge.
- **Left group** 300 wide, gap 12: 56px art r8, then title 15/20 600 and artist 13/18 secondary, then the 36px ··· button.
- **Centre group** 520 wide, gap 6 (code: 8): the control row with gap 20 (code: 24), then the seek row.
  - Shuffle and repeat: 36px buttons with 18px glyphs, secondary. Previous and next: 36px with 20px filled glyphs in the text colour.
  - Play/pause: a 40px circle in the Accent fill with an 18px on-accent glyph.
  - Seek row, gap 10 (code: 12): elapsed time right-aligned in 36px, the bar, then the remaining time ("-3:03") in 36px. The bar is 4 tall, r2, the Slider track, with the elapsed part in the Accent fill.
- **Right group** 300 wide, gap 4: Play on, Up next (20px glyph), volume (20px glyph), the 96px volume slider (4 tall, fill in the text colour, 8 to its right), then the expand button (18px glyph). All glyphs secondary. Expand is hidden on web.
- **Up next toggle** when on: the Tile fill with the glyph in the accent text colour (light `hsl(h 35% 36%)` on `rgba(17,24,33,.07)`). Code: the Pill fill with the glyph in the text colour.
- **Previous:** restarts the track only after it has played 3 s since the change. Ignore a late position report from the track before, so Previous goes back.
- **Links:**
  - The artwork opens the track's album.
  - The title opens where playback started (`context` in the playback state): the album, playlist, artist, Favourites, Tracks, discography, or search (with the query restored). If that place has no page or is gone (a deleted playlist, recommendations, a radio, `None`), the title opens the album and has no tooltip. When the artist context isn't one of the track's artists, the title still opens that artist, with no tooltip.
  - Each artist name is its own link to that artist, so no chooser is needed. The artist line stays the artist while another device plays.
  - The title and artist names underline on hover, 3px under the text, and the artwork darkens slightly (code: `brightness(.85)`). Each has a focus ring. Tab order: artwork, title, artists, ···.
- **Title tooltip:** names the place, for example "Playing from Late night rollers". An album, playlist or artist context uses its name. Favourites, Tracks, Search and Discography use those words. A radio reads "Playing from <track title> radio". Screen readers get "Playing from …" as the link's description.
  - Look: padding 6 10, r8, 13/18 in the text colour, the Menu glass with its .5px edge and the shadow `0 6px 18px rgba(0,0,0,.25)`. It sits 8 above the player bar, its left edge on the title's left edge.
- **The ··· menu** ("More options for <title>"): 300px, right-aligned to the ···, anchored above it and kept 8px from the window edge. The ··· is a 36px button with the glyph in the secondary colour. Right-click on the player bar's track opens the same menu. Rows:
  - Find similar tracks (sparkle glyph). It opens the Up next panel and scrolls to More like this.
  - Add to queue
  - Add to playlist (opens the playlist submenu)
  - Download (desktop only, when the server is on another machine). It downloads the playing track alone, and reads "Remove download" once that track is on this computer.
  - separator
  - Go to album (album name as detail)
  - Add to favourites / Remove from favourites
  - separator
  - an "Artists" header, then each artist with their role as detail: Main, then Featured (the API's Guest), then Remixer.
  - Detail text sits at the row's right end: 13px secondary, 12 from the label, one line with "…". The label never shrinks. The "Artists" header is 13/18 secondary with padding 6 10 2.
  - The menu has no Play next (the track is already playing), no Equalizer, no Start radio and no "Don’t recommend this track".

### Up next panel

A 360px right column on mouse layouts, opened by the player bar's toggle. The player bar's toggle, ×, and Esc open and close it. At tablet width it overlays the content.
- **Surface:** the ground with a full-height wash (dark stops at 0, 45%, 70%, 100%; light `hsl(h 32% 84%)` to `hsl(h 22% 88%)` at 55%, then the ground). A 1px hairline on its left edge. Padding 16 12 0. It has no cover and no title, artist or heart block, since the player bar shows them.
- **Header row** (40px, top padding 16): "Up next" (22/28, 700), then a **See all** link (15/600, text colour) to the Queue page, then the round × button ("Close Up next"). The panel has no ··· button.
  - The header has padding 0 4 0 12, gap 8, 4 below. See all has 4 on its right. The × is a 36px circle in the Pill fill with the glyph in the text colour.
  - See all stays visible when nothing is queued.
- **Up next:** the next six tracks, autoplay items hidden. Rows are numbered by their position in the queue and listed in queue order. On a Various Artists album each row shows the track's own artist.
  - Rows are the 52px rows with 40px art (r4), the title 15/20 400 and the artist 13/18 in the wash secondary.
  - Rows reorder by dragging the whole row with the pointer, with no handle. It uses the Queue page's drop line and auto-scroll, and only within Up next. Dragging a More like this row into Up next queues it there. More like this rows can't be reordered. On touch, press and hold opens the row menu, so drag starts only with a mouse or pen.
  - Rows use the Queue row menu: Remove from queue, Go to Album, and Play next moves the item.
- **More like this** (17/22) with the ∞ autoplay toggle and its tracks. The header has 16 above and 4 below (code: 24 above), padding 0 12. The ∞ toggle is 32px.
  - A clicked track plays from More like this and never joins the queue.
  - 10 rows, then the "Show more" pill (+10, up to 90). It is the playlist page's Show more pill.
  - Autoplay (∞) is on by default. On: the accent fill with the on-accent glyph. Off: the pill fill with the text-colour glyph (≥3:1). It is never white on a pale fill. A track with no analysis keeps the toggle enabled and shows the setting as it is.
- **Empty lines** (15/20 secondary, aligned with the row text):
  - Nothing queued after the current track: "Nothing up next. More like this keeps playing when this track ends." With autoplay off: "Nothing up next."
  - No analysis for the track: "Coral hasn’t analysed how this track sounds yet. Similar tracks show up here once it has."
- Contrast, measured on rendered pixels: track titles are 8.2:1 dark and 12:1 light.

### Menus

At narrow widths every menu is the iOS-style menu from the ··· (see "Track rows").
- **Ways in:** a card's or header's ··· and right-click open the same menu. ··· anchors it under the button with its right edge on the button's. Right-click opens it at the pointer. It flips to stay inside the window. Right-click replaces the browser menu only on rows, cards, artist cells and the player bar's track. Everywhere else the browser keeps its own menu. Shift+F10 and the Menu key open it on the focused row.
- **Look:** 248px wide (submenus 232), padding 6, r12. Background `rgba(30,35,43,.88)` dark / `rgba(246,248,250,.92)` light, blur 30 saturate 1.6. Edge: inset .5px `rgba(255,255,255,.12)` dark, `rgba(17,24,33,.12)` light. Shadow: level 2.
- **Items:** 36px, r8, padding 0 10, gap 12, an 18px icon in the secondary colour, and 15px text. Labels stay on one line and end in "…".
- **Highlighted item** (pointer, keyboard, or an open submenu): `rgba(255,255,255,.13)` dark, `rgba(17,24,33,.07)` light.
- **Separators:** 1px hairlines, margin 5 10.
- **Destructive items** use the error colour (`#FF8A80` / `#A3352E`) for text and icon, also when highlighted.
- **Submenus:** a 16px secondary chevron at the right end. A submenu opens beside its item (to the left when there's no room on the right) and lines its first item up with its parent item.
- **Keyboard:** arrow keys move, Enter picks, → and ← open and close a submenu, and Esc closes and returns focus to whatever opened the menu.
- **Avalonia:** the same menu, drawn by the app as a styled ContextMenu, so it looks the same on macOS and Windows.
- **Track menu** (272px wide so its longest label fits; its right edge stays on the button's):
  - Play next, Add to queue, Start radio (radio glyph), Add to playlist ›, Download (desktop), Add to favourites / Remove from favourites, a separator, then Go to Album and Go to Artist.
  - Hide Go to Album on that album's own page.
  - With 2+ main artists, Go to Artist becomes a submenu of their names. On a compilation track it opens that track's own artist (the chooser when there are several), never Various Artists.
  - Then a group with "Don’t recommend this track" (circle-slash glyph). On a hidden track it reads "Recommend this track again" (sparkle glyph).
  - In a playlist, a last group holds "Remove from playlist" (destructive), after the recommend group.
  - Start radio is on library rows only. Queue and Up next rows have no Start radio.
- **Add to playlist ›:** New playlist, a separator, then the playlists with 24px mosaics, most recently changed first. Mosaics have r4 and 12px quarters.
- **Queue row:** Play next, Add to playlist ›, Add to favourites, a separator, Go to Album, Go to Artist, a separator, then Remove from queue (destructive, no confirmation). Play next moves the item. On desktop the recommend group sits before Remove from queue.
- **Album (card or page ···):** Play next, Add to queue, Add to playlist ›, Download (desktop), Add to favourites, a separator, then Go to Artist (a submenu with 2+ artists).
  - Go to Artist lists the album's artists without Various Artists. It is left out for compilations and whenever no artist remains. Each track's own artist stays reachable from the track menu.
  - A focused card gets a 2px ring in the text colour while its menu is open.
- **Artist:** Play next, Add to queue, Download (desktop), Add to favourites, a separator, then Discography. For admins, a separator and "Merge with…" (merge glyph) come last.
- **Playlist header ···** (220px wide): Rename, Add to queue, Download (desktop), a separator, then Delete playlist (destructive).
- **Download** sits after Add to playlist in the track, album, artist and playlist menus, on desktop when the server is on another machine. Once downloaded it reads "Remove download", with no confirmation. The item is never hidden.

### Sort menus

The menu look, with a checkmark column. The check column is 18 wide and stays empty on unchecked rows. The menu's right edge lines up with the button's. No option without data behind it.
- Albums: Recently added / Title / Artist / Year.
- Artists: Name / Most releases (`releaseCount`, highest first, ties by name. The server sorts, so it holds across pages).
- Tracks: Title / Artist / Album.
- Discography: Newest / Oldest / Title.
- Playlists (220px): Recently changed (default), Recently added, Name. The menu top is 56 from the window top (8 under the button).

### Toasts and banners

- **Toast:** a 48px glass pill centred over the content area (from the sidebar's right edge to the window's right edge), its bottom 108 from the window bottom (20 above the player bar). Use `role="status"`.
  - The cover at 30px (r5), the text 15/600 on one line, and an action in accent text.
  - Padding 0 8 0 10 with an action, 0 16 0 10 without. Gap 12. Radius 12.
  - Surface: the Menu glass with its .5px edge. Shadow `0 12px 36px rgba(0,0,0,.45)` dark, `0 10px 30px rgba(17,24,33,.16)` light.
  - Undo: a text button, 34 tall, padding 0 14, 15/600, in the accent text colour (light `hsl(h 35% L)`).
  - A toast with an action (Undo) lasts 8 seconds. One without lasts 4. Every toast stays while hovered or while its button has keyboard focus, and the timer starts again when it leaves. A new toast replaces the old one.
  - Queue toasts: after Play next or Add to queue, "Playing next" or "Added to queue" with Undo.
- **Banner:** a toast with two lines and a glyph.
  - Centred on the content, its bottom 108 from the window bottom. Padding 10 12 10 14 with a button, 10 20 10 14 without (offline toasts: 10 16 10 14). Gap 12, at most 520 wide (offline toasts 480), r12, the Menu glass and the toast shadow. It grows past 48px when needed.
  - The glyph is 20px, secondary. First line 15/20 600, second line 13/18 secondary.
  - The button is a 32px pill, padding 0 14, full radius, 13/600, 8 from the text. "Play here" uses the Accent fill. "Play on…" uses the Pill fill.
  - A long title wraps the first line to at most two lines. If it still doesn’t fit, only the title shortens with "…", so the rest of the line always shows (for example "For Your Sampling Pleasure A. B… isn’t downloaded"). Use the full title, including "(feat. …)".

### Dialogs

- **Dialog:** 420px centred, top 260. Background `#1B2027` dark / `#F1F4F7` light, r16, padding 24, over the scrim. The scrim covers the whole window, sidebar and player bar included. Edge: inset .5px `rgba(255,255,255,.12)` (light `rgba(17,24,33,.12)`). Shadow: level 4.
  - Title 22/700 with 16 below. The body is 15/22 secondary. The button row sits 24 below the body, buttons right-aligned with gap 12.
  - Buttons are 40px pills, padding 0 20, 15/600. Cancel is glass. The primary is the accent fill: the playing cover's accent, or coral (hue 5) when nothing plays. Destructive is the error colour filled, with `#10141A` text dark / white text light. The confirm button in delete and remove dialogs is destructive. Every other dialog keeps the cover accent.
  - Enter confirms, Esc cancels, focus is trapped, and on open focus goes to the field (or to Cancel when there's no field).
- **Text field:** 44px, r10, 17px, padding 0 14. Background `rgba(255,255,255,.06)` dark / white light. A 1px hairline at rest and a 2px accent ring when focused. The focus ring is the accent text colour in dark (`hsl(h 85% 85%)`) and the accent fill in light. The caret is 1.5 wide and 20 tall in the same colour.
- **Artist chooser:** clicking the artist line on an album with 2+ album artists opens a centred 400px dialog. Esc, × or a click on the scrim closes it. Focus is trapped inside while it's open.
  - Padding 16 12 12. Header padding 0 4 8 12: the title "Artists" 22/700 and a 32px close circle in the Pill fill with the glyph in the text colour.
  - Rows: 60px, padding 0 12, gap 14, r10 (Row hover fill on hover). A 40px person tile (r6, the Tile fill, an 18px glyph in the secondary colour), the name 17/400 and a chevron in the secondary colour. Separators start 66 from the left and stop 12 from the right.

### Card button (Sign in and Sign out)

Sign in and Sign out share one button.
- A full-width card, 52 px tall, radius 12, in the settings-group fill (dark rgba(255,255,255,.05) with no border; light rgba(255,255,255,.55) with an inset 1 px rgba(17,24,33,.10) hairline). The label is centred, 15/600, in Coral's text colour (dark #FF8A7F, light #7C403C). It is never styled as destructive.
- **Pressed and hover:** the fill gets the row hover overlay.
- **Disabled** (Sign in before both fields are filled): the label at .4 opacity. The card stays.
- **Busy:** a small spinner in the same colour replaces the label. The button keeps its size.
- **Keyboard focus:** a 2 px focus ring, offset 2, radius 14.
- **Where:** Sign in on the web sign-in page at every width, its error state, desktop's sign-in and server setup, and the sign-in page shown after a session expires. Sign out in Settings, web and desktop.
- Onboarding's "Continue" buttons are step buttons and keep their own style. Dialog buttons, such as "Sign out" for another device in Sessions, stay dialog button pairs.
- Other card rows with centred 15/600 brand text ("Sign out all other sessions", "Scan all folders now") use the same look.

### Pills and segments

- **Glass pill:** the Pill fill with the glass pill edge. Small pills are 32 tall, padding 0 14, full radius, 13/600 (Sessions Sign out, Rename, Recommend again, Change, Merge).
- **Segment pills** (search scopes, Favourites, Discography): 32 tall, padding 0 14, full radius, 13/600 (code: padding 0 16), gap 8. The selected pill uses the Selected segment colours. The others use the Pill fill with the glass pill edge. Single-select, with `aria-pressed`.
- **Segmented control** (Appearance): a group with padding 2, gap 2, full radius, the Pill fill. Each segment is 30 tall, padding 0 12, full radius, 13/600. The selected one uses the Selected segment colours.
- **Grid/list switch:** a group with padding 2, gap 2, full radius, fill `rgba(255,255,255,.04)` (light `rgba(17,24,33,.04)`). Each button is 32px. The selected one has the Pill fill with the glass pill edge and a text-colour glyph. The other has a secondary glyph. The sort button is 36px with the glyph in the text colour.
- **Show more:** a 40px pill in the Pill fill (the web adds the pill edge), padding 0 24, 15/600, left-aligned, 8 under the rows.

### Cover tile (no cover and loading)

- **The tile:**
  - Fill: dark `rgba(30,36,44,.36)`, light `rgba(255,255,255,.34)`, with `backdrop-filter: blur(30px) saturate(1.4)` over the page's wash. Desktop uses the same fill over its blurred band.
  - Edge: a 1 px inner edge plus a 1 px top highlight, in white at .10 dark and .75 light.
  - Corners: each place keeps its own radius: header, cards and the 56 px player-bar art 8; panel rows, track rows, the sidebar and other small art 4; mosaic quarters 0. Covers are never round, the mini player included.
- **No cover** is the tile with the outline note (24-unit viewBox, stroke 1.5: `M9 18V6l10-2v12`, circles at 6.5,18 and 16.5,16, r 2.5), centred.
  - Size: min(30 px, 40% of the tile's width), drawn only on tiles at least 28 px wide.
  - Colour: #B8C1CC dark, #4F5A67 light.
  - Accessibility: `role="img"`, `aria-label="No cover"`.
  - A release with no artwork URL is "No cover" at once. A cover that fails to load (error or 404) switches to "No cover".
- **Loading** is the same tile without the note, with `aria-hidden`.
- **Everywhere covers appear:** album header (232), cards (169 at 1440), Up next rows (40) and the player bar (56), track rows with art (40), sidebar (32), the desktop mini player, phone-width Now playing (full width), search results, and the menus' and dialogs' small art.
- **Playlist mosaics:** each missing quarter is the tile with square corners, and the note follows the 28 px rule. A playlist with no covers at all is a single no-cover tile.
- **No artist images:** artists use the person-glyph tile.

### Spinner and progress ring

- **Spinner:** a 22px ring, stroke 2.4, round caps. The full circle is the hairline colour. A quarter arc on top is the secondary colour.
- **Progress ring:** drawn in a 24 box: a circle of r 9, stroke 2.4, round caps, starting at 12 o'clock. The track is the hairline colour. The arc is the secondary colour in the sidebar and in track rows, and the accent text colour on the page's download circle and on the Downloads page.

### Loading, empty and error

- **Page loading:** show a loading state only after 300ms. A faster load shows nothing.
  - Home: the h1, then the spinner and "Loading your library…" 15px secondary, 12 between them.
  - Album, artist and playlist: a skeleton in the Skeleton bars colour. No shimmer animation. The page has no wash while it loads.
  - Skeleton header: the page header row. A 232px block, r8. A column with gap 12: a 420×44 title bar (r8), a 160×18 artist bar and a 240×14 details bar (r6). Then, 12 lower, two pills: 104×40 and 118×40 (full radius), gap 12.
  - Skeleton rows: 8 rows, 52 tall, padding 0 12, gap 16. Each has a 24×14 bar, a title bar between 200 and 360 wide (lengths vary per row), and a 36×14 bar at the right. All r6.
- **Page error:** every page that fails to load shows, under its h1, the server's message (or "Couldn’t reach the server.") 15/22 secondary, at most 520 wide, with 16 below. Then a glass "Try again" pill, 40 tall, padding 0 20, 15/600, that reads "Trying…" while it runs.
- **Server unreachable mid-session (web):** a 56px card above the h1 on whatever page is open. It shows a warning icon in the error colour, "**Can’t reach the server.** What’s already loaded keeps playing, and Coral reconnects on its own.", and Try again. It goes away by itself on reconnect. Controls that need the server (play something new, favourite) show the same card.
  - The card has 28 below, padding 0 8 0 16, gap 14, r12, the Card fill with an inset 1px hairline. The first sentence is 600 in the text colour. The rest is 15px secondary on the same line. Try again is the glass pill.
  - Development builds add the proxy line (see "Can't reach Coral") under the card's text.
  - Desktop shows the Offline pill in its place (see "Offline on desktop").
- **Can't play a track:** the artist line in the player bar and in Now playing becomes "Can’t play this track · skipping" in the error colour, on one line. Then skip to the next track after 2 seconds. It uses the artist line's size: 13/18 in the player bar, 15/20 in the panel.
- **Empty states with a button** ("Downloaded only"): the empty layout with a title and one pill button, no subtitle.
- **Explainer lines** are 15/22 secondary, at most 520 wide.

## Screens

### Sign in and setup

- **Layout:** a centred 360px column (400px for the setup steps) on the coral wash plus the dot grid at 35%. On a 1440×900 window the column starts at top 190. Narrow: 16 from each side, top 140.
- **Logo block:** the mark is 96px (120px at narrow width), with "Coral" 34/700 under it. Gap 8 between the mark and "Coral" (line height 1.2, −.02em), 32 below.
- **Field group:** one glass group, r12, the Card fill (`rgba(255,255,255,.05)` with an inset 1px `.08` edge; light `rgba(255,255,255,.55)` with a `rgba(17,24,33,.10)` edge).
  - Row: 52 tall, padding 0 12 0 16, gap 14, a 22px icon, 17px text. Icon and placeholder in the secondary colour. Separators start 50 from the left, inset to the text.
  - Password row: a 32px eye button at the right ("Show password"). Masked dots are 20px with 4px letter spacing.
  - Error field: a 1.5px ring in the error colour around the group (r12), the field's icon in the error colour, and a trailing warning icon ("Problem with this field"). The error line is 15px in the error colour, margin 12 4 0.
- **Button:** the card button, 20 below the group. It stays disabled until every field is filled. Enter in the password field submits.
- **Web sign-in:** Username and Password only. The server serves the web app, so there's no Server field. On a failed login (401), the Password field gets the error ring and warning icon, and "Username or password is incorrect" shows under the group.
- **Web first run** (`/api/auth/status` → requiresSetup): two steps.
  - Step indicator: gap 6, 24 below. Active: a 20×6 pill, full radius, `#FF8A7F` (light `#7C403C`). Inactive: a 6px dot, `rgba(255,255,255,.28)` (light `rgba(17,24,33,.22)`). The step title is 22/28 700, centred, 16 below.
  1. "Create the admin account": Username and Password, then Continue. This calls register.
  2. "Add your music": one list of folders, each row showing its track count or "Scanning", then an add field with the placeholder "/path/to/music" and Add (disabled while the field is empty), then Done. Done goes to Home, which shows its scanning state.
  - Folder rows: 56 tall, the path 17px, the count 13px tabular secondary, a hairline under each. The add row shows a 2×20 accent caret and a text "Add" button (17/600, 40 tall, padding 0 10, .4 while disabled).
- **Desktop sign-in:** inside the window chrome. Fields are Server, Username and Password. The column sits at top 90 in a 1040×720 window. On sign out the Server field stays filled.
  - An unreachable server gives a ring on Server and "Can’t reach this server".
  - **Server not set up:** "This server isn’t set up yet. Finish setting it up in a browser at <host:port>." The address is a link that opens the default browser, in Coral's text colour and underlined. It is exactly what the user typed, with http:// added if they left it out. Sign in stays disabled.
- **Music folder placeholder** (onboarding and Settings › Music folders) follows the server's OS from system-info: Windows "C:\Music", macOS "/Users/you/Music", Linux "/srv/music", and "/path/to/music" if the OS is unknown. It is a placeholder only. Nothing is pre-filled.
- **Can't reach Coral (web, before sign-in):**
  - Trigger: on the sign-in, setup and first-user pages, `/api` answers 502, 503 or 504, or the request fails with a network error. That includes the page's first status check and a submit. Under `bun run dev` the usual cause is the dev proxy pointing at an API that isn't running.
  - The state replaces the form. The logo and "Coral" stay, then "Can’t reach Coral" (22/28, 700), then "The server isn’t answering. It may be starting up or offline." (15/20 secondary, 6 under the title), then a full-width accent "Try again" button, 24 under the line, which reads "Trying…" while it runs. It uses `role="alert"`. It has no glyph, because the logo sits above it.
  - It retries on its own every 10 s. When the server answers, the form returns with the typed username kept. The password is cleared.
  - Development builds only (`import.meta.env.DEV`): under the button, a hairline card in 13/18 secondary reads "**Development build**" (in the text colour) and then "The API proxy points at <target>. Set CORAL_API to your Coral server, then restart bun dev." <target> is the proxy target that Vite logs. The card is 24 under the button, padding 12 14, r12, the Card fill with an inset 1px hairline.
  - "Couldn’t reach the server." never shows as an inline form error. The wrong-password line stays as it is.
  - Contrast, measured on rendered pixels: the secondary line is 5.1:1 dark and 5.2:1 light, and the dev card is 6.0:1 dark and 6.4:1 light.
- **Sign out:** clear the session, show the sign-in screen, and stay there. Never sign in again on its own, even when local-network sign-in would allow it. The next sign-in happens only when the user presses Sign in.

### Home

- Card rows with section headers and See all.
- **No music on the server:** a coral wash, then a centred 420px column about 120px below the h1. It holds the stacked-squares illustration, "Add your music" 22/700, and "Point Coral at the folder on the server where your music lives. It finds new files on its own after that." A 50px accent pill, "Add a music folder", opens Settings › Music folders. Non-admins see the same text without the button, plus "Ask the server’s admin to add one."
  - Wash: dark `hsl(5 40% 34%)` at 0, `hsl(3 36% 29.5%)` at 279, `hsl(359 30% 19%)` at 434, the ground at 620. Light `hsl(5 32% 84%)` to `hsl(5 22% 88%)` at 341, the ground at 620.
  - Illustration: a 130×120 box with 28 below. Four shapes, back to front:
    - a 64px square, r12, at (4, 0), `#2A313A` dark / `#3A434E` light;
    - a 56px circle at (66, 22) filled with `conic-gradient(from 200deg, #cfe8ff, #f6d0ff, #d2fff0, #fff1c9, #cfe8ff)`;
    - a 64px square, r12, at (26, 22), `#FF6B5E`;
    - a 64px square, r12, at (46, 46), `#2A313A` dark / `#3A434E` light.
    - Each square has a .5px inner edge and the shadow `0 10px 24px rgba(0,0,0,.4)` (light .18).
  - The title has 8 below. The body is 15/22 secondary with 24 below. The button is 50 tall, padding 0 28, full radius, 17/600, the Accent fill with `0 8px 24px hsla(5,70%,55%,.3)` (light .2).
- **Nothing played yet:** sections with data render normally. A section waiting on plays keeps its header and shows one secondary line in place of cards. "New to you": "Play a few albums and music you haven’t heard yet that sounds like them will show up here." A section that's empty for any other reason stays hidden.

### Search

- Search: pills All / Tracks / Albums / Artists, 28 below them.
- Then a two-column row (2 : 3, gap 32): "Top result" and "Tracks".
  - Top result card: 216 tall, padding 20, r12, the Pill fill with the glass pill edge. The content sits at the bottom, gap 16: a 96px tile (r12, Tile fill, person glyph for artists), then the name 28/34 700 (−.02em) and its kind ("Artist") 13px secondary. Top result has no Play button.
  - Tracks: rows with art. The second line reads "Artist · Album".
- Then "Albums" as a card row with See all.
- **No results:** centred, 120px down: "No results for “term”" 22/700 and "Check the spelling, or try an artist, album or track name." The column is 440 wide. The title has 8 below. The body is 15/22 secondary.
- A merged-away spelling stays searchable: "Dj Marky" finds DJ Marky.

### Albums

- The 6-column card grid, row gap 28. The top bar has sort plus the grid/list switch. The list view uses the iOS album list rows.

### Artists

- A 4-column grid of 64px cells: 48px person tile, name 17/400, "N releases". Sort is in the top bar.
  - Grid: column gap 24, row gap 4, −12 side margins. Cell: padding 0 12, gap 14, r8 (the Row hover fill on hover). Person tile r8 (code: r4), the Tile fill, glyph in the secondary colour. Name 17/22.
- **The line under the name** is "N releases" or "1 release", from the artist list's `releaseCount`. There is no "Appears on" line.
  - The server computes `releaseCount`: the number of distinct albums the artist is linked to in any role (album artist, track artist on a compilation, featured, remixer), of any type (album, EP, single, mini album, compilation). Every listed artist has at least 1, so there is no 0 state.
  - The apps never count from the album list. It carries only album artists, which made some artists look like 0.
  - Until the server field ships, the apps keep the previous count.
  - iOS uses the same field and copy.
- **Various Artists is never an artist:** the server leaves it out of the artist list and its sorts, on every client. Compilations stay under Albums and on each real artist's page under Appears in.

### Discography

- Reached from See discography. The h1 (20 below), then the filter pills, then sections with 22/700 headers. The wash is the newest release's hue and 600 tall. The top bar has sort plus the grid/list switch.
- **Pills:** All, then one per type the artist has releases of, in the type order. Segment pill style. The pill row has 28 below.
- **Types and order:** Albums, EPs, Singles, Featured in, Remixer in, Appears in. A type with no releases gets no pill and no section. There's no separate Compilations type: compilations the artist is on go under Appears in.
- **All**, the default, lists every type under its 22/700 heading, in that order. Sections are 32 apart.
- **One type** shows only that type's cards, without a heading. Selecting the active pill again does nothing. All goes back.
- Sort and the grid/list switch apply to what's shown. The filter resets to All each time the page opens. Back/forward restores it within the session.
- **Fewer than 2 types:** no pill row, because All and the single type would show the same thing.
- **Card subtitles:** the artist's own releases read "Album · 2019" (or EP, Single). Releases by other artists (Featured in, Remixer in) read "<main artist> · year", for example "Charli Brix · 2023". Compilations read "Compilation · year". Mini albums are listed under EPs and read "EP · year", like iOS's type label, so a card's word matches its pill. "<main artist>" is the release's full artist line ("A, B · 2019", trimmed with the year kept), like iOS's artist line. A remixed compilation reads "Various Artists · year".
- Web and desktop keep the All pill. iOS shows ✕ plus the chosen chip, where ✕ means All. The behaviour is the same.
- If iOS settles a detail differently, web and desktop follow it after a new approval.

### Album page

- The page header, then the track list at full width. The list has no width cap.
- **Details line:** starts with the genre when more than half the tracks share it. Until every server splits genre tags, cut each track's genre at the first ";", "/" or ",", trim it, then count. Travel Light reads "Dancehall · 2018 · …".
- **More by <artist>** follows the iOS album page rules: at most 4 releases, See discography.
- **Separator:** between Sonically similar and More by <artist>, a 1 px rule in the divider colour (dark rgba(255,255,255,.08), light rgba(17,24,33,.10)) across the content width, 32 px above the next heading. It's decorative (aria-hidden).
- **Compilations:** a compilation is type Compilation, or has more than 3 album artists in the Main role. Remixers and featured artists never count, so a remix album with 1 Main artist and 27 remixers is no compilation. Its artist line reads "Various Artists" as plain text with no link. Each track shows its own artists.
- **Artist line with 2+ artists:** opens the artist chooser dialog.

### Artist page

- The artist header, then "Your most played" in two columns, then the sections with See discography.

### Playlist page

- Like the album page. The header is a 232px 2×2 mosaic, the title 48/700, then "Playlist · N tracks · M min" and Play, Shuffle, ···. Rows have 40px art, title, artist and duration. The wash takes the hue of the first cover, 600 tall. The glow image starts 150 down and is 450 tall.
- **Empty playlist:**
  - Header: the 232px tile with the note glyph replaces the mosaic, and the wash is coral.
  - Details line: "Playlist · 0 tracks".
  - Buttons: an accent "+ Add music" pill replaces Play and Shuffle. It focuses the sidebar Search field. Every result's menu has Add to playlist. The ··· circle stays, with Rename, then a separator, then Delete playlist. Add to queue is hidden while the playlist is empty.
  - Body: "You can also add tracks with Add to playlist in any track’s ··· menu." (15px secondary), 16px under the pills.
- **More like this** (desktop): under the track list, 48 above. Hidden for an empty playlist and offline.
  - Header: "More like this" 22/700, with a 36px glass refresh circle on the right ("New recommendations"). The refresh glyph is 18px. The header row centres its items.
  - Rows: the playlist's 52px rows (40px art, title, artist, duration), then a 32px glass + circle ("Add <title> to this playlist"). Once added it is an accent circle with ✓ ("<title> added") until refresh. Click plays the track. Right-click opens the track menu.
  - The + glyph is 16px. The added circle is the Accent fill with an on-accent ✓ (`#10141A` dark, white light). Hovered rows get the Row hover fill.
  - 10 rows, then the Show more pill (+10, up to 50).
  - Empty: "Coral hasn’t analysed these tracks yet." (15/20 secondary).
- **New playlist:** opened from Playlists' "New playlist" pill and from Add to playlist › New playlist. A 72px tile (r8, the Tile fill, the note glyph in the secondary colour, 16 from the field) sits next to the "Playlist name" field. Create stays disabled until the name has text. Opened from Add to playlist, the track goes into the new playlist and the toast reads "Added to <name>". After Create from the Playlists page, open the new playlist.
- **Rename:** the same dialog, titled "Rename playlist", with the 72px mosaic (36px quarters), the field prefilled and all of it selected, and Save.
- **Delete:** "Delete <name>?" with the body "Deletes <name> on every device. The tracks stay in your library.", then Cancel and "Delete playlist" (destructive). Afterwards go back to Playlists.

### Playlists

- The h1, then three pinned tiles in a 3-column grid, gap 16, 40 below.
- Tile: 80 tall, padding 0 16, gap 16, r12, the Pill fill with the glass pill edge. A 48px icon tile (r8), the name 17/22 600, a 13px secondary line, and a chevron in the secondary colour at the right.
  - Favourites: a `#FF6B5E` tile with a white heart. Line: "86 tracks · 14 albums · 9 artists".
  - Recently played: a Tile-fill tile, no second line.
  - Tracks: a Tile-fill tile. Line: "12,480 tracks".
- Then "Your playlists" as a card grid.
- Sort is in the top bar, with the "New playlist" pill.
- **No playlists:** the sort button and the top-right New playlist button are hidden. Under "Your playlists", a "New playlist" row and "Make a playlist here, or with Add to playlist in any track’s ··· menu." The row is the only call to action.
  - The row is 72 tall, padding 0 4, gap 16, 12 below. The tile is 56px, r8, the Tile fill, a + glyph in the text colour. The label is 17/600. The explainer is 15/22 secondary.
- **Narrow:** New playlist is a 36px + circle beside the sort button.

### Favourites

- No art header. Segment pills Tracks / Albums / Artists, with Play and Shuffle on the right of the same row. The row has 24 below (28 on the empty page).
- The Albums tab is the card grid. The Artists tab uses the Artists-page cells.
- **Empty tab:** the pills stay, and Play and Shuffle hide.
  - Tracks: "Tracks you favourite show up here. Click ♡ in the player, on Now playing or in any track’s ··· menu."
  - Albums: "Albums you favourite show up here. Click ♡ on any album."
  - Artists: "Artists you favourite show up here. Click ♡ on any artist."

### Recently played

- Card grids grouped by day: Today, Yesterday, then Earlier this week and Earlier this month. After that, one group per month, labelled with the month name ("November"), plus the year when it isn't the current year ("November 2025").
- Playlists show their mosaic with the subtitle "Playlist".

### Tracks

- The h1 (4 below), then the count line 13px ("7,661 tracks", 20 below). A "Find in tracks" field (320px) sits left of Play and Shuffle. Sort is in the top bar. There's no letter index.
- The field is 36 tall, padding 0 10, r10, the Field fill, an 18px glyph and a 15px placeholder.

### Queue

- The Queue header, then the playing track, then Up next.
- Drag handles always show, with no ⊖ circles. Removal is the row's menu (swipe on touch).
- Rows are numbered by their position in the queue and listed in queue order. On a Various Artists album each row shows the track's own artist.
- **Clear** empties Up next only. The page then shows the playing track and the Up next empty line.
- Once the last track ends with autoplay off, the player bar stays, paused on that track.

### Settings

A page reached from the sidebar gear. Content is a 640px column under the h1 (24 below), made of cards.
- **Cards:** the settings group fill, r12, 32 apart. Dark has no border. Light keeps the hairline. Group headers are 17/22 600 in the text colour, 12 below.
- **Rows:** 52px, padding 0 16, gap 14, a 22px icon, 15px text, value and chevron. The value is 15px secondary, tabular. The chevron is 18px, secondary. Separators start 52 from the left (past the icon). The account row's separator and the one before a card's last row span the full width.
- **Account card:** a 76px row with a 52px initial circle, the username 17/22 600 and the role 13/18 secondary (desktop: `host · role`, for example "coral.home:7124 · Admin"), leading to Account. Under it, Sessions with its count, then "Hidden from recommendations".
  - The circle is `#FF6B5E` with `#10141A` text 22/600 (light `#7C403C` with white).
- **Server (admins only):** Music folders (count), Sound analysis ("N at once"), then Manage artists.
- **App:** Appearance as an inline segmented control (Match system / Light / Dark), then Streaming quality with a value ("Original") and a ⌄ (gap 6) that opens a menu: Original, 320 kbps, 256 kbps, 192 kbps, 128 kbps. There's one quality, since big screens have no Wi-Fi/mobile split. No Equalizer, and no Downloads on web.
- **Sign out:** the card button.
- **Narrow Appearance:** the segments keep their size. Below 768 the row reads "Appearance › Match system" and opens an Appearance page as on iOS: two light/dark previews, then a "Match system" toggle with the footer "Follows your device’s light and dark setting." No settings text below 13px.
- **Account page:** an 88px initial circle (the letter 34/600) with the name 22/700 and the role 15px secondary, gap 20. Then a Username / Role card with no icons, separators 16 from the left. Then "Change password": a card with three fields (Current, New, Repeat new) and a right-aligned "Change password" pill, disabled until all three are filled and New matches Repeat.
  - The password card has padding 16. Its three 44px fields are 12 apart, each with an inset 1px hairline.
- **Sessions page:** "This browser" ("This computer" on desktop) with a Rename pill, then "Other sessions": 64px rows with the device, a "kind · last seen" line, a small Sign out pill, and a last row "Sign out all other sessions".
  - Each group has a 17/600 header. Row: the name 15/20, the line 13/18 tabular secondary ("Web · Active now", "iOS · 2 hours ago").
  - Session rows show device names as Play on does (for example "iPhone 17 Pro", "saturn").
  - "Sign out all other sessions" is a 52px row, centred 15/600 in the brand text colour.
- **Rename this device:** the Rename pill opens the dialog "Rename this browser" / "Rename this computer": the name field (prefilled, focused), the footnote "Your other devices show this name in Play on.", and Cancel / Save. Save calls `PATCH /api/devices/{id}`. An empty name restores the system default.
  - The dialog is 420 wide, top 260. The footnote is 13/18 secondary, 12 under the field.
  - Rename fails: the dialog stays open and "Couldn’t rename this browser. Try again." ("this computer" on desktop) replaces the footnote, in the error colour.
- **Music folders page:** the setup folder list (path, count or "Scanning · n of m") ending in the add row (/path/to/music and Add), then a card with "Scan all folders now". Sound analysis follows the iOS Sound analysis page in the same column.
  - Rows are 56 tall with the path 15px. Add is a 40px glass pill, .4 while disabled. "Scan all folders now" is a 52px row, centred 15/600 in the brand text colour.
- **Hidden from recommendations:** the row (circle-slash glyph, count, chevron) opens a page with the h1 (8 below), then 15/22 secondary "Coral leaves these tracks out of More like this, radio and playlist suggestions." (24 below), then a card of 64px rows, newest first: 40px cover (r4), title 15/20, "Artist · Album" 13/18 secondary, and a small "Recommend again" pill. A row leaves the list at once and the toast shows.
  - Rows have padding 0 16 and gap 14. The title and the detail are each on one line with "…". Separators start 70 from the left (past the cover).
  - Empty: the h1, then "To hide a track, open its menu and choose “Don’t recommend this track”." 15/22 secondary. The Settings row shows no count.
  - Failed load (desktop): the h1, then "Couldn’t load your hidden tracks." 13/18 secondary.
  - Toasts, with the track's cover: hiding reads "Hidden from recommendations" with Undo. Recommending again (menu or Settings) reads "Recommended again" with Undo. The track leaves More like this at once, and autoplay items of it that haven't played yet leave the queue.
  - Narrow: the menu item sits at the same place in the narrow menu. The page follows the same column.
- **Manage artists** (admin only):
  - Header: the 34/700 title "Manage artists", no button. Under it, 15/22 secondary: "Coral found artists you can merge."
  - Cards: 640 wide, the Settings card style. Sections are 48px apart. Rows inside a card touch.
  - **Different spellings for the same artist:** a 17/600 heading, no count. One 56px row per group: the names (most releases first) joined with " · ", under them "5 releases". On the right **Keep apart** (a quiet text button) and **Merge** (a small pill that opens the Merge dialog). The card ends with a 48px row "+ Merge other artists…" (15/600, plus icon, hairline above) that opens the merge wizard with nothing ticked. With no spelling suggestions, the card holds only this row.
    - Row text: the names 15px in the text colour, the second line 13px secondary. Keep apart is 13/600 secondary text. The + rows use the brand text colour (`#FF8A7F` dark, `#7C403C` light) for the glyph and label.
  - **Frequent collaborators:** the same rows for names the indexer splits ("Pola & Bryson"), with "Credited together on 84 tracks" under them, most first. **Keep apart** and **Merge** (opens the Make one artist dialog). The card ends with a "+ Make one artist…" row, styled like "+ Merge other artists…", which opens the Make one artist dialog with an empty name. The section always shows.
  - **Merged artists:** every merge and make-one-artist together, newest first, showing the latest 3. Row: the kept name, "From <other names, joined with and> · 5 Dec", and **Undo** (unmerges, or splits again). Under the card, left: "N groups kept apart · **Show**" ("1 group kept apart"; a group can hold 2 or more names). Right: **Show all N** when there are more than 3. Both expand in place and change to **Hide** / **Show fewer**. Show adds a "Kept apart" card (17/600 heading) below with the same rows (the names joined with " · ", the date, Undo, which returns the group to its suggestions list).
    - Undo, Show, Hide, Show all N and Show fewer are 13/600 in the brand text colour. "N groups kept apart" is 13px secondary.
  - With no suggestions in a list, its card holds only its + row. With none in either, the intro reads "Coral checks your library for artists you can merge."
  - Toasts: "Merged into X", "X is one artist", "Kept apart: <names>", each with Undo.
- **Merge wizard:** a dialog, 520px, top about 120, with "Step N of 3" (13/600 secondary) above each title. Opened from "Merge with…" in an artist's menu, with that artist ticked, and from "+ Merge other artists…", with nothing ticked. The search field is the dialog text field with its focus ring.
  1. **Choose artists to merge:** "Search for artists. Tick the ones to merge." A search field, then up to 8 results: checkbox, person tile, name, release count. Ticked artists stay ticked when the search changes. Footer left: "N artists chosen" (13px secondary). Cancel / Next. Next is disabled until two are ticked.
     - Result rows are about 54 tall: a 20px checkbox (ticked: the brand coral fill `#FF6B5E` with a dark ✓; empty: a 1.5px secondary outline), a 36px round person tile, the name 15px, and the count 13px secondary at the right.
  2. **Choose the name to keep:** "The merged artist gets this name." Radios with release counts. The name with the most releases is preselected. Back / Next.
     - Rows are about 44 tall with a 20px radio. The selected row has the Pill fill at r8 and a coral dot.
  3. **Merge into <name>:** "M of N releases will change artist." Two groups, each newest first, under 13/600 secondary labels: "Changes artist" (title; "2022 · Single · 1 track"; on the right "<old name> → <kept name>" in 13px secondary) then "No change · N" (the rest, nothing on the right). Rows have a hairline between them. The list scrolls inside the dialog (max 400px). Back / Merge.
  - After Merge: the dialog closes, the toast "Merged into <name>" with Undo shows, and the merge is listed under Merged artists.
- **Make one artist dialog** ("Make Pola & Bryson one artist"), 480 wide: a Name field (the label "Name" 13/600 above a 44px field), prefilled with the tag's spelling and editable. A checked box "Also merge “Pola and Bryson”" (15px label, with "Same duo, spelled differently · 1 release" in 13px secondary under it) when another spelling exists. Then "84 tracks move to Pola & Bryson. Pola and Bryson keep their solo tracks." Cancel / Make one artist (accent). Toast: "Pola & Bryson is one artist" with Undo.
- **Make one artist by name** uses the same dialog without the count or the Also merge box. The title is "Make one artist" while the name is empty and "Make <name> one artist" once typed. The body reads "Tracks tagged “<name>” will show as one artist.", and is hidden while the name is empty. Make one artist is disabled while the name is empty. If no tags contain the name, the field shows "No tracks have an artist tag containing “<name>”." in the error colour, and nothing is saved.
- **Merge dialog** ("Merge 3 artists"), 440 wide: "Keep the name" (13/600 label) radio rows, each with its release count, the one with the most releases selected first. Then "All 5 releases will be under L-Side." Cancel / Merge (accent).
- **After merging:** links to a merged-away artist open the kept one. Merges are per server, so every client shows the result after a refresh. The kept artist's `releaseCount` counts the releases of all merged artists together, from the server. iOS has no merge controls. There, merged artists and never-split names show as one artist everywhere.

### Play on

Web and desktop alike. The contract is `docs/plans/remote-control-api.md`.
- **Play on control:** a 36px icon button (screen and speaker glyph, 20px, secondary colour), first in the player bar's right group, before Up next.
  - While another device plays, it becomes a 32px pill: the device's kind glyph (16px) and its name, 13/600 in the playing track's accent text, on the pill background. The pill: padding 0 12 0 10, full radius, gap 6, the Pill fill with the glass pill edge, one line.
  - Its label is "Play on, playing on <device>".
  - It stays at tablet width.
- **Device menu:** the menu surface, 280px wide, right-aligned to the control and 8px above the player bar.
  - Rows: 44px, padding 0 10, r8, gap 12. A 22px kind glyph (browser, computer, phone, tablet) in the secondary colour, and the name 15/20 in the text colour.
  - Order: this device first, then the active device, then the other online devices by `lastActiveAt`, newest first. Web and desktop have no platform output picker, so nothing follows.
  - Active device: the glyph, name and an 18px ✓ at the right end take the accent text colour. If it supports volume, a volume row sits under it: 32 tall, padding 0 12 4 44 (lined up with the names), gap 10, a 16px speaker glyph in the secondary colour, then a 4px slider (r2, the Slider track, the filled part in the text colour). It's the active device's volume (SetVolume). The iPhone has none.
  - Offline devices and remote-only devices (`canPlay` false) are not listed. There are no greyed or "Offline" rows. A device that goes offline drops out of the open menu.
  - No other devices online: after "This browser" / "This computer" (checked, with its volume row) comes the menu separator, then "Open Coral on another device to play there." It is 13/18 secondary text, not interactive, inset to line up with the device names, with 8px above and 10px below.
  - Connecting: clicking a row transfers playback (`Transfer(id, play: isPlaying)`). A ring replaces the ✓ position on the target row for up to 10 s.
  - A failed transfer closes the menu before its banner shows.
- **Narrow (<768, web):** Play on opens as a bottom sheet, as on iOS. It has the same rows, the volume row under the active device, and a grabber, and it scrolls inside the sheet up to 70% of the height.
- **While another device plays:**
  - The player bar's artist line stays the artist. The device shows only in the Play on pill.
  - The controls drive that device, and seek and progress follow the pushed state.
  - The bar's volume control shows only if the device supports volume. Without it, the right group is the Play on pill, Up next and expand.
  - Track lists, the Up next panel and the Queue show the remote state as usual.
  - The music keeps playing where it was. The old device stops only once the new one has started.
- **Banners** (with the kind glyph):
  - **Playing device went offline** (after the 20 s grace): "<device> went offline" / "Pick up where it stopped.", with a 32px accent "Play here" pill. It stays until Play here, until anything plays, until the device comes back, or until Esc dismisses it. Clicking its body does nothing. The player bar shows paused, and its Play also resumes here.
  - **Timeout:** "Couldn’t play on <device>" / "It didn’t respond. Check that Coral is open there."
  - **Any other transfer failure** (other than Timeout, and NeedsUserGesture from a device that isn't a browser): "Couldn’t play on <device>" / "The music stayed on this browser." ("this computer" on desktop). If the music was playing on a third device, the line reads "The music stayed on <that device>." If nothing was playing anywhere (for example a pick from the can't-play banner), the banner is the title only.
  - **NeedsUserGesture** (browsers only; from any other device it uses the line above, or "Couldn’t play this on <device>" for a whole request): "Couldn’t play on <browser name>" / "Click in the Coral tab there, then try again." The same copy shows when a Play, PlayTracks or other command reaches a tab nobody has clicked, and that tab reports a NeedsUserGesture problem. It never falls through to "Nothing here is downloaded".
  - **Nothing playable** (trackId null): NotDownloaded reads "Nothing here is downloaded on <device>" / "Download it there, then try again." Any other reason except NeedsUserGesture reads "Couldn’t play this on <device>", title only.
  - **One track couldn’t play** (a problem with a trackId, alone within 10 s): "“<title>” couldn’t play on <device>" / "Skipped to the next track." It's the same for every reason. The title follows the banner's long-title rule. If the track isn't in the queue this client knows, the line reads "A track couldn’t play on <device>" without quotes, with the same second line.
  - Several per-track problems in a row collapse into one: "Some tracks couldn’t play on <device>".
- **Contrast on art:** wherever the device pill sits over cover art, its glass fill is rgba(10,12,16,.82) in every state, so the accent text keeps 4.5:1 over bright covers. That's the narrow (<768) Now playing top bar on web. On that dark glass the pill's text and glyph use the dark scheme's accent text, hsl(h 85% 85%), in both themes, as iOS does and like the fixed-light round buttons beside it. Those round buttons (collapse, ···) take a rgba(10,12,16,.55) fill on art, so their #F4F6F8 glyphs keep at least 3:1 over a white cover. In the desktop player bar the pill sits on the bar's own surface.
- **Desktop hosting the server:** quitting it takes the server away. Remotes then show the Offline state (the Offline pill) in place of "went offline".

### Track radio

- **Start radio** in the track menu replaces the queue with the track, then up to 50 similar tracks, and plays the track. Nothing is saved.
- **Playing from:** the title tooltip reads "Playing from <track title> radio". A radio has no page, so the title opens the playing track's album. Pages show Play while a radio plays.
- **Radio can't start:** the toast with the track's cover, no action, 4 seconds, padding 0 16 0 10. No similar tracks (404): "No similar tracks yet". Sound analysis unavailable (503) or another error: "Can’t start radio right now". The queue stays as it was.

### Offline on the web

Web has no Downloads, so it has no offline mode. It shows the "Can’t reach the server" card. Desktop with a server on another machine has the offline mode in "Offline on desktop".

## Motion

- **Track change:** applies to the Up next panel and the full Now playing view. The cover crossfades over 240 ms ease-out. Title and artist go out in 120 ms and come in over 180 ms. The Wash and accent move over 400 ms ease-in-out. Up next overlaps the change. This applies to Next, Previous, autoplay and More like this clicks. With reduced motion, everything swaps at once.
- **Toasts:** 8 seconds with an action, 4 without. Hover or keyboard focus holds them.
- **Title tooltip:** shows after 500 ms of hover, or at once on keyboard focus. Hides on leave, blur or click.
- **Loading states** show only after 300 ms.
- **Skeletons** have no shimmer.

## Desktop

### Window

- Set `ExtendClientAreaToDecorationsHint=true` and draw your own chrome. The window is drawn at 1440×900. Corners r12 on macOS and r8 on Windows. Edge and shadow: `0 0 0 .5px rgba(255,255,255,.14), 0 30px 80px rgba(0,0,0,.45)` dark. Light uses a `rgba(17,24,33,.16)` edge with the same shadow. The sidebar keeps its right hairline.
- **macOS:** `TransparencyLevelHint=AcrylicBlur` (native blur) shows behind the sidebar only. The content area paints the solid ground. Sidebar tint `rgba(22,26,32,.66)` dark, `rgba(236,240,244,.60)` light. The traffic lights take the sidebar's top 52px.
  - Traffic lights: three 12px circles, gap 8, at left 20 and top 20, over the sidebar. Colours `#FF5F57`, `#FEBC2E`, `#28C840`, each with an inset .5px `rgba(0,0,0,.2)` edge.
- **Windows 11:** `Mica` behind the sidebar, tint `rgba(15,19,24,.80)` / `rgba(227,233,239,.80)`. The sidebar's top padding is 44px.
  - Caption buttons: three 46×32 buttons flush at the top right, no gap and no fill at rest. Glyphs are 16px, stroke 1.2, in the text colour: minimize is a line, maximize an 11px square with r1.5, close an ×. Code: glyphs at rest are the secondary colour with stroke 1.25. Hover fills the button with `rgba(255,255,255,.10)` dark or `rgba(17,24,33,.08)` light, and the glyph turns the text colour. Close on hover is `#C42B1C` with a white glyph. Pressed looks the same as hover.
- **Linux, or no blur available:** a solid sidebar (`rgba(255,255,255,.025)` over the ground, or `#EAEFF4` light).
- **Sidebar blur** (how the design shows the system blur): macOS blur 60 saturate 1.7, Windows blur 90 saturate 1.3, under the tint.
- **Top bar and the Up next panel header:** the panel's header row lines up with the page's back/forward row. Same top inset, with the row's centre on the same line.
  - On Windows the whole top bar moves below the caption strip. The top bar is 92 px tall (28 px more than macOS's 64): the back/forward row and the panel header both centre at y=60, with the header's top at 40 (8 px below the caption buttons) and the back/forward buttons at 42–78. The header's top is at least 8 px below the caption buttons' bottom edge. The strip above the bar stays draggable, with the page background.
  - macOS keeps the top bar at 0, so both centre at y=32 and the header's top is 12.
  - The rows below the header move down by the same amount. Web has no caption buttons, so its top bar stays as it is.
- **Touch screens (Windows):** press-and-hold, Windows' own right-click gesture, opens the same anchored menu at the finger, like right-click.
- **System artwork** (Windows SMTC thumbnail, macOS Now Playing): a release with no cover uses the flat iOS image, a #2A3039 → #1A1F26 vertical gradient with the note at 36% of the width in #9AA3AE.

### Mini player

- A 320×440 window. It has no Play on control.
- The window background is a cover-hue wash over the full 440px (stops at 0, 45%, 70%, 100%).
- Art 320×320 at the top, square corners. A 72px scrim over its top: `rgba(8,10,14,.45)` to transparent. The traffic lights sit at 20/20 over the art.
- Expand button ("Back to the full window"): a 32px circle at right 12, top 10, `rgba(10,12,16,.32)` with blur 16, 16px glyph in `#F4F6F8`, in both themes.
- Panel below the art: padding 12 16 0, tint `rgba(15,19,24,.14)` dark, `rgba(236,241,246,.35)` light.
- Title row, gap 8: title 15/20 600 with "…", artist 13/18 in the wash secondary, then a 32px heart in the text colour. The artist line always stays the artist, also while another device plays.
- Seek bar 4px, r2, 10 above, the Slider track with the Accent fill. No times.
- Controls 8 below, spread across the width: shuffle and repeat (36px, wash secondary), previous and next (36px), and the 40px accent play/pause.

### Downloads

Downloads exist only when the desktop app talks to a server on **another machine**. A server on this machine (localhost, 127.0.0.1/::1, or any of this machine's own addresses), hosted by the app or running as a separate process, gets no Downloads, since the files are on this disk. Then there's no Downloads row, no Download item and no offline mode. Web has no Downloads.

- **Sidebar:** a "Downloads" row after Playlists, with a download glyph. While anything downloads, a 16px progress ring in the secondary colour sits at the row's right edge.
- **Album and playlist pages:** a 40px download circle sits after Shuffle, before ♡ and ···. It is glass (the Pill fill with the glass pill edge). Glyphs are 20px.
  - Idle: a ↓ glyph.
  - Downloading: a 24px accent progress ring around a 5×5 stop square (r1), in the accent text colour. Clicking it stops the download and keeps the tracks already done.
  - Downloaded: a ✓ glyph. ··· holds "Remove download".
- **Track rows:** a downloaded track shows a 16px ↓ before its duration, in the fixed secondary grey `#9AA3AE`, stroke 1.75. The track downloading now shows a 16px ring there.
- **Quality dialog:** the dialog at 440px, top 230. Its title is "Download <name>", with "N tracks · X GB free on this Mac" below it (15/22 secondary, 8 under the title, 20 above the options).
  - Two options: "Original quality", showing the format ("FLAC • 24-bit / 44.1kHz", or "FLAC • Mixed"), and "AAC 320 kbps" / "Converts lossless tracks". Each shows its size on the right.
  - Options are 68 tall, gap 12, padding 0 16, r12, fill `rgba(255,255,255,.06)` dark / white light, with an inset 1px hairline when not selected. The selected option has a 2px ring, the accent text colour in dark and the accent fill in light. Name 17/22 600, format line 13/18 secondary, size 15px secondary tabular.
  - The buttons are Cancel and Download.
  - An already-lossy item offers Original quality only.
  - The dialog appears only when New downloads is "Ask".
- **Downloads page:** a 640px column. The h1 has 24 below. Cards use the Settings card style, 32 apart, with 17/22 600 section headers and 12 below them.
  - **Storage card:** "4.2 GB on this Mac" with a bar and a legend: Coral, Other, Free.
    - Padding 16. "4.2 GB" is 28/34 700, then "on this Mac" 15px secondary on the same baseline, gap 8.
    - The bar is 8 tall, r4, 12 above and 10 below. Coral is the Accent fill. Other is `rgba(255,255,255,.32)` dark, `rgba(17,24,33,.28)` (#47111821) light. Free is `rgba(255,255,255,.13)` dark, `rgba(17,24,33,.07)` (#12111821) light. The legend labels carry the meaning, so the faint Free swatch is fine.
    - Legend: 13px secondary, gap 20. Each label has an 8px dot, 6 before the text.
  - **Downloading:** the current item shows a ring with a stop square, "5 of 8 downloaded · 4.2 MB/s", time left and a 4px bar. Waiting items show "Waiting · 188 MB" and an ×.
    - Current item: padding 12 8 14 16, 44px art (r6), gap 14, title 15/20, artist 13/18 secondary, a 36px stop button holding a 28px ring. The status line is 13px secondary, with "40 s left" at the right, margin 10 8 6 0. The bar is 4 tall, r2, track `rgba(255,255,255,.13)`, fill the Accent fill.
    - Waiting rows: 64 tall, padding 0 8 0 16. The × is a 32px button with a 16px secondary glyph.
    - Separators between items start 74 from the left (past the art).
  - **On this Mac:** 64px rows showing kind and count, with the size on the right.
    - Rows: gap 14, 44px art r6. Artists get a 44px round person tile in the Tile fill. Playlists get a 44px mosaic of 22px quarters. The second line reads "Kind · N tracks", plus " · 320 kbps" for converted items, 13px secondary. The size is 15px secondary.
    - Hover: the Row hover fill and a 32px trash button with an 18px glyph in the error colour. It is hidden at rest.
  - **Settings card:** "New downloads" opens a menu: Ask, Original quality or AAC 320 kbps. "Location" shows the folder path and "Change" (with no ellipsis), which opens the system folder picker.
    - New downloads: a 52px row, the value 15px secondary, then a 14px ⌄. Location: a 56px row, padding 0 10 0 16, the label, then the path in 15px secondary (right-aligned, middle-truncated), then Use default when it shows, then Change. Separators in this card start 16 from the left.
    - Change is a small glass pill.
    - When the folder isn't the default (~/Music/Coral), a quiet text button **Use default** sits before Change. It moves the files back, as Change does. It is 13/600 secondary text.
    - **Folder unavailable** (drive unplugged, no permission): downloading pauses. At the top of Downloading, a notice with an alert icon: "Downloads paused. Coral can’t save to <path>. Connect the drive or choose another folder." (path middle-truncated to one line). Location has no line under it in this state, so the message appears once. Items read "Paused · 5 of 8 downloaded" and "Paused · 188 MB". The notice and the Paused states clear by themselves when the folder returns.
      - The notice is a card in the Pill fill, r12, a 16px alert icon in the error colour, and 13/18 text in the text colour. The paused item's ring shows a small dot in its middle in place of the stop square.
    - **Change to a folder Coral can't write:** the folder stays as it was, with no dialog. The line under Location reads "Coral can’t write to “<folder name>”. Choose another folder." until the next Change. It is 13px in the error colour, inside the card under Location.
    - The footnote reads "Ask shows the quality choice each time. Downloads keep playing when Coral can’t reach the server." It is 13/18 secondary under the card, padding 0 16, 28 below.
  - **Last:** "Remove all downloads", a 52px card, centred 15/600 in the error colour. It opens the dialog "Remove all downloads?" with the body "This removes <size> of music from this Mac. You can download it again later." and Cancel and a destructive "Remove all".

### Offline on desktop

With a server on another machine, when the server can't be reached.
- **Offline pill:** on every page, first in the top bar's right group, with no text beside it. 32 tall, padding 0 12, full radius, gap 6 (code: 8), the Pill fill with the glass pill edge, a 16px cloud-slash glyph and "Offline" 13/600 in the text colour. It replaces the server-unreachable card.
  - Clicking it opens an anchored popover reading "Coral can’t reach <server>. Downloaded music plays; the rest comes back when it reconnects.", with a Try again button. The pill's accessibility label carries the same text.
  - Code: the popover is the menu surface (r12, .5px menu edge, menu shadow), 300 wide, padding 16, 8 under the pill with its right edge on the pill's. It holds the text in 13/20, then Try again 16 below. Try again is the 40px dialog button in the Pill fill and reads "Trying…" while it retries.
- **Every list and page shows the whole collection:** the sidebar playlists, Artists, Albums, Playlists, Search, and album and artist pages. Items with no local files are greyed (opacity .4), don't play, and still open. Partly downloaded items look normal.
- On an album page, missing tracks are greyed, and downloaded tracks keep their ↓. The details line reads "<year> · N of M tracks downloaded". A playlist page reads "Playlist · N of M tracks downloaded".
- With nothing downloaded on the page, Play and Shuffle are disabled at .4. Play then takes the Pill fill in place of the accent.
- More like this and Sonically similar hide, since they need the server. The download circle and server-only actions dim to .4.
- Search shows no extra text. "Only downloaded music plays" lives only in the Offline pill's popover and accessibility label.
- If a page's data was never cached, show the page error with Downloads and Try again.
- Everything restores in place on reconnect.
- **Playlists page:** Favourites, Recently played and Tracks stay listed. Recently played and Tracks grey out when none of their tracks is downloaded. The "New playlist" button and row are greyed (.4) and stay visible.
- **Clicking a greyed item** shows a two-line toast (the banner layout) with a cloud-slash glyph:
  - a track: "<title> isn’t downloaded" / "It’ll play when you’re back online.";
  - an album, playlist or artist with nothing local: "Nothing here is downloaded" / "It’ll play when you’re back online.";
  - New playlist: "You’re offline" / "You can make playlists when you’re back online.";
  - the download circle and the Download menu item: "You’re offline" / "You can download music when you’re back online.";
  - Start radio: "You’re offline" / "You can start a radio when you’re back online.";
  - "Don’t recommend this track", the Hidden from recommendations row and the "Recommend again" pills: "You’re offline" / "You can change recommendations when you’re back online."
- Start radio and the recommendation controls stay in place, greyed to .4.

### Downloaded only

Remote-server mode only.
- **Artists, Albums and Playlists:** the sort menu gets a separator, then a "Downloaded only" checkbox row in the same ✓ column. While it's on, the sort button is filled (text-colour circle with a ground-colour glyph), and its label reads "Sort and filter, Downloaded only on".
- **Search:** an icon toggle (the ↓ glyph, 36px circle, filled while on) after the scope pills.
- **Behaviour:** the setting is per screen, remembered, and works online too. By default everything is listed, with missing items greyed while offline. Home and album pages are never filtered.
- **Empty states:** a title and one pill button.
  - Search, nothing downloaded matches: "Nothing downloaded matches “<term>”" with a "Show everything" pill that turns the filter off.
  - Albums, Artists or Playlists with nothing downloaded: "Nothing downloaded yet" with a "Show all <albums|artists|playlists>" pill that turns the filter off.

### This computer can't play audio

When the audio engine (libmpv) doesn't load (the DLL is missing, broken or the wrong architecture), the app still opens, so the user can browse and play on other devices.
- **Hub:** register with `canPlay: false`. Other devices then leave this computer out of their Play on menus.
- **Play here:** Play, Shuffle, a track double-click or Play next/Play later with nothing playing elsewhere start nothing. No queue loads and the player bar stays as it is. The banner shows:
  - "This computer can’t play audio" / "Coral can’t find libmpv. Reinstall Coral to fix it." For LoadFailed: "Coral can’t load libmpv. …". For StartFailed: "Coral can’t start libmpv. …".
  - On Linux: "Coral can’t find libmpv. Install it with your package manager." When it loads but fails on Linux: "Coral can’t load libmpv. Install it with your package manager." ("Update it" for the older-version reason).
  - When another device is online, it has a 32px "Play on…" pill that opens the Play on menu. With no other device online, there's no pill.
  - It shows again on each attempt and goes away like the other banners.
- **Where "Play on…" opens:** the device menu (280px) anchors to the pill, right-aligned with it, with its bottom 8px above the banner. The banner stays while the menu is open. This works whether or not the player bar is showing. The player bar stays hidden until something plays.
- **Picking a device there** plays what the user tried to play (the album, playlist or tracks, from the track they picked) on that device. The menu and banner then close, and the player bar appears in remote mode.
- **While another device plays,** the controls drive that device as usual.
- **Play on menu:** "This computer" stays first, disabled at .4 with "Can’t play" (13px secondary) at the row's right end, so the user can see why. The other online devices work as usual. Picking one plays there (`Transfer` with `play: true`).
- There is no sticky banner and no Settings line. It shows only when the user tries to play here.

### libmpv dialog

- **When and where:** every launch where libmpv fails. The dialog (440px, r16) on the scrim over Home, after the main window appears. The dialog top is 250. No player bar shows behind it. Afterwards the can't-play banner applies.
- **Error look:** a 32px warning glyph in the error colour above the title, 12 above it. The title is in the text colour, with 16 below.
- **Body:** 15/21 secondary text, then a hairline detail box, then "Reinstall Coral to fix it."
  - The detail box: 12 above, padding 10 12, r8, the Card fill with a hairline edge, 13/18 secondary, the first line 600 in the text colour, wrapping anywhere, no monospace. The last line has 12 above.
  - On Linux, where libmpv comes from the distribution, the last line is "Install libmpv with your package manager, then reopen Coral." (NotFound and LoadFailed) or "Update libmpv with your package manager, then reopen Coral." (the older-version reason). No distro-specific command, since package names differ (libmpv2, mpv-libs, mpv). StartFailed keeps "Reinstall Coral to fix it." everywhere.
- **Copy by the engine's `Kind`:**
  - **NotFound:** title "Coral can’t find libmpv". Body: "libmpv is the library Coral plays audio with. Without it, music can’t play on this computer, but you can still browse and play on your other devices." Box: "Looked for libmpv-2.dll in" / "<Coral’s folder> and the system’s library path". The file name follows the platform.
  - **LoadFailed:** title "Coral can’t load libmpv". Body: "libmpv is the library Coral plays audio with. It’s installed but didn’t load, so music can’t play on this computer. You can still browse and play on your other devices." Box: the path, then a plain reason ("It was built for a different processor." / "It’s missing a library it needs." / "The system blocked it."). The raw loader text goes to the log only. An unrecognised error shows the path alone. A missing symbol (an older libmpv) gives the reason "It’s an older version Coral can’t use."
  - **StartFailed:** title "Coral can’t start libmpv". Body: "libmpv is the library Coral plays audio with. It loaded but didn’t start, so music can’t play on this computer. You can still browse and play on your other devices." Box: "libmpv said" / the mpv error string. With no error string, the box is the single line "It couldn’t create a player."
- **Buttons:** "Show log" (glass) opens the log folder with coral-desktop.log selected, and the dialog stays open. "Continue" (accent) closes it. Enter and Esc close it, and focus starts on Continue.
