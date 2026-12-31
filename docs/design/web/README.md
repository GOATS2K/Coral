# Coral big-screen design: web and Avalonia desktop

**Coral has one look, and each app fits its platform.** Colour, materials, type, tone and the look of each component come from iOS. Density, control sizes, menus, hover, focus, keyboard, pointer, dialogs and windows come from the platform.

These rules and the code are the design of Coral.Web and Coral.Desktop. Read them before you change any UI. There are no pictures: every size, colour and state is written here. The web code (`src/clients/Coral.Web/src/index.css`) and the desktop code (`src/clients/Coral.Desktop/App.axaml` and `Views/Styles.axaml`) use these values. Where the desktop uses another value, the line says "Desktop:".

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
- No file specs in the UI, except the File list in Track details and the format in Download quality. No monospace fonts.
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
| Sidebar | 240px, and 200 to 420 or the 76px rail when its edge is dragged (see Bar widths). Logo (34px) + "Coral" 22/700. Search field 36px, r8. Nav rows Home / Artists / Mixes / Albums / Tracks / Playlists: 40px, r8, 22px icon + 15/600 label. The active row has a pill background and coral text. Below a hairline: Favourites, Recently played, then playlists with 32px 2×2 mosaics, rows 44px. Bottom: account initial circle, username, Settings gear. |
| Top bar | 64px over the content: back/forward circles 36px, and page actions (sort, New playlist) on the right. Transparent at rest. Frosted with a hairline once content scrolls under it. |
| Player bar | 88px, full window width, frosted glass with a top hairline. Left (300px): art, title, artist, ···. Centre (520px): controls and the seek bar. Right (300px): Play on, Up next, volume, expand. |
| Up next panel | 360px on the right, and 300 to 560 when its edge is dragged. Opened by the Up next toggle. Content reflows to 4 cards per row at 360. |
| Page header | Album, playlist, artist and Queue: the cover wash behind the top of the page, with the blurred upside-down cover as an overlay. |
| Track rows | 52px rows. |
| Card rows | 6 columns at desktop width. |

### Breakpoints

- **Desktop (≥1024):** the layout above. The sidebar has an edge to drag, and from 1100 Up next has one too.
- **Tablet (768–1023):** A 76px icon rail with the same items replaces the sidebar, and the player bar drops volume: it moves to the Play on menu. The Search page shows its own search field.
- **Narrow (<768):** the iOS layout: a floating glass tab bar plus a search circle, and a 56px mini player pill with a 2px progress line.

### Page frame

- The sidebar is 240 wide until it is dragged, and runs from the top to the player bar. The content column fills the rest (1200 at 1440 wide). The player bar spans the full width under both.
- Before the first play there is no player bar, and the sidebar runs the full window height.

### Bar widths (web and desktop, 1024 and wider)

| | Least | Most | Normal | Pulled in further |
|---|---|---|---|---|
| Sidebar | 200 | 420 | 240 | under 138 it snaps to the 76px rail |
| Up next | 300 | 560 | 360 | stays at 300 |

- **Edges:** the sidebar's right edge and Up next's left edge can be dragged. The area is 9px wide with the column-resize cursor. A 2px line in the accent text colour shows at half opacity after 150 ms of hover, and in full while dragged or with keyboard focus. It fades over 120 ms. The same in both apps.
- A double-click puts the normal width back. Left and Right move a focused edge by 16. From 200 the next step in is the rail.
- The names for screen readers are "Width of the sidebar" and "Width of Up next".
- The web keeps the widths per browser, the desktop in its preferences. A broken value gives the normal width, and one outside the limits the nearest allowed.
- **The content keeps at least 420.** When both bars don't fit, Up next gives way first, down to 300, then the sidebar. In a window of 1100 with both at their widest: sidebar 380, content 420, Up next 300. The chosen widths stay saved and come back when there is room. A drag stops at the room there is and saves only the bar that is dragged. While the sidebar is dragged, Up next holds the width it shows, and takes its chosen width again when the mouse is let go. Only a sidebar pulled out of the rail can make it give way.
- From 1024 to 1099 Up next is 360 with no edge. Under 1024 there are no edges, and the tablet and narrow layouts are as described below.
- **With the rail in a wide window:** the Search page shows its own field, as at tablet width. The player bar and the page headers keep their wide form.
- **While dragging** only the widths change, once per frame. The web leaves out blur, hover buttons and cards outside the window. The desktop has tiles only for the cards near the window.

### Content

- Content padding is 0 32 (the gutter). The top bar inside it has padding 0 32 0 24 and gap 8.
- The page starts at y 64, under the top bar. Headers sit 8 below the top bar.
- Sections are 48 apart, on every page.
- Every library page has an h1 34/700. Page actions (sort, grid/list switch) are top-bar icons.

### Sidebar

- Padding 24 12 16. Background: the Sidebar token, with a 1px hairline on its right edge (`inset -1px 0 0`).
- Brand row: 40 tall, padding 0 8, gap 12, 16 below. Logo 34px. "Coral" is 22/700.
- The brand row, the search field and the account row keep their height in a low window. The list of playlists gives way.
- Search field: 36 tall, padding 0 12, gap 8, r8, the Field fill, an 18px magnifier and "Search" 15px, both secondary. 16 below. Focus draws an inset 1.5px ring in the brand colour.
- Nav rows: gap 2 between rows, 40 tall, padding 0 12, gap 12, r8, 15/600. Icons 22px, stroke 1.75 (the active icon 1.9).
- **Tracks row:** between Albums and Playlists, with the note glyph (the Playlists page's Tracks tile glyph). It opens the Tracks page and lights while it is open. The narrow tab bar has no Tracks item.
- **Mixes row:** under Artists, with the waveform glyph. It opens the Mixes page. The narrow tab bar has no Mixes item, so on phones the Playlists page has a Mixes tile beside its Tracks tile.
- Active nav row: the Tile fill (`.08` dark, `rgba(17,24,33,.07)` light) with brand text (`#FF8A7F` dark, `#7C403C` light). Hover is the Row hover fill.
- **One row lights at a time: the most specific one.** On a playlist page, the playlist's own pinned row lights, as Favourites and Recently played do. Playlists lights only on the Playlists list. An album or artist page reached from a playlist lights Albums or Artists. A lit pinned row has the Tile fill, and its name keeps the text colour.
- While Settings or one of its pages is open, the gear gets the active nav look (pill background, coral glyph).
- Separator: 1px hairline, margin 16 12.
- Pinned rows: gap 2, 44 tall, padding 0 12, gap 12, r8, 13px name. The list scrolls when it is long.
  - Favourites: a 32px tile, r4, `#FF6B5E` (light `#7C403C`), white 16px heart.
  - Recently played: a 32px tile in the Tile fill with an 18px clock in the text colour.
  - Playlists: 32px 2×2 mosaics (16px quarters), r4, with the art inner edge.
  - With no music on the server, the sidebar has no playlists.
- Account row: 44 tall, padding 0 4 0 8, gap 12, 8 above. Initial circle 28px, 13/700, then the username 13/600, then the 36px Settings gear (20px glyph, secondary) at the right end.
- **Account initial:** `#10141A` text on the `#FF6B5E` circle in dark (6.7:1). White on it reaches only 2.8:1. Light mode has white on `#7C403C`.
- **Update notice:** one sign in one place, in both apps. While there is an update, a 12px bubble in the brand text colour sits on the user's initial circle (sidebar, rail, and Home's on phones), 4 past its top right corner. It has a 10px up arrow in the circle's text colour, and a 2px gap cut out of the circle around it. Nothing pops up.
  - It shows for a newer server release, to admins only: they can install it. On desktop it also shows for the app's own update, to everyone, from when it is found until it is installed. With the built-in server only the app's update counts.
  - Tooltip: "Update available", above the circle, left edges aligned, 8 clear. In the rail it is beside the item, as the rail's others, and reads "Settings" with no update.
  - A click opens Settings scrolled to About, which names the server's update. On desktop Updates is under it. The gear opens Settings at its top. With no update the sidebar's circle is a picture, and the rail's and the phone's open Settings at its top.
  - Accessible name: "Update available" in the sidebar. In the rail and on phones "Settings, update available", or "Settings" with no update.
  - The apps ask the server after sign-in, every hour, and when it answers again after it was away.

### Top bar

- 64 tall. Back and forward are 36px circles in the pill fill with 18px chevrons. Forward is dimmed when there is nothing to go forward to. A browser that can't tell never dims it.
- Page actions sit at the right, gap 8: icon buttons are 36px circles in the pill fill with the glyph in the text colour (phones: no circle). "New playlist" is a 36px glass pill, padding 0 16 0 12, 13px label, with a + glyph.
- When content scrolls under it, it takes the Glass fill and blur and a 1px hairline at its bottom.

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

- The rail is 76 wide (88 in the desktop app on macOS, see "Tablet window"): padding 16 8, the Sidebar fill and hairline. Logo 36px with 4 above and 16 below.
- **Rail items:** everything in the sidebar, in its order, with its icons and the same item lit. Search, Home, Artists, Mixes, Albums, Tracks, Playlists, and Downloads where the sidebar has it: 60×48, r12, gap 2, the icon over a 10/600 label with 2 between. The active item uses the active nav colours. Desktop: while anything downloads, the 16px ring sits at the top right of Downloads.
- **Rail playlists:** a hairline (margin 8 12), then Favourites, Recently played and the playlists: the sidebar's 32px pictures in 60×44, r12, gap 2. A lit one has the Tile fill. They scroll. The items above them stay.
- **Names:** an item with no label shows its name in a tooltip, 8 right of the rail, after 500 ms. On the web also with keyboard focus.
- **Low rail** (the window's height less the player bar): under 660 the items are 40 tall with no labels. Under 560 the items and the playlists scroll as one. The logo and the initial circle stay.
- **Initial circle:** 28px at the bottom of the rail, in the colours of the sidebar's, in a 60×44 item, 8 above. It opens Settings, and its item has the Tile fill while Settings or one of its pages is open.
- Content: padding 0 32, as on desktop. The top bar has padding 0 32 0 24.
- Album header: 180px cover, gap 24, title 34/41, buttons level with the cover's bottom edge, 32 below the header.
- Player bar: left group 240, centre 360, right group 240 with Up next and expand only, so Play stays in the window's centre.
- The Up next panel overlays the content at this width.

### Narrow (390 wide)

- Title bar 52 tall: the page name 17/600 centred, and the 32px initial circle (15/700) 16 from the right.
- Content starts at y 64. Sections are 32 apart, padding 0 16, header 12 above the cards. See all is in the text colour.
- Card rows scroll sideways: 150px cards, gap 12, r8 art.
- Tab bar: 274×62 at left 16, bottom 18, r31, padding 0 4. Items fill the width, 54 tall, r27, the icon over a 10/600 label, gap 1. The active item is the Pill fill with brand text.
- Search circle: 62px at right 16, bottom 18.
- Floating glass (tab bar, search circle, mini player): `rgba(28,33,40,.42)` blur 14 saturate 1.8, edge `inset 0 1px 0 rgba(255,255,255,.28), inset 0 0 0 1px rgba(255,255,255,.12)` and the level 2 shadow. Light: `rgba(236,241,246,.55)` with `inset 0 1px 0 rgba(255,255,255,.6), inset 0 0 0 1px rgba(17,24,33,.08)`.
- Mini player: left and right 16, 88 above the bottom, 56 tall, r28, gap 10. A 2px progress line in the Accent fill along its top edge. Title 15/600 and artist 13 secondary, then 40px Pause and Next buttons.
  - The art matches iOS: 34px, radius 8, with 14px from the pill's left end, 10px between art and text, and 10px on the right.
  - The artist line always stays the artist, also while another device plays. The device shows in Now playing's Play on pill.
- The full-window Now playing exists only at narrow widths, with the big cover and its own iOS-style ··· menu. A big-screen version needs a design first.

## Type

- Inter only, weights 400/600/700. Bold only at 20px and up, except short labels. Tabular figures for times and counts.
- **Sizes:** 12, 13, 15, 17, 22, 28, 34, 48, plus 10 for tablet rail labels, matching iOS. 14 becomes 13 (sidebar playlist names, avatar initials, small pills), 20 becomes 22, 37 becomes 34.

| Role | Size / line height, weight | Extra |
|---|---|---|
| Page title (h1) | 34/41, 700 | letter spacing −.02em, 24 below |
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
| Menu and tooltip glass | `rgba(30,35,43,.88)` blur 30 saturate 1.6, inset .5px `rgba(255,255,255,.12)` | `rgba(246,248,250,.92)`, inset .5px `rgba(17,24,33,.10)` |
| Dialog | `#1B2027`, inset .5px `rgba(255,255,255,.12)` | `#F1F4F7`, inset .5px `rgba(17,24,33,.10)` |
| Scrim | `rgba(0,0,0,.55)` | `rgba(17,24,33,.28)` |
| Error | `#FF8A80` | `#A3352E` |
| Selected segment | `#EEF2F6` fill, `#0F1318` text | `#111821` fill, `#E3E9EF` text |
| Round buttons over art | `rgba(10,12,16,.32)` blur 16, glyph `#F4F6F8` (`.55` where 3:1 must hold over white covers) | the same |
| Skeleton bars | `rgba(255,255,255,.06)` | `rgba(17,24,33,.07)` |

- The web keeps these as CSS variables in `index.css` (`--ground`, `--pill`, `--pill-edge`, `--tile`, `--field`, `--row-hover`, `--track`, `--edge`, `--sidebar`, `--chip-on`). The desktop keeps them as brushes in `App.axaml` (`Ground`, `Pill`, `PillEdge`, `Tile`, `SearchField`, `RowHover`, `SliderTrack`, `MenuEdge`, `SidebarSolid`, and the rest).
- **Desktop:** menus, tooltips, toasts and banners are solid, since Avalonia popups can't blur what's behind them: `#1E232B` dark, `#F6F8FA` light, with the menu edge.
- **Disabled:** everything greyed or disabled uses opacity .4, on web and desktop: buttons, pills, rows, cards and icons.

### Accent

- **Hue** comes from the cover: pick by area × colourfulness, ignoring near-black and near-white. With no colourful area, fall back to coral (hue 5). A release without a cover uses coral too, the same as when nothing is playing.
- **Light accent L** starts at 36% and drops in 0.5% steps until it reaches 4.5:1 against the light Wash top `hsl(h 32% 84%)`. That leaves 36% for reds, blues and purples, and goes down to about 30% for yellows and greens (hues roughly 30–195). White on the fill then passes for every hue too.
- **Playing row text, light:** the playing track's title and bars start at hsl(h 35% 36%) and drop in 0.25% lightness steps until relative luminance is at most 0.11. Yellow, green and cyan covers then clear 5:1 on the light surfaces. Reds and blues stay as they are.
- Accent pills (Save) always take the cover accent. They never use a fixed coral.

### Washes

- **Dark wash stops** at 0 / 45% / 70% / 100% of the wash height: `hsl(h 40% L)`, with L capped so luminance stays ≤ .075 / .055 / .032 before the ground.
- **Light wash:** `hsl(h 32% 84%)` to `hsl(h 22% 88%)` at 55%, then the ground.
- **Artist page wash:** the newest release's colour, with no blurred cover behind it. Dark is an even gradient: the top colour at 0, mixed into the ground at 78% (22% down), 48% (46%), 20% (72%), then the ground. Light keeps the light wash.
- **Wash heights:** Home 520px, album and playlist 640px, artist 600px (at least 62% of the window on the web), Queue 600px, sign-in and setup 630px. The wash starts at the sidebar's right edge and spans the content width. The Up next panel has its own wash over its full height.
- **Coral wash** (sign-in, setup, no music, empty playlist): hue 5. Dark `hsl(5 40% 34%)` at 0, `hsl(3 36% 29.5%)` at 283, `hsl(359 30% 19%)` at 441, the ground at 630 (640 on the empty playlist). Light `hsl(5 32% 84%)` to `hsl(5 22% 88%)` at 346, the ground at 630.

### Cover glow

- Album, playlist and Queue headers (desktop: album only, see "Not on desktop yet"): the cover image, 1200 wide and 480 tall (450 on Queue), from 160px down (150 on Queue), turned 180°, `blur(60px) saturate(1.8)`, blend mode overlay, opacity .5 in both themes.
- The image reaches 180px past the glow on every side, so the blur has no see-through edge.
- **Mask:** the mask rules apply wherever the glow is drawn.
  - Light: 0 at the glow's top, full by 60% of the header's height, and 0 at the header bottom (the Play / Shuffle row). The track list and everything below it sit on the plain light wash.
  - Dark: it fades in over the top 25%, holds to 30%, then fades to 0 at the bottom.
  - No visible one-row step bigger than 2 levels.
- Desktop blur matches the web's blur(60px). Avalonia's σ = 0.289·r + 0.5, so set the radius to match.

### Dot grid

- 20px, .5px dots `#46505c`/`#3a434e` at 30% (light: `#B9C3CD`/`#C6CED7`, also at 30%). The two dot colours alternate, offset by 10px. It covers the whole content area, over the wash. Sign-in and setup draw it at 35%.

### Secondary text on washes

- Album, playlist and artist pages, Home's wash, the Up next and Now playing panels, and the sign-in and setup screens (whose wash uses Coral's own hue) take the cover's hue for secondary text. Pages without a wash keep the grey.
- The hue comes from every third pixel of the medium cover, on web and desktop: another size, or a copy scaled by the app, can give another colour.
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
- `--shadow-1` to `--shadow-4` in `index.css` hold these values.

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

- **Focus:** a 2px ring, offset 2. Web code draws it in the accent (`outline: 2px solid var(--accent)`). Desktop: the ring sits on the control's edge, in the text colour (Avalonia has no outline offset).
- **Card focus:** a 2px ring around the artwork only, offset 2, radius 10 (the art's 8 plus the offset). It's the same whether the card is focused or its menu was opened from the keyboard. Never a square border around art and text, and never shown for the pointer.
- Rows, cards, artist cells and the player bar's track open their menu with the Menu key or Shift+F10.

### Cards

- The grid is auto-fill with a 150px minimum, cards 24 apart and rows 32 apart. At 1440 that gives 6 columns of 169px.
- With the Up next panel open (840 content) the grid has 4 columns of 176px.
- Tablet (758 content) shows 4 columns of 165px.
- Art is square, r8, with the art inner edge as a .5px inset outline.
- Title 15/20 600, 12 below the art, one line with "…". Subtitle 13/18, one line, secondary (the wash secondary on washed pages). Several artists read "A & B" and "A, B & C", in every line that names them.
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
- Cover 232px, r8, the art inner edge, the level 1 shadow.
- **Text column:** a column the cover's height. The title (48/56, 700, −.025em), the artist (17/24, 600, text colour) and the details line (13/18, wash secondary, tabular, gap 4) sit at the top of the column. The title's cap height lines up with the cover's top edge (margin-top −6 px; −8 on desktop, where the line box sits lower). Titles wrap to at most two lines, then end in "…".
- **Buttons** sit at the bottom, level with the cover's bottom edge (justify-content: space-between). Button row gap 12. Pills are 40 tall, padding 0 20 0 16, gap 8, full radius, 15/600, 18px glyph.
  - Play / Pause: the Accent fill with on-accent text and the accent glow. The album or playlist page the queue was started from shows Pause on it while playing.
  - Shuffle and Clear: the Pill fill with the glass pill edge. Clear has padding 0 24 and no glyph.
  - ♡ and ··· circles: 40px, the Pill fill with the glass pill edge.
- Page headers (album, playlist, artist) keep their round ··· button on every layout.
- **Artist header:** a 232px person tile, r8, the Pill fill, the glyph in the secondary colour. No artist line, no details line. The title and the button row sit at the bottom of the header row: a text column with gap 2, then the button row 24 below the title.
- **Queue header:** a 232px 2×2 mosaic of 116px quarters, the title "Queue", the details "15 tracks · 1 h 12 min", then Pause, Shuffle and Clear.

### Track rows

- Lists have −12 side margins so row text lines up with the page edge. 48 below the list when another section follows.
- Row: 52 tall, padding 0 12, gap 16, r8.
- Number column 40 wide (four digits fit), centred, 15px in the secondary colour. A track number above 9999 counts as none.
- Title 15/20 400 in the text colour, one line with "…". A second line, when the row has one, is 13/18 secondary.
- Duration 13, tabular, secondary, at the right end. At 768 and up its column is at least 50 wide, right aligned (not in the Up next panel): "1:04:28" fits, so the key and BPM stay in line on every row.
- Rows with art (playlist, search, Queue, artist, Up next): a 40px cover, r4, with the art inner edge, in place of the number.
- **Click:** one click or tap anywhere on a row plays it, in every list. The second click of a double-click does nothing. The ···, links, a tracklist’s start time and the Queue’s handle keep their own action.
- **Hover:** the Row hover fill. The number becomes a ▶ glyph in the text colour.
- **Playing:** the title and the bars use the accent text colour (light: see "Playing row text, light"). The bars are three 3px bars, r1, gap 2, in a 14px box, at 55%, 100% and 70% height. On desktop the bars move, as on iOS. On a row with art, the bars sit on the cover over a `rgba(0,0,0,.45)` layer, in white.
- **Greyed** (offline, not downloaded) and **disabled:** the whole row at .4.
- **No ··· on mouse layouts** (web ≥768px, all desktop). That covers album, playlist, artist, search, favourites, recently played, Queue, the playing row, and Up next. Right-click opens the row's menu, anchored at the pointer. Rows keep no space for a button, so the duration sits at the row's right edge.
  - On a focused row, the Menu key or Shift+F10 opens the same menu, anchored at the row. The row's accessible description mentions it ("Actions: Shift+F10").
  - Narrow (<768) web keeps a 32px ··· on rows, since touch has no right-click. A long press and right-click open the menu there too. Every way in opens the same narrow menu, anchored at the ···, the finger or the pointer. It is an anchored menu, never a docked sheet.
  - On touch, a tap outside an open menu only closes it.
- **Album track order:** by disc number, then track number. A track with no track number falls back to its track index. The order comes from the API's `sortIndex`. Queues built from an album use the same order.
- **Disc headers:** only when the album's tracks have more than one distinct `discNumber`. A one-disc album has no header. Playlists never show disc headers.
  - Text: "Disc 1", "Disc 2". The API has no disc titles, so there are none.
  - Style: 13/18, 600, secondary colour (the cover-hue secondary on the album wash), left edge aligned with the track numbers (row padding 12 at every width). A 32 px tall heading (`h3`, so screen readers can jump between discs).
  - Spacing: 8 above the first disc's header, 24 above each later one. The rows follow directly.
  - discNumber 0 or missing counts as disc 1, as the server's sort does, so a 0/1 album never shows "Disc 0".
  - Numbers restart per disc, from each track's own track number. Play order is disc, then track (the server's `sortIndex`).
  - Narrow (<768): the same header, inside the list, scrolling with it. It is never sticky.
- **Two columns:** the artist page's "Your most played" has two columns of rows with art, column gap 48, the album name as the second line.
- **Dragging tracks** (mouse or pen; touch never starts a drag): a track row, or the player bar's title and cover, dragged onto a playlist in the sidebar joins it at the end (on the open playlist's page also in between), with Add to playlist's toast and Undo. A row that is one of the picked ones takes them all, in list order. While a mix plays the player bar gives the mix; a mix's rows give their own track.
  - In the hand: a 44px chip, 12 right of and below the pointer: padding 0 16 0 8, r12, at most 280 wide, a 30px cover (r4), 12, then the title 13/600 with "…", or "4 tracks". Web: the Dialog fill with the menu edge, drawn by the browser. Desktop: the menu surface.
  - Desktop: the chip hides while the pointer is outside the window.
  - The playlist under the pointer: the Tile fill and an inset 2px accent ring. Letting go anywhere else, or Esc, changes nothing.
  - **The open playlist's page** takes them too. In its list the reorder's drop line marks the gap nearest the pointer, and they go in there. Anywhere else on the page (the header, More like this) the line is at the end, and they go there. It scrolls near its top and bottom. It doesn't take its own rows again, and offline it takes nothing.
  - Favourites and Recently played go to .4 during a drag. Letting go on one shows the toast "Tracks can only go to playlists."
  - Offline the playlists go to .4 too and take nothing. Over any of these rows the toast says why: "You’re offline" / "You can change playlists when you’re back online." on desktop, "Can’t reach the server." on the web.
  - A long list scrolls within 40px of its top and bottom.
  - The rail's playlists take them too, with the same ring (r12). The name shows at once, 8 right of the rail and level with the picture's top, clear of the chip.
  - Desktop: rows that change places (playlist rows, Up next and More like this in Now playing) do so in their list. The drag starts once the pointer is over the sidebar or the rail, or outside the window. Other rows start it after 8px. The Queue's handles only change places.
  - These never go to a playlist: a greyed row whose track is gone, a tune the library doesn't have, rows in dialogs.
  - **Into other apps** (desktop, where "Show in Explorer" is offered): the same drag gives the other app the music files, as a copy. The system shows its own drag pointer there. No file left: the toast "Can’t find this file." ("Can’t find these files.") once the pointer leaves the window. A playlist still takes the track.
- **Key and BPM columns** (Settings › Key and BPM; both off by default): at 768 and up, each only when its switch is on, and both on the Tracks page while it filters or sorts by them. They sit between the title and the duration, gap 16, 13/18 secondary, tabular (the wash secondary on a wash).
  - Key: left aligned, 48 wide for Camelot ("8A"), 80 for Traditional ("A minor"). An estimated key reads "≈ 8A". Hover 500 ms shows the title tooltip's look: "Key 8A" or "Estimated key 8A".
  - BPM: "174 BPM", rounded, right aligned, 80 wide. A BPM Coral estimated reads "≈ 174 BPM".
  - No key or no BPM: an empty cell, so the columns stay aligned. No column header.
  - Screen readers hear the shown values in the row's description, before the menu hint: "Key 8A. 174 BPM. Actions: Shift+F10". An estimated BPM reads "Estimated 174 BPM".
  - Every track list has them, except the Up next panel. Narrow (<768) rows leave both out.
  - Mood never shows on rows.
- **Queue rows:** a drag handle glyph in the secondary colour first, then the 40px art, title and artist.
- **Picked rows** (mouse layouts only: web ≥768 and desktop): Ctrl-click (⌘-click on macOS) or Ctrl/⌘+Space adds or removes a row, Shift-click picks the range from the last picked row, Esc clears. A picked row has the Pill fill. Picking never plays. A plain click clears the pick and plays the row. A right-click on a picked row opens the pick's menu: a "4 tracks" header, Play next, Add to queue, Add to playlist ›, then Edit tags (admins). Play next and Add to queue take the first 500 tracks of a bigger pick and say "Added the first 500 tracks.".

### Player bar

- 88 tall, padding 0 16, gap 16, the Glass fill and blur, a 1px hairline on its top edge.
- **Left group** 300 wide, gap 12: 56px art r8, then title 15/20 600 and artist 13/18 secondary, then the 36px ··· button.
  - Desktop: the left group also takes the free space up to the centre group (300 at a 1024 window, about 444 at 1440), and the title wraps to two lines before it ends in "…".
- **Centre group** 520 wide, gap 8: the control row with gap 24, then the seek row.
  - Shuffle and repeat: 36px buttons with 18px glyphs, secondary. Previous and next: 36px with 20px filled glyphs in the text colour.
  - Play/pause: a 40px circle in the Accent fill with an 18px on-accent glyph.
  - Seek row, gap 12: elapsed time right-aligned, the bar, then the remaining time ("-3:03") or the total time (Settings › Now playing). Both times are 36px wide, 44 from ten minutes, 52 from an hour and 60 from ten hours. The bar is 4 tall, r2, the Slider track, with the elapsed part in the Accent fill.
  - The loaded part of the track is a quieter fill (the Accent fill at .50), over the track and under the elapsed part, as tall as the bar and with its ends, with a mix's gaps. It runs over the loaded part that holds the position, on the track's real length, so it can begin in the middle after a jump ahead. A track on this computer, or loaded whole, has a full fill. It grows over 500 ms (linear; reduced motion: no animation). Another track, or a part that begins elsewhere, shows at once. While another device plays there is none. Screen readers don't read it. The desktop mini player does not show it.
    - Web: the full player on phones shows it too. The mini player, the scrolled header on phones and the volume slider do not.
- **Right group** 300 wide, gap 4: Play on, Up next (20px glyph), volume (20px glyph), the 96px volume slider (4 tall, fill in the text colour, 8 to its right), then the expand button (18px glyph). All glyphs secondary. Expand is hidden on web.
- **Up next toggle** when on: the Pill fill with the glyph in the accent text colour (light `hsl(h 35% L)`).
- **Previous:** restarts the track only after it has played 3 s since the change. Ignore a late position report from the track before, so Previous goes back.
- **Links:**
  - The artwork opens the track's album.
  - The title opens where playback started (`context` in the playback state): the album, playlist, artist, Favourites, Tracks, or search (with the query restored). A discography context (from another app) opens the artist page. If that place has no page or is gone (a deleted playlist, recommendations, a radio, `None`), the title opens the album and has no tooltip. When the artist context isn't one of the track's artists, the title still opens that artist, with no tooltip.
  - Each artist name is its own link to that artist, so no chooser is needed. The artist line stays the artist while another device plays.
  - The title and artist names underline on hover, 3px under the text, and the artwork darkens to `brightness(.85)`. Each has a focus ring. Tab order: artwork, title, artists, ···.
- **Title tooltip:** names the place, for example "Playing from Late night rollers". An album, playlist or artist context uses its name. Favourites, Tracks and Search use those words. A discography context uses the artist's name. A radio reads "Playing from <track title> radio". Screen readers get "Playing from …" as the link's description.
  - Look: padding 8 12, r8, 13/18 in the text colour, the Menu glass with its .5px edge and the level 2 shadow. It sits 8 above the title, its left edge on the title's left edge.
- **The ··· menu** ("More options for <title>"): 300px, right-aligned to the ···, anchored above it and kept 8px from the window edge. The ··· is a 36px button with the glyph in the secondary colour. Right-click on the player bar's track opens the same menu. Rows:
  - Add to queue
  - Add to playlist (opens the playlist submenu)
  - Download (desktop only, when the server is on another machine). It downloads the playing track alone, and reads "Remove download" once that track is on this computer.
  - separator
  - Go to album (album name as detail)
  - Make a tracklist (sparkle glyph), or Go to tracklist (waveform glyph) once it has one (long tracks only, as in the track menu)
  - Add to favourites / Remove from favourites
  - Track details
  - "Don’t recommend this track", or "Recommend this track again" on a hidden track. The track plays on.
  - separator
  - an "Artists" header, then each artist with their role as detail: Main, then Featured (the API's Guest), then Remixer.
  - Detail text sits at the row's right end: 13px secondary, 12 from the label, one line with "…". The label never shrinks. The "Artists" header is 13/18 secondary with padding 8 12 2.
  - The menu has no Play next (the track is already playing), no Equalizer, no Start radio and no Find similar tracks (More like this is in the Up next panel).

### Up next panel

A right column on mouse layouts, 360px until its edge is dragged (see Bar widths), opened by the player bar's toggle. The player bar's toggle, ×, and Esc open and close it. At tablet width it overlays the content.
- **Surface:** the ground with a full-height wash (dark stops at 0, 45%, 70%, 100%; light `hsl(h 32% 84%)` to `hsl(h 22% 88%)` at 55%, then the ground). A 1px hairline on its left edge. Padding 16 12 24 (desktop: 12 on top, so the header lines up with the back/forward row; see "Desktop"). It has no cover and no title, artist or heart block, since the player bar shows them.
- **Header row** (40px, top padding 16): "Up next" (22/28, 700), then a **See all** link (15/600, text colour) to the Queue page, then the round × button ("Close Up next"). The panel has no ··· button.
  - The header has padding 0 4 0 12, gap 8, 4 below. See all has 4 on its right. The × is a 36px circle in the Pill fill with the glyph in the text colour.
  - See all stays visible when nothing is queued.
- **Up next:** the next six tracks, autoplay items hidden. Rows are numbered by their position in the queue and listed in queue order. On a Various Artists album each row shows the track's own artist.
  - Rows are the 52px rows with 40px art (r4), the title 15/20 400 and the artist 13/18 in the wash secondary.
  - Rows reorder by dragging the whole row with the pointer, with no handle. It uses the Queue page's drop line and auto-scroll, and only within Up next. Dragging a More like this row into Up next queues it there. More like this rows can't be reordered. On touch, press and hold opens the row menu, so drag starts only with a mouse or pen.
  - Rows use the Queue row menu: Remove from queue, Go to album, and Play next moves the item.
- **More like this** (17/22) with the ∞ autoplay toggle and its tracks. The header has 16 above and 4 below, padding 0 12. The ∞ toggle is 32px.
  - A clicked track plays from More like this and never joins the queue.
  - 10 rows, then the "Show more" link (+10, up to 90). It is the playlist page's Show more.
  - Autoplay (∞) is on by default. On: the accent fill with the on-accent glyph. Off: the pill fill with the text-colour glyph (≥3:1). It is never white on a pale fill. A track with no analysis keeps the toggle enabled and shows the setting as it is.
- **Empty lines** (15/20 secondary, padding 4 12, at the rows' left edge):
  - Nothing queued after the current track: "The queue is empty." With autoplay on and repeat off: "The queue is empty, playing more like {title}.", with the title of the last track in the queue. When the queue has no track, no title. A long title wraps. Now playing and the Queue page show the same line.
  - No analysis for the track: "Similar tracks appear here after Coral analyses this track."
- Contrast, measured on rendered pixels: track titles are 8.2:1 dark and 12:1 light.

### Menus

At narrow widths every menu is the iOS-style menu from the ··· (see "Track rows").
- **Ways in:** a card's or header's ··· and right-click open the same menu. ··· anchors it 4 under the button with its right edge on the button's. Right-click opens it at the pointer. It flips to stay inside the window. Right-click replaces the browser menu only on rows, cards, artist cells and the player bar's track. Everywhere else the browser keeps its own menu. Shift+F10 and the Menu key open it on the focused row.
- **Look:** 248px wide (submenus 232), padding 8, r12. Background `rgba(30,35,43,.88)` dark / `rgba(246,248,250,.92)` light, blur 30 saturate 1.6. Edge: inset .5px `rgba(255,255,255,.12)` dark, `rgba(17,24,33,.10)` light. Shadow: level 2.
- **Items:** 36px, r8, padding 0 12, gap 12, an 18px icon in the secondary colour, and 15px text. Labels stay on one line and end in "…".
- **Highlighted item** (pointer, keyboard, or an open submenu): `rgba(255,255,255,.13)` dark, `rgba(17,24,33,.07)` light.
- **Separators:** 1px hairlines, margin 8 12.
- **Destructive items** use the error colour (`#FF8A80` / `#A3352E`) for text and icon, also when highlighted.
- **Submenus:** a 16px secondary chevron at the right end. A submenu opens beside its item (to the left when there's no room on the right) and lines its first item up with its parent item.
- **Keyboard:** arrow keys move, Enter picks, → and ← open and close a submenu, and Esc closes and returns focus to whatever opened the menu.
- **Avalonia:** the same menu, drawn by the app as a styled ContextMenu, so it looks the same on macOS, Windows and Linux.
- **Track menu** (272px wide so its longest label fits; its right edge stays on the button's):
  - Play next, Add to queue, Start radio (radio glyph), Add to playlist ›, Download (desktop), Convert › (desktop), Add to favourites / Remove from favourites (the heart is filled on a favourite), a separator, then Go to album and Go to artist.
  - Hide Go to album on that album's own page.
  - With 2+ main artists, Go to artist becomes a submenu of their names. On a compilation track it opens that track's own artist (the chooser when there are several), never Various Artists.
  - Then a group of its own with "Don’t recommend this track" (circle-slash glyph). On a hidden track it reads "Recommend this track again" (sparkle glyph).
  - **Analyse again** (waveform glyph): admins only, on tracks from 1 to 15 minutes (the ones Coral analyses), online only. It follows Track details in that item's group, on track and Queue rows. It shows a toast: "Analysing this track." The new key, BPM and mood show the next time a list loads. A key or BPM from a tag stays.
  - In a playlist, a last group holds "Remove from playlist" (destructive), after the recommend group.
  - Start radio is on library rows only. Queue and Up next rows have no Start radio.
- **Add to playlist ›:** New playlist, a separator, then the playlists with 24px mosaics, most recently changed first. Mosaics have r4 and 12px quarters.
- **Queue row:** Play next, Add to playlist ›, Add to favourites, a separator, Go to album, Go to artist, a separator, then Remove from queue (destructive, no confirmation). Play next moves the item. On desktop the recommend group sits before Remove from queue.
- **Album (card or page ···):** Play next, Add to queue, Add to playlist ›, Download (desktop), Convert › (desktop), Burn to CD… (desktop, Windows), Add to favourites, a separator, then Go to artist (a submenu with 2+ artists).
  - Go to artist lists the album's artists without Various Artists. It is left out for compilations and whenever no artist remains. Each track's own artist stays reachable from the track menu.
  - A focused card gets a 2px ring in the text colour while its menu is open.
  - For admins, a separator and "Analyse again" (waveform glyph) come last. The toast reads "Analysing 12 tracks." ("Analysing 1 track.", or "No tracks to analyse." when no track is 1 to 15 minutes long).
- **Artist:** Play next, Add to queue, Download (desktop), Add to favourites. For admins, a separator and "Merge with…" (merge glyph) come last.
- **Playlist header ···** (248px wide, the menu width): Rename, Add to queue, Download (desktop), Convert › (desktop), Burn to CD… (desktop, Windows), a separator, then Delete playlist (destructive).
- **Convert ›** (desktop, two arrows): the presets, last used first, a separator, then "More…". Also in the menu of several picked tracks. See "Convert".
- **Download** sits after Add to playlist in the track, album, artist and playlist menus, on desktop when the server is on another machine. Once downloaded it reads "Remove download", with no confirmation. The item is never hidden.

### Sort menus

The menu look, with a checkmark column. The check column is 18 wide and stays empty on unchecked rows. The menu's right edge lines up with the button's. No option without data behind it.
- Albums: Recently added / Recently modified / Title / Artist / Year.
- Artists: Name / Most releases (`releaseCount`, highest first, ties by name. The server sorts, so it holds across pages).
- Tracks: Title / Artist / Album / Recently modified / BPM / Key, and Most alike first while the list starts from a track. BPM is slowest first. Key is 1A, 1B, 2A and so on, slowest first in each. The button is a chip with the sort's name, beside the filters: "Sort by: Artist".
- Recently modified goes by the music file's own date, newest first, ties by title. An album has the date of its most recently modified track. Desktop's Tracks leaves it out offline: downloaded tracks have no file date.
- Artist page discography: Newest / Oldest / Title.
- Playlists (220px): Recently changed (default), Recently added, Name. The menu top is 54 from the window top (4 under the button, as for every menu opened from a button).

### Toasts and banners

- **Toast:** a 48px glass pill. Web: centred on the window, above the player bar's Play. Desktop: the same, centred on the window over Play, also while the Up next panel is open. Its bottom is 108 from the window bottom (20 above the player bar). Use `role="status"`.
  - The cover at 30px (r4), the text 15/600 on one line, and an action in accent text.
  - Padding: 8 left of a cover, 16 left of a glyph or text. 4 right of a button, 16 without one. Gap 12. Radius 12.
  - Surface: dark, the floating glass (`rgba(28,33,40,.42)`); light, the menu surface (`rgba(246,248,250,.92)`), so the button's accent text keeps 4.5:1 over any cover. Both blur 14 saturate 1.8, with the floating glass's edge and glow: a top highlight, a 1px edge and the level 2 shadow (see "Floating glass" under Narrow).
  - The button (Undo, "Play here", "Show log" and every other one): a text button, 32 tall, padding 0 12, r8, 15/600, in the accent text colour (light `hsl(h 35% L)`).
  - Desktop: the menu surface replaces the floating glass (see "Colour"). A desktop toast can wrap to two lines, so it keeps 8 above and below the content.
  - Web: a toast with an action (Undo) lasts 8 seconds. One without lasts 4. Desktop: 4 seconds with an action or a second line, 2.5 without. Every toast stays while hovered or while its button has keyboard focus, and the timer starts again when it leaves. A new toast replaces the old one.
  - Queue toasts: after Play next or Add to queue, "Playing next" or "Added to queue" with Undo.
  - Add to playlist: "Added to <name>" with the first track's cover and Undo. Undo takes out the entries that add made. The open playlist page shows the change at once.
- **Banner:** a toast with two lines and a glyph.
  - Centred as the toast is: on the window, over Play. Its bottom is 108 from the window bottom. Padding 12 4 12 16 with a button, 12 16 without. Gap 12, at most 520 wide (the desktop can't-play banner 560, so its second line stays on one line), r12, the toast's surface. It grows past 48px when needed.
  - The glyph is 20px, secondary. First line 15/20 600, second line 13/18 secondary.
  - The button is the toast's text button.
  - A long title wraps the first line to at most two lines. If it still doesn’t fit, only the title shortens with "…", so the rest of the line always shows (for example "For Your Sampling Pleasure A. B… isn’t downloaded"). Use the full title, including "(feat. …)".

### Dialogs

- **Dialog:** 420px centred, top 260 (desktop: 240 for the taller ones, libmpv, Download, Merge and Make one artist). Background `#1B2027` dark / `#F1F4F7` light, r16, padding 24, over the scrim. The scrim covers the whole window, sidebar and player bar included. Edge: inset .5px `rgba(255,255,255,.12)` (light `rgba(17,24,33,.10)`). Shadow: level 4.
  - Title 22/700 with 16 below. The body is 15/22 secondary. The button row sits 24 below the body, buttons right-aligned with gap 12. Cancel comes first and the primary last, on the web, macOS and Linux. On Windows the primary comes first, as Windows dialogs do. The merge wizard keeps Back before Next everywhere.
  - Buttons are 40px pills, padding 0 24, 15/600. Cancel is glass. The primary is the accent fill: the playing cover's accent, or coral (hue 5) when nothing plays. Destructive is the error colour filled, with `#10141A` text dark / white text light. The confirm button in delete and remove dialogs is destructive. Every other dialog keeps the cover accent.
  - Enter confirms, Esc cancels, focus is trapped, and on open focus goes to the field (or to Cancel when there's no field).
- **Text field:** 44px, r8, 17px, padding 0 16. Background `rgba(255,255,255,.06)` dark / white light. A 1px hairline at rest and a 2px accent ring when focused. The focus ring is the accent text colour in dark (`hsl(h 85% 85%)`) and the accent fill in light, the same accent as the dialog's primary button. The caret is the browser's own (desktop: the text colour).
- **Share album (web, admins only):** "Share album" in an album's menu. The body "Anyone with the link can play {album}. The link always has the newest version.", then two 44px rows: "Allow downloads" with a switch, and "Link ends" with the segments Never / 7 days / 30 days. Cancel / Copy link. An album with a link also has "Disable link" at the left, 15/600 in the error colour. A link that is out there follows each change at once. An error shows in the dialog, above the buttons.
- **Artist chooser:** clicking the artist line on an album with 2+ album artists opens a centred 400px dialog. Esc, × or a click on the scrim closes it. Focus is trapped inside while it's open.
  - Padding 16 12 12. Header padding 0 4 8 12: the title "Artists" 22/700 and a 32px close circle in the Pill fill with the glyph in the text colour.
  - Rows: 60px, padding 0 12, gap 16, r8 (Row hover fill on hover). A 40px person tile (r4, the Tile fill, an 18px glyph in the secondary colour), the name 17/400 and a chevron in the secondary colour. Separators start 68 from the left, where the name starts, and stop 12 from the right.
- **Track details:** "Track details" in every track's menu (track rows, Queue rows and the player bar's ···) opens a 720 wide dialog (at most the window less 32) titled "Track details", in the middle of the window, at most the window less 64 tall (less 32 on a phone). A 32px close circle (glass, the × 16px in the text colour, "Close") sits right of the title, and there is no button row. Esc, × or a click on the scrim closes it. Focus starts on ×; its ring shows only when opened from the keyboard.
  - Head: a 48px cover (r6), the title 15/600 and the artists 13 secondary, gap 12, 16 below.
  - A list in the Pill fill, r12, 44px rows with hairlines, padding 0 16: "Key" with "8A · A minor" (the chosen notation first) and "BPM" with "174". Values 15px secondary, tabular. Missing: "Unknown".
  - An estimated key reads "≈ 8A · A minor" and an estimated BPM "≈ 174", with "≈ Estimated by Coral." (13/18 secondary) 8 under the list when either is estimated.
  - "Mood" (13/600 secondary, 16 above, 8 below), then the same list: Aggressive, Relaxed, Happy, Valence, Energy, each a 120×6 meter (the Track fill, the Accent fill for the score) and the percent, 40 wide. Valence and energy run from 1 to 9; their percent is the place on that scale, (v − 1) / 8, clamped. A row shows only when its value is known. None known: "Not analysed yet." 15/22 secondary.
  - "File" (the same label), last, then the same list: Format, Bitrate, Sample rate, Bit depth, Channels, Size, Audio MD5, Filename, Folder. A row shows only when its value is known. No known values: no File label.
    - Format is the codec and "Lossless" or "Lossy": "FLAC · Lossless", "MP3 · Lossy", "AAC · Lossy". The rest reads "935 kbps", "44.1kHz" (every digit: "22.05kHz", "11.025kHz"), "16-bit", "Stereo" ("Mono", or the number of channels from 3), "32 MB".
    - Filename and Folder: the label, then the whole text under it (13/18 secondary, gap 2, padding 12 16), on as many lines as it needs. At 720 a filename of about 95 characters fits on one line. The text can be selected. Folder is for admins only.
    - Audio MD5 is for FLAC files: the checksum of the uncompressed audio, 32 capital letters and digits, drawn as Filename.
    - Two versions of a track are never called duplicates, and nothing suggests deleting one.
  - The title, × and the head stay. The lists scroll under them, with the scroll bar at the dialog's edge.
  - From 768 the dialog's top is 120 and it ends at least 24 above the window's bottom. Below 768 it is centred, at least 16 from the top and bottom.
  - Desktop: the meter's fill is the playing cover's accent fill (coral when nothing plays), as the dialog's primary buttons.

### Quick search

Web and desktop, on the big screen. Ctrl+K (macOS ⌘K) opens a panel over the page, as Spotlight does.
- **Keys:** Ctrl+K / ⌘K opens it from every page, also while a text field has focus. The same keys close it. It replaces the browser's own Ctrl+K. It does not open over a dialog or an open menu, or before sign-in. Below 768 wide the keys do nothing.
- **Panel:** a modal dialog named "Quick search", 640 wide (at most the window less 64), 120 from the window top, centred on the window. The menu surface (blur 30 saturate 1.6, the menu edge), r16, shadow level 4, over the dialog scrim. The same panel at 1440 and 834.
- **Field row:** 56 tall, padding 0 16, gap 12. A 22px magnifier in the secondary colour, the field 22/28 400 in the text colour, placeholder "Search". No clear button. The text starts empty each time. The Search page's text and the URL don't change.
- **List:** under a hairline, padding 0 8 8, at most 560 tall (less on short windows), then it scrolls. Groups in this order, each under a 13/18 600 secondary header (padding 12 12 4): Top result (1), Tracks (4), Albums (3), Artists (3), Playlists (3). The top result is left out of its own group. Playlists are the user's playlists whose name contains the text.
- **Rows:** 52 tall, padding 0 12, gap 16, r8. A 40px tile: the cover at r4 with the art inner edge, for artists a round Tile-fill tile with a 22px person glyph, for playlists the 40px mosaic. Title 15/20, second line 13/18 secondary, each one line with "…".
  - Top result: "Track · Artist", "Album · Artist", "Artist". Tracks: "Artist · Album". Albums: "Artist · Year". Artists: "Artist". Playlists: "N tracks".
- **Key and BPM** on tracks, before the row's right end: the columns of track rows, each only when its switch in Settings is on.
- **Selected row:** the menu highlight, and at the right end what Enter does: "Play" on a track, "Open" on the rest. Its place (34 wide) is kept on every row, so nothing moves with the selection. The first row is selected when results come.
- **Last row:** after a hairline (margin 8 12), a 40px Tile-fill tile with a 20px magnifier and "Show all results". It opens the Search page with the typed text.
- **Just opened:** web shows the field row alone. Desktop shows its recent searches under the field (the "Recent searches" rows, ten at most).
- **Loading:** after 300 ms with no answer for the current text, the 22px spinner at the field row's right end. The rows for the older text stay until the new answer comes. A late answer for older text never replaces newer rows.
- **No results:** under the hairline, centred, padding 32 24, gap 8: "No results for “term”" 17/22 600 and "Check the spelling, or try an artist, album or track name." 15/22 secondary.
- **Error:** the same block with the server's message (or "Couldn’t reach the server.") and a small glass "Try again" pill.
- **Keyboard:** Up and Down move the selection and stop at the ends. Enter picks. Esc closes. Tab stays inside: the field is the only stop, and Try again the second one when it shows. Space types a space.
- **Enter waits for the current text:** Enter never picks from the rows of older text. When the answer for the current text has not come yet, Enter waits and picks the first row when it comes. Typing again, moving the selection or closing the panel cancels it. With no results or an error, nothing is picked. The Enter that ends an input method's composition is not a pick.
- **Mouse:** moving over a row selects it, a click picks that row, and a click on the scrim closes.
- **Pick:** a track plays alone, with the search as its context, and the page stays. An artist, album or playlist opens its page. The panel closes.
- **Close:** focus goes back to where it was. Nothing else changes: the page, its scroll and the music stay.
- **Screen readers:** the field is a combobox with the list as its listbox ("Results"), one group per header, and option rows. No results is a status, an error an alert.
- **Sidebar hint:** the sidebar's Search field shows "Ctrl K" (macOS "⌘K") at its right end, 13/18 secondary. It hides while the field has focus or text. The rail and narrow widths show no hint.
- Quick search only: no commands.
- **Desktop:** the same panel and rules, on its menu surface. The empty panel shows its recent searches. The keys are Ctrl+K, and ⌘K on macOS.

### Card button (Sign out)

- A full-width card, 52 px tall, radius 12, in the settings-group fill (dark rgba(255,255,255,.05) with no border; light rgba(255,255,255,.55) with an inset 1 px rgba(17,24,33,.10) hairline). The label is centred, 15/600, in Coral's text colour (dark #FF8A7F, light #7C403C). It is never styled as destructive.
- **Pressed and hover:** the fill gets the row hover overlay.
- **Disabled:** the label at .4 opacity. The card stays.
- **Busy:** a small spinner in the same colour replaces the label. The button keeps its size.
- **Keyboard focus:** a 2 px focus ring, offset 2, radius 14.
- **Where:** Sign out in Settings, web and desktop. On desktop with downloads on the computer it opens the "Sign out?" dialog ("Downloads"). Desktop's server setup (Continue, Done, Try again).
- Dialog buttons, such as "Sign out" for another device in Sessions, stay dialog button pairs.
- Other card rows with centred 15/600 brand text ("Sign out all other sessions", "Scan all folders now") use the same look.

### Accent button (Sign in)

- A full-width pill, 50 tall, full radius, the label centred, 17/600. Dark: `hsl(5 85% 66%)` with `#10141A` text and the shadow `0 8px 24px hsla(5, 70%, 55%, .3)`. Light: `#7C403C` with white text and `0 8px 24px hsla(5, 50%, 40%, .2)`.
- **Disabled:** the whole button at .4 opacity.
- **Busy** (Sign in): an 18px spinner in the text colour replaces the label. The button keeps its size and colour.
- **Where:** Sign in on the sign-in page, web and desktop, with and without a password, and desktop's "Set up" there. On the web also "Continue" and "Done" in setup, and "Try again" in "Can’t reach Coral".

### Pills and segments

- **Glass pill:** the Pill fill with the glass pill edge. Small pills are 32 tall, padding 0 16, full radius, 13/600 (Sessions Sign out, Rename, Recommend again, Change, Merge).
- **Segment pills** (search scopes, Favourites, the artist page's types): 32 tall, padding 0 16, full radius, 13/600, gap 8. The selected pill uses the Selected segment colours. The others use the Pill fill with the glass pill edge. Single-select, with `aria-pressed`.
- **Segmented control** (Appearance): a group with padding 2, gap 2, full radius, the Pill fill. Each segment is 30 tall, padding 0 12, full radius, 13/600. The selected one uses the Selected segment colours.
- **Grid/list switch:** a group with padding 2, gap 2, full radius, the Row hover fill. Each button is 32px. The selected one has the Pill fill with the glass pill edge and a text-colour glyph. The other has a secondary glyph. The sort button is 36px with the glyph in the text colour.
- **Show more:** a link as See all (15/20, 600, text colour; on the web underlined on hover), left-aligned, 8 under the rows, with 8 above and below the text to click.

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
  - Skeleton header: the page header row. A 232px block, r8. A column with gap 12: a 420×44 title bar (r8), a 160×18 artist bar and a 240×14 details bar (r4). Then, 24 lower, two pills: 104×40 and 118×40 (full radius), gap 12.
  - Skeleton rows: 8 rows, 52 tall, padding 0 12, gap 16. Each has a 24×14 bar, a title bar between 140 and 260 wide (lengths vary per row), and a 36×14 bar at the right. All r4.
- **The library changed (desktop):** when a scan has saved new or changed tracks, the open page and the sidebar's playlists show them in place. No spinner or skeleton, and the scroll position, the focus and covers that are the same stay. Other pages do so when they show again. An album whose name or year changed keeps its page.
  - When the window gets focus, the open page asks the server again if it is older than 30 seconds (5 minutes for Artists, Albums and Tracks). A refresh that fails changes nothing.
- **Page error:** every page that fails to load shows, under its h1, the server's message (or "Couldn’t reach the server.") 15/22 secondary, at most 520 wide, with 16 below. Then a glass "Try again" pill, 40 tall, padding 0 24, 15/600, that reads "Trying…" while it runs.
- **Server unreachable mid-session (web):** a 56px card above the h1 on whatever page is open. It shows a warning icon in the error colour, "**Can’t reach the server.**", and Try again. It goes away by itself on reconnect. Controls that need the server (play something new, favourite) show the same card.
  - The card has 32 below, padding 8 8 8 16, gap 16, r12, the Card fill with an inset 1px hairline. The text is 15px, 600, in the text colour. Try again is the glass pill.
  - Development builds add the proxy line (see "Can't reach Coral") under the card's text.
  - Desktop shows the Offline pill in its place (see "Offline on desktop").
  - Desktop's card has a "Settings" button left of Try again, the same 40px dialog button, 12 apart. It opens Settings with the focus on the Library row, so the user can switch to This computer or another server.
- **Can't play a track:** the artist line in the player bar and in Now playing becomes "Can’t play this track · skipping" in the error colour, on one line. Then skip to the next track after 2 seconds. It uses the artist line's size: 13/18 in the player bar, 15/20 in the panel.
- **Empty states with a button** ("Downloaded only"): the empty layout with a title and one pill button, no subtitle.
- **Explainer lines** are 15/22 secondary, at most 520 wide.

## Screens

### Sign in and setup

- **Layout:** a centred 360px column (400px for the setup steps) on the coral wash plus the dot grid at 35%. On a 1440×900 window the column starts at top 190. Narrow: 16 from each side, top 120.
- **Logo block:** the mark is 96px (120px at narrow width), with "Coral" 34/700 under it. Gap 8 between the mark and "Coral" (line height 1.2, −.02em), 32 below.
- **Field group:** one glass group, r12, the Card fill (`rgba(255,255,255,.05)` with an inset 1px `.08` edge; light `rgba(255,255,255,.55)` with a `rgba(17,24,33,.10)` edge).
  - Row: 52 tall, padding 0 12 0 16, gap 16, a 22px icon, 17px text. Icon and placeholder in the secondary colour. Separators span the full width of the group.
  - Password row: a 32px eye button at the right ("Show password"). Masked dots are 20px with 4px letter spacing (desktop: the system's dots at 17px).
  - Error field: a 1.5px ring in the error colour around the group (r12; desktop rings the field row that is wrong), the field's icon in the error colour, and a trailing warning icon ("Problem with this field"). The error line is 15px in the error colour, margin 12 4 0.
- **Button:** the accent button, 20 below the group. It stays disabled until every field is filled. Enter in the password field submits. Desktop's setup uses the card button, 24 below.
- **Without a password** (web and desktop): once the server says it lets this device in, a card takes the place of Username and Password, and Sign in is ready.
  - The card: the field group's fill and edge, padding 14 16, gap 16. A 22px open lock in the text colour, "Sign in available" 17/22 600, and "No password needed on this network." 15/20 in the wash's secondary colour.
  - Under Sign in, 16 below, a plain text button (15/20, the wash's secondary colour, padding 4 8): "Use a username and password" with the card, "Sign in without a password" with the fields. It shows only while the server allows signing in without a password. Switching clears the error line and ring.
  - Until the server answers, and when it is slow, can't be reached, isn't set up or doesn't allow it: the fields.
  - Someone who types in Username or Password before the answer keeps the fields. Text that the browser or Coral fills in does not count.
  - The server refuses it after all: the fields come back, Password gets the ring, "Enter your username and password" shows under the group, and the text button goes away.
  - Focus moves to what took the place: Sign in with the card (no ring), Username with the fields. On desktop it stays on Server when it is there. An Enter still held down from Sign out does nothing.
  - Screen readers hear "Sign in available" and the line when the card appears.
- **Web sign-in:** Username and Password, or the card. The server serves the web app, so there's no Server field. On a failed login (401), the Password field gets the error ring and warning icon, and "Username or password is incorrect" shows under the group.
- **Web first run** (`/api/auth/status` → requiresSetup): two steps.
  - Step indicator: gap 8, 24 below. Active: a 20×6 pill, full radius, `#FF8A7F` (light `#7C403C`). Inactive: a round 6px dot, `rgba(255,255,255,.28)` (light `rgba(17,24,33,.2)`). The step title is 22/28 700, centred, 16 below.
  1. "Create the admin account": Username and Password, then Continue. This calls register.
  2. "Add your music": the wizard that adds music (see "Adding music"), on the page. Done goes to Home, which shows the scan. "Add music later" under it goes there without music.
- **Desktop sign-in:** inside the window chrome. Server is a field group of its own. The card or the group with Username and Password is 12 under it. The column sits at top 90 in a 1040×720 window, and the coral wash is 503 tall. On sign out the Server field stays filled.
  - Last, a plain "Use this computer" (15, the wash's secondary colour, 16 below) goes back to the first start's choice (see "This computer").
  - An unreachable server gives a ring on Server and "Can’t reach this server".
  - A change to the server's address brings the fields back and clears the errors until the new server has answered.
  - **Server not set up:** when the status says so, "This server isn’t set up yet." shows under the group in the wash's secondary colour, and the button reads "Set up". It works with only the server address and opens Desktop setup. A Sign in pressed before the status answers opens setup too.
  - **Set up by someone else:** back from setup, the page shows "This server is set up. Sign in." in the same place, with the username kept and the password empty.
- **Desktop setup:** web's two steps ("Create the admin account", then "Add your music") inside the window chrome, on the sign-in page's ground (wash, dot grid, logo, "Coral") with a 400px column. Under the step title, the server address as typed, 15 secondary.
  - Step 1: Username and Password in the sign-in field group, "Continue", then a plain "Change server" that goes back to the sign-in page. A refused name rings Username and shows the server's line. The session is saved as soon as the account is made, so a restart opens Home signed in, and Home's "Add your music" covers the rest.
  - Step 2: the wizard that adds music (see "Adding music") in a 480px column, "Done" (the card button), and a plain "Add music later". Both open Home. The GPU offer opens over Home.
  - Set up by someone else meanwhile: back to the sign-in page with its note.
  - The server not answering, in either step: web's "Can’t reach Coral" state in the form's place, with Try again every 10 s. The username, the picked folders and the typed path stay. The password is cleared.
- **Adding music:** one wizard, the same in Settings › Music folders, on Home, in the Mac menu, on Desktop's first start (as a dialog, "Add your music") and in setup's step 2 (on the page).
  - "Your folders" (a 13/18 600 label), once a folder is picked: a list in the field fill, r10. Rows are at least 44 tall: an 18px folder, the path 15px (see "A long path"), "Counting · 3,165" and then "4,009 tracks" 13px tabular secondary, and a 32px ✕. The list grows to 176, then scrolls (Desktop 220). Then the label "Add another folder", 20 below.
  - The path field ("Choose a folder, or type its path"), with a 40px Add pill 8 to its right. Add is the accent button while the field holds a new folder, and Done steps back to the glass fill. Add reads "Added" for a folder on the list and "In Coral" for one that is in Coral, and is off. Enter adds. With an empty field it is Done.
  - The server's folders: 8 under the field, 216 tall, in the field fill, r10, padding 4. Rows are 36 tall, r7: "Up one folder" (secondary, a back arrow), then the folders by name, 15px with an 18px folder. A click puts the folder in the field and lists it. A typed path is listed 250 ms after the last key. "No folders in here." and the server's reason for a missing or closed folder are 14px secondary.
  - "Albums without a name", while a folder is picked: "Use the folder’s name" (Such as “Downloads”) or "Unknown Album" (One for each artist), two 44px radio rows with the note 13px secondary at the right. On a phone the note is under the label.
  - Add only puts the folder on the list. Done adds them all at once, or none. Cancel, Esc and a click outside add nothing. Done doesn't wait for the counts, and is off while the list is empty. While Done waits for the server, the dialog stays open.
  - A folder Coral can't add: the reason under its path, 13/18 in the error colour, wrapped, in the count's place. The ✕ stays on the path's line. The list then grows to 220. A folder that has folders of Coral inside it: see Combine. Any other failure is a 13/18 line in the error colour above the buttons. The list stays.
  - **Combine:** the server's line is "Coral already has /music/House, which is inside this folder." or "Coral already has 3 folders inside this folder." Under it, when Coral can combine them, is a small pill "Combine" (32 tall), 8 below. After a click the count is back, and the line reads "Coral combines it with House. Plays, favourites and playlists stay." ("… with 3 folders."), 13/18 secondary. The focus goes to Done. Nothing is combined before Done. The smaller folder stays in Music folders until the larger one's first scan starts.
  - After a Done with problems, the first folder with one gets the focus and scrolls into view: a 2px ring in the text colour, r10. Screen readers say its path and its line once.
  - **A long path** (here, in Settings › Music folders and in "Music folder"): its start is cut with "…". The folder's own name is always whole, and wraps when it needs more room; the row grows. The tooltip and screen readers have the whole path.
  - Quotation marks around a pasted path come off.
  - While Done or Save waits, Esc and a click outside do nothing, however often. A click outside closes a dialog only when the press also began outside.
  - The dialog is 540 wide. In a low window its folder list gives way first, down to 44, and "Your folders" is 88 at most. The setup page scrolls.
  - **Desktop with "Use this computer":** the system's folder window takes the place of the server's list. The box holds a "Choose folders" pill (32 above and below). One chosen folder goes in the field. Several are listed in the box with their paths, the pill under them, and the choice is for all of them. A typed "~" is the user's home folder. Every other server shows its own folder list, also one on the same computer.
- **Can't reach Coral (web, before sign-in):**
  - Trigger: on the sign-in, setup and first-user pages, `/api` answers 502, 503 or 504, or the request fails with a network error. That includes the page's first status check and a submit. Under `bun run dev` the usual cause is the dev proxy pointing at an API that isn't running.
  - The state replaces the form. The logo and "Coral" stay, then "Can’t reach Coral" (22/28, 700), then "The server isn’t answering. It may be starting up or offline." (15/20 secondary, 8 under the title), then a full-width accent "Try again" button, 24 under the line, which reads "Trying…" while it runs. It uses `role="alert"`. It has no glyph, because the logo sits above it.
  - It retries on its own every 10 s. When the server answers, the form returns with the typed username kept. The password is cleared.
  - Development builds only (`import.meta.env.DEV`): under the button, a hairline card in 13/18 secondary reads "**Development build**" (in the text colour) and then "The API proxy points at <target>. Set CORAL_API to your Coral server, then restart bun dev." <target> is the proxy target that Vite logs. The card is 24 under the button, padding 12 16, r12, the Card fill with an inset 1px hairline.
  - "Couldn’t reach the server." never shows as an inline form error on these pages. It may show above the buttons in the dialogs "Add your music" and "Music folder". The wrong-password line stays as it is.
  - Contrast, measured on rendered pixels: the secondary line is 5.1:1 dark and 5.2:1 light, and the dev card is 6.0:1 dark and 6.4:1 light.
- **Sign out:** clear the session, show the sign-in screen, and stay there. Never sign in again on its own, even when local-network sign-in would allow it. The next sign-in happens only when the user presses Sign in.

### Home

- Card rows with section headers and See all.
- **No music on the server:** a coral wash, then a centred 420px column about 120px below the h1. It holds the stacked-squares illustration, "Add your music" 22/700, and "Add the folder on the server that has your music. Coral adds new files from it." A 50px accent pill, "Add a music folder", opens the wizard over Home (see "Adding music"). Non-admins see the same text without the button, plus "Ask the server’s admin to add one."
  - Wash: dark `hsl(5 40% 34%)` at 0, `hsl(3 36% 29.5%)` at 279, `hsl(359 30% 19%)` at 434, the ground at 620. Light `hsl(5 32% 84%)` to `hsl(5 22% 88%)` at 341, the ground at 620.
  - Illustration: a 130×120 box with 32 below. Four shapes, back to front:
    - a 64px square, r12, at (4, 0), `#2A313A` dark / `#3A434E` light;
    - a 56px circle at (66, 22) filled with `conic-gradient(from 200deg, #cfe8ff, #f6d0ff, #d2fff0, #fff1c9, #cfe8ff)`;
    - a 64px square, r12, at (26, 22), `#FF6B5E`;
    - a 64px square, r12, at (46, 46), `#2A313A` dark / `#3A434E` light.
    - Each square has a .5px inner edge and the shadow `0 10px 24px rgba(0,0,0,.4)` (light .18).
  - The title has 8 below. The body is 15/22 secondary with 24 below. The button is 50 tall, padding 0 32, full radius, 17/600, the Accent fill with `0 8px 24px hsla(5,70%,55%,.3)` (light .2).
- **Rows, in order:** Recently added, Most played, New to you, Not played yet (desktop only), Playlists.
- **One row each:** a row shows as many cards as fit and hides the rest, up to 12. Sonically similar adds 32px glass left and right arrow circles in its header when cards overflow (hidden below 768, where the row swipes), paging through the row with a slide or a jump with reduced motion.
- **Not played yet** (desktop): up to 12 albums with a cover the user hasn't played on any device, in a random order picked once per app run. Albums in Recently added, Most played or New to you are left out. The row is hidden when every album was played. No See all.
- **Scan card:** while the server reads a music folder, a card above the rows, 32 above them, in the look of the "Server unreachable" card and with no button. A 22px progress ring in the text colour on the ring track, 16 to the line, 15/600 with tabular figures.
  - "Waiting to scan" while the scan is queued or waits for the GPU answer, "Scanning" and then "Scanning · 12,400 files found" while the files are listed, then "Scanning · 3,240 of 8,300 tracks" and the ring fills. Until the files are counted the app's 22px spinner (the loading state's) turns in the ring's place. The numbers of several folders are added up.
  - On the web it stays above the rows until all tracks are in, also when the first albums show. An admin's Home also reads the folders, so a second folder held for the GPU answer shows "Waiting to scan". On a phone the line stays beside the ring.
  - A folder's first scan shows from the moment the folder is added. A rescan shows only once it has found files to read, so a rescan with nothing new shows no card.
  - The card and the empty library ("Add your music") never show together.
  - Everyone sees it. It goes away when all tracks are in, not when the sound analysis is done. It doesn't show for the few files the file watcher picks up, or for a scheduled scan until it has found something new.
  - New albums show in the rows while the scan runs, in place.
- **Analysis card** (admins, web and desktop): while the first sound analysis runs, a card in the scan card's look and place (padding 8 8 8 16, at least 56 tall). The 22px progress ring (how many tracks are analysed), 16 to two lines: "Your music is ready to play." 15/600, then "Coral is finding music that sounds alike · About 2 h 45 min left" 15px secondary, tabular. Until the server knows the time, the count shows in its place ("· 6,200 of 27,000"). A 36px ✕ ("Hide", secondary) at the right end.
  - It appears when analysis runs, at least 100 tracks wait, and fewer tracks are analysed than wait. A few new tracks, or a new folder on a big library, don't bring it up.
  - Once it appeared it stays until no track waits, also after a reload or a restart. It goes after a minute without analysis, and comes back when analysis does.
  - ✕ closes it for good on this browser (desktop: on this computer, per server).
  - Never with the scan card. It shows once the scan card is gone.
- **Nothing played yet:** sections with data render normally. A section waiting on plays keeps its header and shows one secondary line in place of cards. "New to you": "Play a few albums. New music like them appears here." A section that's empty for any other reason stays hidden.

### Search

- Search: pills All / Tracks / Albums / Artists, 32 below them.
- Then a two-column row (2 : 3, gap 32): "Top result" and "Tracks".
  - Top result card: 216 tall, padding 24, r12, the Pill fill with the glass pill edge. The content sits at the bottom, gap 16: a 96px tile (the cover at r8, or for artists a person glyph tile at r12 in the Tile fill), then the name 28/34 700 (−.02em) and its kind ("Artist") 13px secondary. Top result has no Play button.
  - Top result: a track plays. An artist or album opens its page.
  - Tracks: rows with art. The second line reads "Artist · Album".
- Then "Albums" and "Artists", each as one row of cards.
- **See all** on Tracks, Albums and Artists opens that filter. It shows when there are more matches than the section shows at this width.
- **Tracks, Albums, Artists:** every match. The count line 13px ("8,910 tracks", 24 below), then the rows with art or the card grid. 200 matches load at a time as the list scrolls. Only the rows near the screen are drawn, so it stays smooth with thousands. Desktop has a row for every match from the start, so its scroll bar is the whole list's.
  - New text or another filter starts at the top. Back and forward return to the same place.
  - A track starts at once and plays on through the matches: up to 100 before it for Previous and 500 from it on.
  - The scroll keys go on working from the row with the focus, wherever the list scrolls. Tab from a row out of view goes to the first row in view (web).
  - Web, a page that fails: the page error with Try again under the rows.
- **No results:** centred, 120px down: "No results for “term”" 22/700 and "Check the spelling, or try an artist, album or track name." The column is 440 wide. The title has 8 below. The body is 15/22 secondary.
- A merged-away spelling stays searchable: "Dj Marky" finds DJ Marky.
- **Recent searches** (desktop; the web may follow): the empty field shows what was opened from search, as on iOS.
  - What adds: opening an artist or album from the results (Top result, cards, a card's hover Play) and playing a track from the Tracks rows. Playing a track Top result adds the track. Opening an item again, from the results or the list, moves it to the top. Menus add nothing. The typed text is never kept.
  - Newest first, ten at most. Kept on this computer per server and user. Another user never sees it.
  - The empty field hides the pills and the Downloaded only toggle.
  - "Recent searches" h2, 8 below the top bar, with "Clear" (See all style, accessible name "Clear recent searches") on its baseline at the right, 16 above the rows. Clear removes all, with no confirm.
  - Rows: track rows with art (52 tall, padding 0 12, r8, −12 side margins). 40px art: the album cover at r4 with the art inner edge, or for artists a round 40px Tile-fill tile with a 22px person glyph in the secondary colour. Title 15. Second line 13 secondary: "Artist", "Album · <artist>", "Track · <artist>".
  - Hover: the Row hover fill and a 32px round × at the right end, 16px glyph in the secondary colour (the Pill fill and the text colour on its own hover), tooltip "Remove", accessible name "Remove <title>". The keyboard-focused row shows the × too.
  - Clicking a row opens the artist or album, or plays the track alone. Right-click, the Menu key or Shift+F10 opens the item's own menu.
  - Keyboard: Down in the empty search field moves to the first row. Up and Down move between rows. Up on the first row goes back to the field. Delete removes the focused row, and focus goes to the row in its place. The × is not a tab stop.
  - A click in the empty search field, or Down in it, opens the Search page. Tab only focuses the field.
  - Offline: rows with nothing downloaded are greyed (.4). A greyed track shows the offline toast. Albums and artists still open.
  - No recent searches: "Your search history is empty" 22/700, centred, 96 down, like No results.

### Albums

- The card grid. The top bar has sort plus the grid/list switch. The list view uses the iOS album list rows.

### Artists

- A 4-column grid of 64px cells: 48px person tile, name 17/400, "N releases". Sort is in the top bar.
  - Grid: column gap 24, row gap 4, −12 side margins. Cell: padding 0 12, gap 16, r8 (the Row hover fill on hover). Person tile r4, like the 48px art in the album list, the Tile fill, glyph in the secondary colour. Name 17/22.
- **The line under the name** is "N releases" or "1 release", from the artist list's `releaseCount`. There is no "Appears on" line.
  - The server computes `releaseCount`: the number of distinct albums the artist is linked to in any role (album artist, track artist on a compilation, featured, remixer), of any type (album, EP, single, mini album, compilation). Every listed artist has at least 1, so there is no 0 state.
  - The apps never count from the album list. It carries only album artists, which made some artists look like 0.
  - Until the server field ships, the apps keep the previous count.
  - iOS uses the same field and copy.
- **Various Artists is never an artist:** the server leaves it out of the artist list and its sorts, on every client. Compilations stay under Albums and on each real artist's page under Appears in.

### Album page

- The page header, then the track list at full width. The list has no width cap.
- **Details line:** starts with the genre when more than half the tracks share it. Until every server splits genre tags, cut each track's genre at the first ";", "/" or ",", trim it, then count. Travel Light reads "Dancehall · 2018 · …". Then the release date with the parts Coral knows, in the language and order of the user's system: "14 May 2021", "May 2021" or "2021". Month names are short, and screen readers get the full name. On the web a line that doesn't fit wraps between its parts. In the desktop app the genre gets shorter and ends in "…"; the rest stays whole. Grids, lists and the artist page show the year.
- **More by <artist>** follows the iOS album page rules: at most 4 releases, See discography. See discography opens the artist page at its Discography heading.
- **Separator:** between Sonically similar and More by <artist>, a 1 px rule in the divider colour (dark rgba(255,255,255,.08), light rgba(17,24,33,.10)) across the content width, 32 px above the next heading. It's decorative (aria-hidden).
- **Compilations:** a compilation is type Compilation, or has more than 3 album artists in the Main role. Remixers and featured artists never count, so a remix album with 1 Main artist and 27 remixers is no compilation. Its artist line reads "Various Artists" as plain text with no link. Each track shows its own artists.
- **Artist line with 2+ artists:** opens the artist chooser dialog.

### Shared album (web)

What anyone with a link sees, with no account: `/share/<token>`.
- The album page's header and track list, at most 1136 wide, with no sidebar. The top bar has Coral's logo (24px) and name in place of Back and Forward.
- Play, Shuffle, and Download when the link allows it. No heart, no links to artists, no Play on, no Up next panel, no More like this.
- A track's menu has Play next, Add to queue and Download.
- The link is disabled or over: "This shared album is no longer available." 22/700 in the middle, 120 below the top, and the music stops.

### Artist page

The whole discography is on the artist page. Web and desktop draw it the same way (desktop, wide window and tablet).
The Discography page is gone: its old address opens the artist page.
- **Header:** no artist pictures, so the name stands alone at the left, phones too: 64/72 700 (phones 34/40; desktop draws it in an 80 line so descenders show, with the 72 line's place), 24 below the top bar. Under it, 15/20 secondary: the artist's own releases, "2 albums · 26 EPs · 27 singles" (a type with none is left out). Then Play, Shuffle, heart and ···, 24 below. 40 to the music below.
- Then "Your most played" in two columns, as before, then **Discography** (28/36 700; not on phones).
- **The bar** (web): the type pills, then the sort and the grid/list switch at the right. It sticks under the top bar while the page scrolls, and the top bar turns solid while it is stuck. On phones the pills scroll sideways. Desktop keeps the sort and the switch in the top bar, and the pills above the types. Once the pills scroll under the top bar, a 56px pill bar (the ground and a hairline) with the same pills stays under it, and the small bar goes under the pill bar.
- **A pick keeps the bar in place:** a pill, See all, the sort or the view while the bar is stuck scrolls the page so the bar stays where it is, over the start of the new list.
- **Types:** Albums, EPs, Singles, Featured in, Remixer in, Appears in, in that order. Pills: All, then one per type the artist has, segment pill style. A type with no releases gets no pill and no section. Compilations the artist is on go under Appears in, mini albums under EPs. Fewer than 2 types: no pills. In All each type has a 22/28 700 heading (phones 20/26), 24 above its first release. A picked type shows only its releases, without a heading. The active pill again does nothing.
- **Mixes** come last, with a pill: the artist's tracks that are in Mixes, as the Mixes page's rows (list) or as covers with the length under the title (grid). The sort orders them too. A release with nothing but mixes shows only there; it stays on the Albums page. A cover opens the tracklist, or the album without one.
- **List (the default):** one line per release, then all its tracks. Releases and types are 72 apart (phones 48).
  - The line: the 128px cover (phones 88), r8. Beside it, 20 apart: the title, 28/36 700 (phones 20/26), its top at the cover's top edge; under it the line, 13/18 secondary, "2015 · 26 tracks · 2 h 12 min". At the cover's bottom edge, the icons: Play (a 36px glass circle), Shuffle, heart and ···, 36px each, secondary, 4 apart. A hairline 16 below the cover.
  - Phones leave out the icons and show a 44px glass Play circle at the right of the line, under the thumb. A tap on the cover or title opens the album.
  - Other artists by name, each a link in the text colour: an own release with others reads "with SpectraSoul · 2021 · …". A release by other artists names them ("Riya · 2016 · …"); a compilation reads "Compilation · …".
  - The tracks: the album page's numbered 52px rows, 16 below the hairline. A row names its artists, as links, when they are not the page's artist alone (for someone else's release: not that release's artists). The hover reaches 12 past the cover's edge and past the times, r8, and nothing cuts it off.
  - **Small bar:** while a release's tracks scroll under the top bar, a 64px bar on the ground with a hairline shows its 44px cover (r4), the title (17/22 600) and a 40px glass Play. The next release's bar takes its place.
- **Grid (the compact view):** covers, 180px minimum, rows 40 apart, types 48 apart. Own releases show the year under the title; other artists' releases their artist line, compilations "Compilation". In All, a type with more than two rows shows two rows and See all, which picks its pill (phones: one row that scrolls sideways, then See all). A click on a cover opens the album page, as on the Albums page. Right-click and ··· open the album's menu. A long type draws 200 covers at a time.
- **The view** opens as the list. The choice is remembered (web: in this browser; desktop: with the other display settings).
- **300 releases:** releases load their tracks, 20 releases a request, 2,400px before they come on screen, and are drawn 1,200px before. The first 20 come with the artist. A release out of reach is one box of its real height: its line, 52 a track, 32 a disc heading (8 above the first, 24 above the next), or the height it had when drawn. So nothing jumps, the scroll bar is right, and Back finds the same release at the same place.
- **A release that fails** says why, with Try again, in its tracks' space. Play and Shuffle load the tracks themselves.
- **Keys:** Tab reaches the bar, each release's links and Play, and its rows. Up and Down move between the tracks of all releases, and a row they reach is never behind the bars. In the grid a cover is a link.
- **Back from an album** returns to the same view, type, sort and scroll position (web: per history entry; desktop: back and forward).

### Playlist page

- Like the album page. The header is a 232px 2×2 mosaic, the title 48/700, then "Playlist · N tracks · M min" and Play, Shuffle, ···. Rows have 40px art, title, artist and duration. The wash takes the hue of the first cover, 600 tall. The glow image starts 160 down and is 480 tall, as on the album page.
- **Empty playlist:**
  - Header: the 232px tile with the note glyph replaces the mosaic, and the wash is coral.
  - Details line: "Playlist · 0 tracks".
  - Buttons: an accent "+ Add music" pill replaces Play and Shuffle. It focuses the sidebar Search field. Every result's menu has Add to playlist. The ··· circle stays, with Rename, then a separator, then Delete playlist. Add to queue is hidden while the playlist is empty.
  - Body: "Or use Add to playlist in any track’s ··· menu." (15px secondary), 16px under the pills.
- **Reorder** (web and desktop): rows of the user's playlist move by dragging the whole row with a mouse or pen. Touch never starts a drag.
  - Hover: the drag glyph (18px, secondary, "Drag to reorder") at the right end of the title column, 16 left of the duration. Titles keep 36 free for it. The duration never moves.
  - While dragged: the row keeps the Row hover fill and the glyph. A 2px accent drop line (r1, 12 in from each side) marks the gap nearest the pointer. Near the top or bottom 40px of the page, it scrolls. Letting go above or below the list cancels.
  - Keyboard: Alt+↑ and Alt+↓ move the focused row one place. Focus stays on it. The row's description ends with "Move: Alt+Up or Alt+Down."
  - The new order shows at once, then saves. The move names the entry, so a track that is there twice moves the right copy. A failed save puts back the server's order, with the toast "Couldn’t move <title>".
  - Offline (desktop): the glyph shows at .4. A drag or Alt+↑/↓ moves nothing and shows "You’re offline" / "You can change playlists when you’re back online."
  - The queue follows the new order when it was started from this playlist, and the playing track goes on. Web: also when another device plays it (not with shuffle on). More like this rows never reorder.
- **A track that is gone** (its music folder was removed or its drive is unplugged), here and in Favourites: its row stays in its place at .4, with the empty cover tile, the title, the artist and the length. The tooltip, a tap and a click on desktop say "The music folder this track belongs to is gone.", or "This track’s file is gone." when only its file is.
  - It never plays: Play, Shuffle and Next take the other tracks. It can’t be picked. Its menu has "Remove from playlist" alone, in Favourites "Remove from favourites".
  - The details line counts every row. With only such rows Play and Shuffle are off, the header has the note tile and the coral wash, and More like this is hidden.
- **More like this**: under the track list, 48 above. Hidden for an empty playlist and offline. It shows when its list arrives. The playlist never waits for it.
  - Header: "More like this" 22/700, with a 36px glass refresh circle on the right ("New recommendations"). The refresh glyph is 18px. The header row centres its items.
  - Rows: the playlist's 52px rows (40px art, title, artist, duration), then a 32px glass + circle ("Add <title> to this playlist"). Once added it is an accent circle with ✓ ("<title> added") until refresh. A click plays the track. Right-click opens the track menu.
  - Keyboard: Enter plays the row. Shift+F10 or the Menu key opens the track menu. Tab reaches the + circle.
  - Below 768px, rows keep their ··· after the + circle.
  - Adding puts the track at the end of the list above. The + circle stays where it is on screen. On the web the toast reads "Added to <name>" with Undo. Undo turns ✓ back to +.
  - Refresh loads a new list. ✓ rows go and the list is back to 10 rows.
  - A track hidden from recommendations leaves the list at once.
  - The + glyph is 16px. The added circle is the Accent fill with an on-accent ✓ (`#10141A` dark, white light). Hovered rows get the Row hover fill.
  - 10 rows, then the Show more link (+50, until every track that fits the playlist is there).
  - Empty: "Coral hasn’t analysed these tracks yet." (15/20 secondary).
- **New playlist:** opened from Playlists' "New playlist" pill and from Add to playlist › New playlist. A 72px tile (r8, the Tile fill, the note glyph in the secondary colour, 16 from the field) sits next to the "Playlist name" field. Create stays disabled until the name has text. Opened from Add to playlist, the track goes into the new playlist and the toast reads "Added to <name>". After Create from the Playlists page, open the new playlist.
- **Rename:** the same dialog, titled "Rename playlist", with the 72px mosaic (36px quarters), the field prefilled and all of it selected, and Save.
- **Delete:** "Delete <name>?" with the body "Deletes <name> on every device. The tracks stay in your library.", then Cancel and "Delete playlist" (destructive). Afterwards go back to Playlists.

### Playlists

- The h1, then the pinned tiles in a 3-column grid, gap 16, 48 below. The sidebar and the rail have Tracks and Mixes, so the third column stays empty there. Narrow widths have a Tracks tile, and a Mixes tile after it.
- Tile: 80 tall, padding 0 16, gap 16, r12, the Pill fill with the glass pill edge. A 48px icon tile (r8), the name 17/22 600, a 13px secondary line, and a chevron in the secondary colour at the right.
  - Favourites: a `#FF6B5E` tile with a white heart. Line: "86 tracks · 14 albums · 9 artists".
  - Recently played: a Tile-fill tile, no second line.
  - Tracks: a Tile-fill tile. Line: "12,480 tracks".
- Then "Your playlists" as a card grid.
- Sort is in the top bar, with the "New playlist" pill.
- **No playlists:** the sort button and the top-right New playlist button are hidden. Under "Your playlists", a "New playlist" row and "Make a playlist here, or with Add to playlist in any track’s ··· menu." The row is the only call to action.
  - The row is 56 tall, padding 0 12, gap 16, 8 below, r8 (the Row hover fill on hover). The tile is 40px, r8, the Tile fill, a + glyph in the text colour. The label is 15/600. The explainer is 15/22 secondary.
- **Narrow:** New playlist is a 36px + circle beside the sort button.

### Favourites

- No art header. Segment pills Tracks / Albums / Artists, with Play and Shuffle on the right of the same row. The row has 24 below.
- The Albums tab is the card grid. The Artists tab uses the Artists-page cells.
- **Empty tab:** the pills stay, and Play and Shuffle hide.
  - Tracks: "No favourite tracks yet. Click ♡ in the player, on Now playing or in any track’s ··· menu."
  - Albums: "No favourite albums yet. Click ♡ on any album."
  - Artists: "No favourite artists yet. Click ♡ on any artist."

### Recently played

- Card grids grouped by day: Today, Yesterday, then Earlier this week and Earlier this month. After that, one group per month, labelled with the month name ("November"), plus the year when it isn't the current year ("November 2025").
- Playlists show their mosaic with the subtitle "Playlist".

### Tracks

- The h1 (4 below), then the count line 13px ("7,661 tracks", 24 below). A "Find in tracks" field (320px) sits left of Play and Shuffle. There's no letter index.
- **Filters:** 32px chips with ⌄ after Find (on their own line when Find, the chips, Play and Shuffle don’t fit on one), 8 apart, then the sort chip: "Start from a track", "Key", "BPM". A chip with a choice has the On fill and says it: "8A", "8A and keys that mix", "172 to 176 BPM". Each opens a panel 8 below (menu look, r12), at the row's left edge below 768. A click outside or Escape closes it. The count line counts the matches. Nothing left: "No tracks match."
  - **Key** (260 wide): the segmented Minor / Major, "Any key", the twelve keys with both names (the chosen notation first, the other secondary at the right), then the switch "Include keys that mix". Camelot goes from 1 to 12, Traditional by note from A. A choice closes it.
  - **BPM:** the fields From and To, and "Any BPM". Half and double the tempo count too: 87 is in 172 to 176.
- **Start from a track** (440 wide): a "Find a track" field, below it "Playing now" with the playing track, or up to 30 matches: 52px rows with a 40px cover, title, artist, and key and BPM at the right.
  - The tune gets a card above Find (padding 16, r12, the Pill fill): a 56px cover, "Mixes with", the title 17/600 and the artist, then "8A · 174 BPM" (not below 768) and ✕ ("Show all tracks"). The Start from a track, Key and BPM chips are gone while it shows.
  - Under it chips that go on and off: the keys that mix, in the order of the wheel (one step down, its own, one and two steps up, the relative major or minor) and "Any"; then ±2%, ±4%, ±6% and "Any" for the BPM with its range ("167 to 181"). It starts with all five keys and ±4%. The keys follow the key notation.
  - The list leaves out the tune, and has a song on several releases once. Most alike goes by how the tracks sound. Key starts at the tune's own key, then one and two steps up, one down, the relative, and the other keys, the most alike first in each.
  - It is in no menu: the chip is the only way in.
- The field is 36 tall, padding 0 12, r8, the Field fill, an 18px glyph and a 15px placeholder.
- Reached from the sidebar's Tracks row (Playlists' Tracks tile at narrow widths).
- **Shuffle** with an empty field plays up to 500 random tracks from the library, in another order each time. Tracks over 20 minutes and hidden tracks are left out. It starts at once, also with 30,000 tracks. With text in the field, Shuffle plays exactly the tracks shown (up to 500), long and hidden ones included.
- A click on a row plays from that row and the next 500 tracks of the list, in the same sort and Find. Previous goes back up to 100 rows. With the shuffle button on, the row plays first and the rest in random order. Play starts at the first row.
- When Play or Shuffle fails, a toast says "Can’t play. Try again." or "Can’t shuffle. Try again."
- With 30,000 tracks the page opens without waiting for the whole list and scrolls smoothly.

### Queue

- The Queue header (the page header: title and details at the top, buttons at the bottom), then the playing track, then Up next.
- Drag handles always show, with no ⊖ circles. Removal is the row's menu (swipe on touch).
- Rows are numbered by their position in the queue and listed in queue order. On a Various Artists album each row shows the track's own artist.
- **Clear** empties Up next only. The page then shows the playing track and the Up next empty line.
- Once the last track ends with autoplay off, the player bar stays, paused on that track.

### Mixes

The tracks the server counts as mixes: 30 minutes or longer, and what the user added.
- The h1 and "363 mixes" (13, as on Tracks). Then "Find in mixes" (title, artist and album) at the left, and the pills All and With a tracklist at the right (phones: under the field).
- **Sort:** Recently added (the default), Longest, Title, Artist. Recently added is the album's date, as on Albums.
- **Rows:** the 52px cover row. After the artist: "38 of 41 tracks known", which opens the tracklist, "Finding the tracks" while Coral looks, "No tracks found", or "Make a tracklist". A long artist is cut, never what follows it.
- **Track menus** have Remove from Mixes for a track in Mixes, and Add to Mixes for another one over 15 minutes. The toast has Undo.

### Mix page

A long track can have a tracklist. Its page is like the album page: `/mixes/<track>` on the web.
- **Header:** the cover, the title and the artist as on an album; the artist opens the artist page. Details: "Mix · 59:47 · 9 of 38 tracks known · 2 maybe". A "Maybe" is never counted as known. The buttons are Play or Pause, Import, Export (once there are lines) and ···.
- **Rows:** the 52px row with the start time first (64 wide, 13px secondary, tabular), a 40px cover, the title and artist, then key and BPM when they are on. A click on the time edits it: Enter or a click elsewhere saves, Esc leaves, the arrows move it by a second, with Shift by ten.
  - "ID - ID" stands for a tune nobody knows, in the secondary colour, with no cover.
  - "w/" stands in place of the time for a tune played over the one before.
  - **Maybe:** a 16px pill (r4, the Pill fill, 11/600) before the artist when Coral isn't sure. The title is secondary. With several matches it reads "Maybe · 3 matches" ("Maybe · 3" in the panel) and opens the list to choose from. More than 3 matches make it "ID - ID": the list is then behind "Choose track" in its menu.
  - Right-click opens the tune's menu. The web also keeps the ··· on these rows.
- **State line** above the rows: the spinner and what Coral does, or the error with Try again. The rows stay in every state.
- **Nothing found:** one "ID - ID" row and an empty line under it.
- **Dialogs** (Choose track, Change track, Import, Export): 720 wide, at most 760 tall and 32 clear of the window's top and bottom.
- **While the mix plays:** the player bar and the mini player show the tune of the moment, then "Artist · Mix", with the Maybe pill before it when Coral isn't sure. The title opens the mix's page, the cover the tune's album. The seek bar has 2px gaps where tunes begin, and shows the time and title under the mouse. Next and Previous go from tune to tune.
- **Tracklist panel:** the panel beside the player, while a mix with lines plays. Its header has two titles, "Tracklist" and "Up next" (22/28 700, 16 between them; 17 when the panel is narrower than 340). The one that shows has the text colour, the other is at .5, and .8 on hover. A mix starts with Tracklist. Up next stays once picked, until the mix ends. Below the last line, "After this mix" (17/22, 24 above, 4 below) has the next queued track; nothing queued, no heading. What has played is at .5. The next tune says "in 03:10". The list keeps the playing tune in view.
- **Offer** on the album page: a card in the look of "Can’t reach the server" with the sparkle glyph, "Make a tracklist" and ×. It shows for tracks of 30 minutes and more. "This looks like a mix. Coral can detect the tracks if they are in your library."
  - **While Coral looks**, the same card stays with the spinner in place of the glyph, "Go to tracklist" and no ×: "Finding the tracks in this mix. This can take a few minutes. Coral can only find tracks that are in your library." It also says "Waiting for another mix to finish." or "Coral is still learning your library." Several mixes on an album: one card with their number and no button.
    - After the first 5 minutes of the mix the card counts, with the spinner: "12 tracks found so far. 45% of the mix searched." (one mix only). The tracklist's page says the same.
    - **When the search ends**, the card has the waveform glyph, "Scan complete. 20 of 27 tracks found, 3 maybe." ("No tracks found."), "Go to tracklist" and ×. It goes with ×, or once the tracklist is opened, and only shows for a search that ended while the app was open.
    - On any page but the mix's and its album's, a banner says it too: "Scan complete. 20 of 27 tracks found", the mix's title below it, and "Go to tracklist".

### Settings

A page reached from the sidebar gear. Content is a 640px column under the h1 (24 below), made of cards.
- **Cards:** the settings group fill, r12, 32 apart. Dark has no border. Light keeps the hairline. Group headers are 17/22 600 in the text colour, 12 below.
- **Rows:** 52px, padding 0 16, gap 16, a 22px icon, 15px text, value and chevron. The value is 15px secondary, tabular. The chevron is 16px, secondary. Separators span the full width of the card.
- **Account card:** a 76px row with a 52px initial circle, the username 17/22 600 and the role 13/18 secondary (desktop: `host · role`, for example "coral.home:7124 · Admin", or "This computer · Admin"), leading to Account. Under it, Sessions with its count, then "Hidden from recommendations".
  - Desktop: a **Library** row under the account row (the computer or server glyph, the value "This computer" or the server's host and port, a ⌄). It opens a menu with the checkmark column: "This computer", "A Coral server". See "This computer".
  - The circle is `#FF6B5E` with `#10141A` text 22/600 (light `#7C403C` with white).
- **Server (admins only):** Music folders (count), Sound analysis ("N at once"), Manage artists, then Shared links (count, a link glyph).
- **App:** Appearance as an inline segmented control (Match system / Light / Dark), then Streaming quality with a value ("Original") and a ⌄ (gap 8) that opens a menu: Original, 320 kbps, 256 kbps, 192 kbps, 128 kbps. There's one quality, since big screens have no Wi-Fi/mobile split. No Equalizer, and no Downloads on web.
- **Now playing:** after App. A card with one row and no icon, in the iOS app's words: "Time" with a value and ⌄ (a menu: "Remaining" with "-3:36", "Total" with "5:08"; Remaining by default) and the footer "The time at the end of the seek bar." A click on that time in the player switches it too. Kept in this browser (desktop: on this computer). Titles need no choice here: they wrap onto two lines.
- **Key and BPM:** after Now playing, before Last.fm. A card with no icons: "Show key" (switch), "Key notation" with a value and ⌄ (a menu: "Camelot" with "8A", "Traditional" with "A minor"; Camelot by default), "Show BPM" (switch). Both switches are off by default. Kept in this browser (desktop: on this computer, with the other display settings). The notation also orders the key in Track details.
  - From 768 wide a switch is 40×24 with a 20px white knob, on web and desktop. On phones it has the size of iOS, 51×31.
  - Desktop: each switch is a whole 52px row (the row hover on hover) with a 40×24 switch at its right end: r12, the Slider track fill off and the brand coral on, a 20px white knob. Keyboard focus shows a 2px ring, 2 out. Space toggles it.
- **Last.fm:** after Key and BPM, before About. Header "Last.fm". One card in the GPU card's layout (padding 16): the title 17/600 with a 32px small pill at the right, then one 15px secondary line 8 below. Hidden when the server has no Last.fm key.
  - "Not connected", "Coral can send the tracks you play to Last.fm.", "Connect". Connect opens Last.fm's page in a new tab (desktop: in the browser).
  - "Waiting for Last.fm", "Allow Coral on the Last.fm page.", "Cancel". Last.fm can't be reached: "Not connected" with "Couldn’t reach Last.fm. Try again." in the error colour.
  - Connected: a check in the brand text colour before the Last.fm name, "Coral sends the tracks you play to Last.fm.", "Disconnect".
  - The offer, once after connecting, under a hairline as wide as the card: "Send the last 14 days" 17/600 with the small pills "Skip" and "Send" (12 apart), then "86 plays. Last.fm shows a play twice if another app sent it too." It goes after either answer. No plays: no offer.
  - Last.fm no longer accepts the connection: "No longer connected", "Connect again to send your plays." in the error colour, "Connect".
  - Desktop, server not answering: the card stays in place at .4.
- **About:** after Last.fm. A card with two 52px rows, "App" and "Server", labels 15/600 with no icons, as the Account page's Username / Role card. The value is 15px secondary, tabular: "0.2.0 · 4e4eeea · 16 Dec 2026" (the version, the short commit and the commit's date, "d MMM yyyy" with an English short month). The text can be selected and copied. There is no copy button.
  - Desktop shows the server it is connected to. Its host is already in the Account row.
  - The app and the server can be at different commits. Both show, with no warning.
  - A build without git shows the version alone ("0.2.0").
  - When the newest Coral release is newer than the server, a line shows under the About card: "Server update available: 1.1.0". It is the card footer style (13/18, 8 under the card) in the brand text colour. Loading and error states show no line. Desktop with the built-in server shows no line: the Updates group covers it.
- **Updates (desktop):** after About, before Sign out. Header "Updates". One card in the GPU card's layout (padding 16): the title 17/600 with a 32px small pill at the right (an 18px spinner while checking), the 8px bar in the brand colour while downloading (12 under the title), one 15px line 8 below (secondary, or the error colour when something failed), and what is new: "Features", then "Bug fixes", each a 13/600 secondary label 16 below, then that section's items from the release notes 15/22 with bullets, at most 8. An item for one system ("**Windows:** Added …") shows only there, without the system's name. Notes without these headings show one list, "What’s new".
  - Not checked yet: "Coral 2.1.0", "Last checked today at 09:12." ("Last checked 21 Dec.", no line when never), "Check now". Checking: "Checking for updates…" and the spinner. Up to date: a check in the brand text colour before the title, "Coral is up to date.", "Check now".
  - Available: "Coral 2.2.0 is available", "112 MB to download.", what is new, "Download". Downloading: "Downloading Coral 2.2.0", the bar, "41% · 46 MB of 112 MB" tabular, "Cancel". Ready: "Coral 2.2.0 is ready", "Restart Coral to finish the update.", "Restart" (the only accent small pill: the playing cover's accent, coral when nothing plays).
  - Failed, in the error colour, with "Try again": "Couldn’t check for updates." / "The download stopped. Try again." / "The files were damaged. Try again." / "This computer is out of space." / "The update didn’t install. Try again."
  - Can't update here: "Coral can’t update itself in this folder." (a read-only folder, an AppImage owned by root) or "Move Coral to Applications, then open it again." (a Mac app run from Downloads), with "Open release", which opens the release page.
  - The server is too old for the new app: "Update your server to 2.2 first.", what is new, no pill.
  - Debug builds, checkouts and try copies: "This copy of Coral doesn’t update itself." No pill.
  - Coral looks once a day by itself (unless `UpdateCheck.Enabled` is false; the button still works) and never downloads, installs or restarts without a click. After the restart the queue and position are back, paused, as after any quit.
  - The Server row while it loads: empty, and the row keeps its height. It can't be reached: "Offline". An older server with no version answer: "Older version". Any other error: "Unknown".
- **Sign out:** the card button.
- **Desktop, server not answering:** Settings opens at once and never shows the page error. Library, App, Now playing, Key and BPM, About › App, Updates and Sign out work as always. The account row (the name, and the host with no role), Sessions and the Server card (when the user was an admin at sign-in) stay in place, disabled at .4, with no values. They load and light up by themselves when the server answers. Sign out then sends nothing to the server.
- **Narrow Appearance:** the segments keep their size. Below 768 the row reads "Appearance › Match system" and opens an Appearance page as on iOS: two light/dark previews, then a "Match system" toggle with the footer "Follows your device’s light and dark setting." No settings text below 13px.
- **Account page:** an 88px initial circle (the letter 34/600) with the name 22/700 and the role 15px secondary, gap 24. Then a Username / Role card with no icons, labels 15/600, separators full width. Then "Change password": a card with three fields (Current, New, Repeat new) and a right-aligned "Change password" pill, disabled until all three are filled and New matches Repeat.
  - The password card has padding 16. Its three 44px fields are 12 apart, each with an inset 1px hairline.
- **Sessions page:** "This browser" ("This computer" on desktop) with a Rename pill, then "Other sessions": 64px rows with the device, a "kind · last seen" line, a small Sign out pill, and a last row "Sign out all other sessions".
  - Each group has a 17/600 header. Row: the name 15/20, the line 13/18 tabular secondary ("Web · Active now", "iOS · 2 hours ago").
  - Session rows show device names as Play on does (for example "iPhone 17 Pro", "saturn").
  - "Sign out all other sessions" is a 52px row, centred 15/600 in the brand text colour.
- **Rename this device:** the Rename pill opens the dialog "Rename this browser" / "Rename this computer": the name field (prefilled, focused), the footnote "Your other devices show this name in Play on.", and Cancel / Save. Save calls `PATCH /api/devices/{id}`. An empty name restores the system default.
  - The dialog is 420 wide, top 260. The footnote is 13/18 secondary, 8 under the field.
  - Rename fails: the dialog stays open and "Couldn’t rename this browser. Try again." ("this computer" on desktop) replaces the footnote, in the error colour.
- **Music folders page:** a card with a row for each folder (path, count or the scan: "Waiting to scan", "Scanning · 12,400 files found", "Scanning · n of m", and a chevron), then the row "Add a music folder" (a plus), which opens the wizard (see "Adding music"). Then a card with "Scan all folders now". Sound analysis follows the iOS Sound analysis page in the same column.
  - A click on a folder opens the 540 dialog "Music folder": the path 15px secondary with an 18px folder (a long one as in "Adding music"), "Albums without a name" with the wizard's two choices, Cancel / Save. Save is off until the choice changes. The row then shows the scan. An error stays in the dialog, above the buttons.
  - **Remove folder:** text alone, 15/600 in the error colour, at the left of "Music folder"’s buttons. Up to 480 wide it has its own line above them.
  - It opens the 420 dialog "Remove this folder?": the path as in "Music folder", then "596 tracks and 31 albums leave Coral. In playlists the tracks stay, greyed out. The files stay on the disk.", 12 below it "Everything comes back when you add the folder again.", Cancel / Remove (destructive). The albums are those with no track in another folder. A folder with no tracks shows only the files sentence. Remove is off until the numbers are there. Cancel and Esc go back to "Music folder". An error stays in the dialog, above the buttons.
  - Meanwhile the row reads "Removing", has no chevron and is no button. It goes when the folder is out.
  - Rows are at least 52 tall with the path 15px. "Scan all folders now" is a 52px row, centred 15/600 in the brand text colour.
- **Shared links page (web, admins only):** a card with a row for each link that works, the newest first, with no line under the title. Rows are at least 76 tall: the 40px cover, the album 15/20, the artists, then "No expiry" or "Ends 6 Jan" and " · Downloads" (it wraps on phones). A click opens the Share album dialog. At the right a small glass link circle ("Copy link") and the small pill "Disable", 8 apart. No links: "To share an album, open its menu and choose “Share album”."
- **Sound analysis time left:** while tracks are analysed, one 15px secondary line under the bar, 8 below it: "About 2 h 45 min left" (the total length format: "About 39 min left", "About 2 h left"). The server sends it from the speed of the last 10 minutes. No line until it knows.
- **GPU** (admins only, Sound analysis page): a group under "Tracks at once", shown only when the server has an NVIDIA GPU the GPU files can use, or is a Mac with Apple Silicon. Header "GPU". One card in the Sound analysis progress style (padding 16): the GPU's name 17/600 with a small glass pill at the right (32 tall), then one 15px secondary line 8 below.
  - Available: "Download 2 GB of files to use it." (the pinned download size) and "Download", which opens Files to download.
  - Downloading: "Downloading: cuBLAS" 15px in the text colour, the 8px bar (the coral fill) 8 below, then "41% · 352 MB of 839 MB · File 3 of 5" tabular. "Cancel".
  - Restart needed: "Restart Coral to use it." In use: a check in the brand text colour before the name, "Analysis runs on this GPU." Not used: "Coral can’t use this GPU. Analysis runs on the CPU." All three have "Remove".
  - Failed, in the error colour, with "Try again": "The download stopped. Try again." / "The files were damaged. Try again." / "The server is out of space."
  - Driver too old: "Update the NVIDIA driver to version 580 or newer." No pill. Removed, waiting for a restart: "Restart Coral to remove the files." No pill.
  - Footer while available, downloading or failed: "Analysis is about 2 times faster on the GPU. The files come from NVIDIA and Microsoft."
  - A Mac with Apple Silicon (`builtIn`): the chip's name ("Apple M1 Pro"). In use: the check and "Analysis runs on this GPU." Not used: "Coral can’t use this GPU. Analysis runs on the CPU." No pill and no footer: there are no files.
  - Remove opens the 420 dialog "Remove the files?", "Analysis runs on the CPU after Coral restarts.", Cancel / Remove (destructive).
- **Files to download:** a dialog 520 wide, top 120 (24 below 768). "Coral downloads these files from their owners." Then a list in the Pill fill, r12, padding 0 16, rows 12 above and below with hairlines between: the title 15/600 and the size 15px secondary at the right, what it does 13/18 secondary, then "Owner · source" 13/18 secondary. The list scrolls inside the dialog. Cancel / Download.
- **GPU offer:** after music folders are added, once the wizard is closed, when the folder has more than 1,000 audio files and the server has a usable NVIDIA GPU with no GPU files, the scan waits and the 420 dialog asks once:
  - "Use your GPU?" "Coral can scan your library faster with your GPU. This needs 2 GB of space. Coral must restart once." No / Yes. No scans on the CPU and never asks again.
  - No, Cancel and the download's Cancel are answers: only their buttons give them. Esc and a click outside do nothing in the offer, its Files to download and the download.
  - Yes opens Files to download. Cancel there counts as No.
  - Downloading: the 520 dialog titled "GPU", "Downloading: cuBLAS" 15/600, the 8px bar 12 below, then "41% · 352 MB of 839 MB" and "File 3 of 5" 15px secondary, tabular. Cancel only (counts as No).
  - "Restart Coral": "The download is done. Restart Coral to start the scan." Restart alone. While it restarts the button is busy and the text reads "Coral is restarting. The scan starts after that." The dialog closes when Coral answers again. After 60 s without an answer: "Start Coral again to finish." with OK. On desktop with the library on this computer, the app itself closes and opens again with its music paused. A copy that can't do that (a development build) says "Start Coral again to finish." at once.
  - "Download failed": "Coral scans your library on the CPU." OK.
  - While a folder's scan still waits (the page was closed or reloaded with the dialog open), the dialog shows again on any page for admins, at the step the server is at.
- **Hidden from recommendations:** the row (circle-slash glyph, count, chevron) opens a page with the h1 (12 below), then 15/22 secondary "These tracks don’t appear in More like this, radio or playlist suggestions." (24 below), then a card of 64px rows, newest first: 40px cover (r4), title 15/20, "Artist · Album" 13/18 secondary, and a small "Recommend again" pill. A row leaves the list at once and the toast shows.
  - Rows have padding 0 16 and gap 16. The title and the detail are each on one line with "…". Separators span the full width.
  - Empty: the h1, then "To hide a track, open its menu and choose “Don’t recommend this track”." 15/22 secondary. The Settings row shows no count.
  - Failed load (desktop): the h1, then "Couldn’t load your hidden tracks." 13/18 secondary.
  - Toasts, with the track's cover: hiding reads "Hidden from recommendations" with Undo. Recommending again (menu or Settings) reads "Recommended again" with Undo. The track leaves More like this at once, and autoplay items of it that haven't played yet leave the queue.
  - Narrow: the menu item sits at the same place in the narrow menu. The page follows the same column.
- **Manage artists** (admin only):
  - Header: the 34/700 title "Manage artists", no button. Under it, 15/22 secondary: "Coral found artists you can merge."
  - Cards: 640 wide, the Settings card style. Sections are 48px apart. Rows inside a card touch.
  - **Different spellings for the same artist:** a 17/600 heading, no count. One 56px row per group (separators full width): the names (most releases first) joined with " · ", under them "5 releases". On the right **Keep apart** (a quiet text button) and **Merge** (a small pill that opens the Merge dialog). The card ends with a 48px row "+ Merge other artists…" (15/600, plus icon, gap 12, hairline above) that opens the merge wizard with nothing ticked. With no spelling suggestions, the card holds only this row.
    - Row text: the names 15px in the text colour, the second line 13px secondary. Keep apart is 13/600 secondary text. The + rows use the brand text colour (`#FF8A7F` dark, `#7C403C` light) for the glyph and label.
  - **Frequent collaborators:** the same rows for names the indexer splits ("Pola & Bryson"), with "Credited together on 84 tracks" under them, most first. **Keep apart** and **Merge** (opens the Make one artist dialog). The card ends with a "+ Make one artist…" row, styled like "+ Merge other artists…", which opens the Make one artist dialog with an empty name. The section always shows.
  - **Merged artists:** every merge and make-one-artist together, newest first, showing the latest 3. Row: the kept name, "From <other names, joined with and> · 5 Dec", and **Undo** (unmerges, or splits again). Under the card, left: "N groups kept apart · **Show**" ("1 group kept apart"; a group can hold 2 or more names). Right: **Show all N** when there are more than 3. Both expand in place and change to **Hide** / **Show fewer**. Show adds a "Kept apart" card (17/600 heading) below with the same rows (the names joined with " · ", the date, Undo, which returns the group to its suggestions list).
    - Undo, Show, Hide, Show all N and Show fewer are 13/600 in the brand text colour. "N groups kept apart" is 13px secondary.
  - With no suggestions in a list, its card holds only its + row. With none in either, the intro reads "No artists to merge."
  - Toasts: "Merged into X", "X is one artist", "Kept apart: <names>", each with Undo.
- **Merge wizard:** a dialog, 520px, top about 120, with "Step N of 3" (13/600 secondary) above each title. Opened from "Merge with…" in an artist's menu, with that artist ticked, and from "+ Merge other artists…", with nothing ticked. The search field is the dialog text field with its focus ring.
  1. **Choose artists to merge:** "Search for artists. Tick the ones to merge." A search field, then up to 8 results: checkbox, person tile, name, release count. Ticked artists stay ticked when the search changes. Footer left: "N artists chosen" (13px secondary). Cancel / Next. Next is disabled until two are ticked.
     - Result rows are 52 tall: the browser's own 18px checkbox, tinted with the accent (desktop draws its own 20px box), a 36px round person tile, the name 15px, and the count 13px secondary at the right.
  2. **Choose the name to keep:** "The merged artist gets this name." Radios with release counts. The name with the most releases is preselected. Back / Next.
     - Rows are 44 tall with the browser's own 18px radio, tinted with the accent (desktop draws its own 20px radio). Hover is the Row hover fill. The selected row has the Pill fill at r8.
  3. **Merge into <name>:** "M of N releases will change artist." Two groups, each newest first, under 13/600 secondary labels: "Changes artist" (title; "2022 · Single · 1 track"; on the right "<old name> → <kept name>" in 13px secondary) then "No change · N" (the rest, nothing on the right). Rows have a hairline between them. The list scrolls inside the dialog (max 400px). Back / Merge.
  - After Merge: the dialog closes, the toast "Merged into <name>" with Undo shows, and the merge is listed under Merged artists.
- **Make one artist dialog** ("Make Pola & Bryson one artist"), the 420 dialog: a Name field (the label "Name" 13/600 above a 44px field), prefilled with the tag's spelling and editable. A checked box "Also merge “Pola and Bryson”" (15px label, with "Same duo, spelled differently · 1 release" in 13px secondary under it) when another spelling exists. Then "84 tracks move to Pola & Bryson. Pola and Bryson keep their solo tracks." Cancel / Make one artist (accent). Toast: "Pola & Bryson is one artist" with Undo.
- **Make one artist by name** uses the same dialog without the count or the Also merge box. The title is "Make one artist" while the name is empty and "Make <name> one artist" once typed. The body reads "Tracks tagged “<name>” will show as one artist.", and is hidden while the name is empty. Make one artist is disabled while the name is empty. If no tags contain the name, the field shows "No tracks have an artist tag containing “<name>”." in the error colour, and nothing is saved.
- **Merge dialog** ("Merge 3 artists"), the 420 dialog: "Keep the name" (13/600 label) radio rows (the wizard's radio rows), each with its release count, the one with the most releases selected first. Then "All 5 releases move to L-Side. You can undo this in Manage artists." Cancel / Merge (accent).
- **After merging:** links to a merged-away artist open the kept one. Merges are per server, so every client shows the result after a refresh. The kept artist's `releaseCount` counts the releases of all merged artists together, from the server. iOS has no merge controls. There, merged artists and never-split names show as one artist everywhere.

### Play on

Web and desktop alike. The contract is `docs/plans/remote-control-api.md`.
- **Play on control:** a 36px icon button (screen and speaker glyph, 20px, secondary colour), first in the player bar's right group, before Up next.
  - While another device plays, it becomes a 32px pill: the device's kind glyph (16px) and its name, 13/600 in the playing track's accent text, on the pill background. The pill: padding 0 12, full radius, gap 8, the Pill fill with no edge, one line.
  - Its label is "Play on, playing on <device>".
  - It stays at tablet width.
- **Device menu:** the menu surface, 280px wide, right-aligned to the control, its bottom 8px above the control.
  - Rows: 44px, padding 0 12, r8, gap 12. A 22px kind glyph (browser, computer, phone, tablet) in the secondary colour, and the name 15/20 in the text colour.
  - Order: this device first, then the active device, then the other online devices by `lastActiveAt`, newest first. Web and desktop have no platform output picker, so nothing follows.
  - Active device: the glyph, name and an 18px ✓ at the right end take the accent text colour.
  - Volume row: only where the player bar has no volume slider (below 1024), so there is always one slider. The desktop app on "Use this computer" has no Play on, so its player bar keeps the slider at every width. If the active device supports volume, the row sits under it: 32 tall, padding 0 12 4 12 (the speaker glyph lines up with the device glyphs), gap 12, a 16px speaker glyph in the secondary colour, then a 4px slider (r2, the Slider track, the filled part in the text colour). It's the active device's volume (SetVolume). The iPhone has none.
  - Offline devices and remote-only devices (`canPlay` false) are not listed. There are no greyed or "Offline" rows. A device that goes offline drops out of the open menu.
  - No other devices online: after "This browser" / "This computer" (checked, with its volume row below 1024) comes the menu separator, then "Open Coral on another device to play there." It is 13/18 secondary text, not interactive, padding 8 12 12, so it uses the whole menu width.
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
  - **Playing device went offline** (after the 20 s grace): "<device> went offline" / "Continue here from where it stopped.", with a "Play here" button. It stays until Play here, until anything plays, until the device comes back, or until Esc dismisses it. Clicking its body does nothing. The player bar shows paused, and its Play also resumes here.
  - **Server gone while another device plays (desktop):** "Can’t reach your Coral server", with the cloud-slash glyph, title only. The player bar shows paused, and nothing starts here by itself. When the server is back:
    - The device still plays: it is shown and controlled as before.
    - It doesn't: it carries on from where it stopped, with no banner. That takes 5 s, in case it is still playing.
    - It couldn't, the server was gone for more than 10 minutes, or the server never restarted (only this computer lost it, and the music there ended since): "<device> stopped playing", title only, with a "Resume playback" button that plays there. It stays like the one above.
    - It isn't back: the "went offline" banner above. If it comes back later, it carries on.
    - Once music plays on this computer, the other device is forgotten.
  - **Timeout:** "Couldn’t play on <device>" / "It didn’t respond. Check that Coral is open there."
  - **Any other transfer failure** (other than Timeout, and NeedsUserGesture from a device that isn't a browser): "Couldn’t play on <device>" / "The music stayed on this browser." ("this computer" on desktop). If the music was playing on a third device, the line reads "The music stayed on <that device>." If nothing was playing anywhere (for example a pick from the can't-play banner), the banner is the title only.
  - **NeedsUserGesture** (browsers only; from any other device it uses the line above, or "Couldn’t play this on <device>" for a whole request): "Couldn’t play on <browser name>" / "Click in the Coral tab there, then try again." The same copy shows when a Play, PlayTracks or other command reaches a tab nobody has clicked, and that tab reports a NeedsUserGesture problem. It never falls through to "Nothing here is downloaded".
  - **Nothing playable** (trackId null): NotDownloaded reads "Nothing here is downloaded on <device>" / "Download it there, then try again." Any other reason except NeedsUserGesture reads "Couldn’t play this on <device>", title only.
  - **One track couldn’t play** (a problem with a trackId, alone within 10 s): "“<title>” couldn’t play on <device>" / "Skipped to the next track." It's the same for every reason. The title follows the banner's long-title rule. If the track isn't in the queue this client knows, the line reads "A track couldn’t play on <device>" without quotes, with the same second line.
  - Several per-track problems in a row collapse into one: "Some tracks couldn’t play on <device>".
- **Contrast on art:** wherever the device pill sits over cover art, its glass fill is rgba(10,12,16,.82) in every state, so the accent text keeps 4.5:1 over bright covers. That's the narrow (<768) Now playing top bar on web. On that dark glass the pill's text and glyph use the dark scheme's accent text, hsl(h 85% 85%), in both themes, as iOS does and like the fixed-light round buttons beside it. Those round buttons (collapse, ···) take a rgba(10,12,16,.55) fill on art, so their #F4F6F8 glyphs keep at least 3:1 over a white cover. In the desktop player bar the pill sits on the bar's own surface.
- **Desktop's built-in server** ("This computer"): no other device can connect, so the player bar has no Play on control. Remotes never see it. Desktop on a Coral server that runs on the same data folder keeps Play on.

### Track radio

- **Start radio** in the track menu replaces the queue with the track, then up to 50 similar tracks, and plays the track. Nothing is saved.
- **Playing from:** the title tooltip reads "Playing from <track title> radio". A radio has no page, so the title opens the playing track's album. Pages show Play while a radio plays.
- **Radio can't start:** the toast with the track's cover, no action. No similar tracks (404): "No similar tracks yet". Sound analysis unavailable (503) or another error: "Can’t start radio. Try again.". The queue stays as it was.

### Tag editor

Admins only. "Edit tags" in the track, album, playlist and pick menus opens one dialog (920 wide on mouse layouts, 1160 for several files, the full width on narrow): the cover, "Edit tags" over the title, the artist and "13 files" under it, then **Fill from filename** and **Tag to filename**. The body scrolls; the buttons stay.

- **Buttons:** "Save to" (Files · Only Coral) at the left, then Cancel and "Save". Save is on only when something would change. "Save to" is remembered per user, Web and Desktop alike; the first time it is Files. Save closes the editor at once. A save of more than a second then shows "Saving · 38 of 200" with a bar in a toast. When the whole save fails, the editor opens again with everything typed, and says why above the buttons. For a rename the editor stays until it is done, with "Saving · 38 of 200" in the place of "Save to".
- **Fields:** every field Coral stores has its place, also when empty: Album, Album artist, Year, Genre, Label, Catalogue number, Total tracks, Disc number, Total discs, UPC, Compilation (a check box, half ticked when the files differ) and Comment; for one file also Title, Artist, Track number, Key, BPM and ISRC, for several a table of tracks (#, Title, Artist, Key, BPM, ISRC). Names sit small above dense fields. Fields that differ read "Different values". A changed field gets a light edge, never red. Year shows and saves the whole tag ("2021-05-14").
- **Track number and total are two plain numbers**, also when the file stores them as "1/12".
- Next to Artist, small square pills show the guests and remixers Coral reads ("Guest …", "Remixer …"), from the server, so they show what Save gives.
- **In the track table** Ctrl ↑ and Ctrl ↓ (⌘ on macOS) go to the same column of the next track. A line under the table says so.
- **Other tags:** every other tag with room for its value, long text in a field of several lines, then "Add tag" (Name, Value). Under it "Data from other apps", closed until clicked: only the names of what other apps keep in the files (Serato's markers). It can't be edited.
- **Fill from filename** opens over the fields and fills them while the user types. First Find in filename and Replace with (a + adds a row), then the template with curly braces and its Templates menu (Recent, the user's own, then Ready-made), then Case: As is, Title Case, Sentence case, lower, UPPER. Coral picks the template that fits the most names until the user types one. One file shows "Filename" and "Becomes"; for several the track table comes first, each row with its cleaned-up filename, and "No match" when the template doesn't fit. "01" fills in 1. What the user typed stays. "Undo fill" takes the filled values back, "Done" keeps them; Save is the editor's own.
- **Optional tags in a template:** a `?` after the name. `{track? - }` is "01 - ", or nothing without a track number. A folder with only optional tags is left out when they are empty. Tag to filename, Fill from filename and Convert read the same templates.
- **Tag to filename** takes the place of the fields: the template, then every file's new name with "Now 01_old.flac" under it. "Back" and "Rename 13 files" replace the editor's buttons, and "Save to" goes. The open one of the two buttons has an accent edge.
  - A file that keeps its name says why under it, in the error colour: "Title is empty", "Another file is named …", "Windows cannot use the name …", "The new name is too long", "Coral cannot reach the new folder". "Same name" when the name does not change. What is wrong with the template shows under it, and then there is no list.
  - **Folders:** a / or \ in the template starts a folder in the music folder. The list then has a heading for each folder (a folder icon 16, 14/20 semibold, 20 above it), with the files that are in it afterwards. A file that stays is under the folder it is in now. Without a folder in the template there are no headings.
  - Above the list, when files move: "The files move to this folder, with everything else in the old one." ("these folders"; "the old ones" for two or more). The part after the comma is there only when every old album folder goes whole and has other files. CD1 and CD2 count as their album's folder. What stays behind is named in "1 file not renamed", but never a system's own file (.DS_Store, Thumbs.db, desktop.ini).
  - "Templates" has "Album folder" here, and the user's recent templates with folders. Fill from filename has neither.
  - With typed values: "Your changes are not saved. New names use the saved tags." They stay in the editor after the rename.
  - The toast is "Renamed 13 files." with Undo. Files that fail open "1 file not renamed" with their reasons.
  - An error of the rename shows above the buttons, as a save's does. Desktop: the check's too, and with the editor closed or behind a question it is a toast.
- **Closing with changes** asks "Discard your changes?": Keep editing or Discard.
- **The cover:** a click on the cover, on the album page or in the editor, shows it large, up to 760 wide, under the album's title. Everyone can look; admins get "Replace" ("Add cover" when there is none) and "Remove" under it. A click on the cover, a drop anywhere in the window and a paste take a new picture. A picture held over a cover rings it in the accent; in the large view it also darkens and says "Drop it here".
  - Before saving: the new cover (or the no-cover tile), "1000 × 1000 · 276 KB" or "The cover will be removed.", "Undo", then "Save to" (Files · Folder · Only Coral), Cancel and "Save cover". Folder shows only when the album is alone in its folder.
  - A cover is for the whole album. With fewer of its tracks open in the editor, a line under the title says "This cover is for all 13 tracks." With tracks of several albums open, the editor's cover can't be clicked.
  - Errors show under the cover, in the dialog: "This file is not a picture." The toast after a save: "Saved the cover." with Undo.
  - Desktop: the cover opens in the editor's place, and closing it goes back to the editor. The dialog is at least 600 wide, so in a low window only the picture gets smaller. While a save runs, the spinner takes the label's place in "Save cover", and the dialog stays until the answer. The system's file picker is titled "Choose a picture". Linux has no drop (Avalonia offers none there).
- **After a save:** the toast "Saved 13 files." with Undo. A file in use counts as saved, with no message. Files that can't be saved open "1 file not saved": "12 files saved.", then each file with its reason and "Save in Coral", then Done. When "Save in Coral" fails, the file's line says why.

### Offline on the web

Web has no Downloads, so it has no offline mode. It shows the "Can’t reach the server" card. Desktop with a server on another machine has the offline mode in "Offline on desktop".

## Motion

- **Track change:** applies to the Up next panel and the full Now playing view. The cover crossfades over 240 ms ease-out. Title and artist go out in 120 ms and come in over 180 ms. The Wash and accent move over 400 ms ease-in-out. Up next overlaps the change. This applies to Next, Previous, autoplay and More like this clicks. With reduced motion, everything swaps at once.
- **Toasts:** on the web 8 seconds with an action, 4 without. On desktop 4 with an action or a second line, 2.5 without. Hover or keyboard focus holds them.
- **Title tooltip:** shows after 500 ms of hover, or at once on keyboard focus. Hides on leave, blur or click.
- **Loading states** show only after 300 ms.
- **Skeletons** have no shimmer.

## Desktop

### Window

- The first time, the window opens at 1440×900, centred. After that it opens with the size, the place and the maximized state it had when it closed. If its top strip is no longer on a screen, it opens in the middle of the main one. It is never below 768×640. Under 1024 wide it uses the tablet layout (see "Tablet window"). On a smaller screen it shrinks to the work area. The system draws the corners, edge and shadow. The sidebar keeps its right hairline.
- **Zoom:** Ctrl + and Ctrl − (⌘ on macOS) zoom the whole app in steps of 80, 90, 100, 110, 125, 150, 175 and 200 %, and Ctrl 0 goes back to 100 %. Every window, dialog, menu and tooltip follows, and the app remembers it. A toast shows the step ("125 %"). Widths and heights in these rules are the app's own units, so at 150 % a 1200 wide window uses the tablet layout. The layout is never below 768×640: the window's minimum is that times the zoom. Zoom In stops at the largest step the screen's work area holds, with the toast "150 %. That is the most this screen can hold." A smaller screen shows that step and keeps the user's choice for a larger one. macOS has View › Actual Size, Zoom In and Zoom Out.
- macOS and Windows set `ExtendClientAreaToDecorationsHint=true`, so the content runs under the title bar.
- **macOS:** `TransparencyLevelHint=AcrylicBlur` (native blur, the sidebar material) shows behind the sidebar only. It follows the light or dark theme, and looks the same when the window loses focus. Windows say their colours are sRGB, so they match the web app on every screen. The content area paints the solid ground. Sidebar tint `rgba(22,26,32,.66)` dark, `rgba(236,240,244,.60)` light. The traffic lights take the sidebar's top 52px.
  - Traffic lights: three 12px circles, gap 8, at left 20 and top 20, over the sidebar. Colours `#FF5F57`, `#FEBC2E`, `#28C840`, each with an inset .5px `rgba(0,0,0,.2)` edge.
- **Windows 11:** `Mica` behind the sidebar, tint `rgba(15,19,24,.80)` / `rgba(227,233,239,.80)`. The sidebar's top padding is 44px.
  - Caption buttons: three 46×32 buttons flush at the top right, no gap and no fill at rest. Glyphs are 16px, stroke 1.25, in the text colour: minimize is a line, maximize an 11px square with r1.5, close an ×. Hover fills the button with `rgba(255,255,255,.10)` dark or `rgba(17,24,33,.08)` light, and the glyph turns the text colour. Close on hover is `#C42B1C` with a white glyph. Pressed looks the same as hover.
  - A double-click on the top strip maximizes the window, as on Windows.
- **Closing on macOS:** the red button and ⌘W close the window, and Coral and its music go on. A click on the Dock icon or Window › Coral brings the window back as it was. In full screen the window leaves full screen first. The mini player's red button goes to the full window. Only Quit Coral (⌘Q, or Quit in the Dock) ends Coral. On Windows and Linux closing the window ends Coral.
- **Linux:** the system's own title bar and buttons, since each desktop draws its own. Coral asks for a title bar in its own theme (Settings › Appearance). GNOME 44 and newer don't offer that: there it follows the system's theme. The AppImage adds Coral and its icon to the user's app list. The sidebar's top padding is 24.
- **Linux, or no blur available:** a solid sidebar (`rgba(255,255,255,.025)` over the ground, or `#EAEFF4` light).
- The system blurs behind the sidebar. The app sets only the tint.
- **Top bar and the Up next panel header:** the panel's header row lines up with the page's back/forward row. Same top inset, with the row's centre on the same line.
  - On Windows the whole top bar moves below the caption strip. The top bar is 92 px tall (28 px more than macOS's 64): the back/forward row and the panel header both centre at y=60, with the header's top at 40 (8 px below the caption buttons) and the back/forward buttons at 42–78. The header's top is at least 8 px below the caption buttons' bottom edge. The strip above the bar stays draggable, with the page background.
  - macOS keeps the top bar at 0, so both centre at y=32 and the header's top is 12.
  - The rows below the header move down by the same amount. Web has no caption buttons, so its top bar stays as it is.
- **Tooltips:** every tooltip has the title tooltip's look (padding 8 12, r8, 13/18 in the text colour, the menu surface and edge), with no shadow, since the system clips it.
- **Scrollbars:** the system's overlay scrollbar, which shows while scrolling and on hover, on every scrolling area, the sidebar list too.
- **Dialog buttons:** primary first on Windows (see "Dialogs").
- **Touch screens (Windows):** press-and-hold, Windows' own right-click gesture, opens the same anchored menu at the finger, like right-click.
- **Mouse side buttons:** back and forward go back and forward, like the top bar's buttons. They do nothing while a dialog is open. With a menu open, a press closes the menu.
- **Taskbar preview** (Windows): Previous, Play/Pause and Next sit under the preview of the full window or the mini player, with the tooltips "Previous track", "Play" or "Pause", and "Next track". They act as the player bar's buttons and are greyed when nothing is loaded. The glyphs are Coral's own, white on a dark taskbar and #1A1A1A on a light one.
- **System artwork** (Windows SMTC thumbnail, macOS Now Playing): a release with no cover uses the flat iOS image, a #2A3039 → #1A1F26 vertical gradient with the note at 36% of the width in #9AA3AE.

### Menu bar (macOS)

The Mac's own menu bar, with every menu also while the window is closed. Only macOS has it.

| Menu | Items |
|---|---|
| Coral | About Coral (the system's About window, with the full version: 2.1.0-beta.2), Check for Updates…, Settings… ⌘,, Services, Hide Coral ⌘H, Hide Others ⌥⌘H, Show All, Quit Coral ⌘Q |
| File | New Playlist ⌘N, Add Music Folder…, Downloads (only with a server on another machine), Close Window ⌘W |
| Edit | Undo ⌘Z, Redo ⇧⌘Z, Cut ⌘X, Copy ⌘C, Paste ⌘V, Select All ⌘A, Find ⌘F (the search field, its text selected), Quick Search ⌘K |
| View | Home ⌘1, Artists ⌘2, Albums ⌘3, Playlists ⌘4, Up Next ⌥⌘U (✓ while open), Enter or Exit Full Screen ⌃⌘F |
| Controls | Play or Pause (Space), Next ⌘→, Previous ⌘←, Go to Current Track ⌘L (its album), Increase and Decrease Volume ⌘↑ ⌘↓ (steps of 10), Shuffle, Repeat (Off, All, One), Play On (the devices; hidden for the library on this computer) |
| Window | Minimize ⌘M, Zoom, Mini Player ⇧⌘M, Coral ⌘0, Bring All to Front |

- Titles use the Mac's capitals ("New Playlist") and its "…" on items that ask for more or open Settings.
- Add Music Folder… opens the wizard over the page the user is on.
- Items that can't work are grey: library items while signed out or with a dialog open, player items with no track, New Playlist and Add Music Folder… while offline.
- A command that needs the window (a page, a dialog, search) opens it first.
- **While the user types,** Space and ⌘ with an arrow belong to the text field, so their menu items show no shortcut. In a dialog, a menu and the mini player, Space presses the focused button.
- Check for Updates… opens Settings, where Updates shows the answer.

### Tablet window

From 768 to 1023 wide the desktop uses "Tablet (834 wide)". At 1024 and wider it looks as above, with the rail also when the sidebar is pulled in. The limit is in the app's own units, so it is the same at any display scaling. The layout switches while the window is resized or snapped, both ways. The page, its scroll position, the search text and an open Up next panel stay. A focused search field hands focus and the caret to the other field.
- **Rail top:** the rail keeps the sidebar's top inset: 52 on macOS, 44 on Windows, 24 on Linux. Then the 36px logo, 4 above and 16 below. The logo is a drag area. Windows' caption buttons stay at the top right, over the content.
- **Rail width on macOS:** 88 instead of 76, so the traffic lights, which end at x 70, have room. They don't zoom, so it stays at least 88 real pixels at every zoom.
- **Search:** the rail's Search item opens the Search page with its own field focused. The field has the sidebar field's look, 8 below the top bar and 24 above the pills. Down in the empty field goes to the first recent search.
- **Player bar:** the same controls as in a wide window, without the volume, which is in the Play on menu, in left and right groups of at least 268. Under 848 wide the groups are 252, the right group has no gaps, and the playback buttons are 12 apart. The Play on pill shows the device's name, and is at most 180 wide.
- **Page headers** (album, playlist, artist, Queue): 180px art, 24 to the text, title 34/41.
- **Up next** lies over the content at the right with the panel shadow. The cards keep their columns.

### Mini player

- A 320×460 window. It has no Play on control.
- The window background is a cover-hue wash over the full 460px (stops at 0, 45%, 70%, 100%).
- Art 320×320 at the top, square corners. A 72px scrim over its top: `rgba(8,10,14,.45)` to transparent. The traffic lights sit at 20/20 over the art.
- Expand button ("Back to the full window"): a 32px circle at right 12, top 12, `rgba(10,12,16,.32)` (no blur), 16px glyph in `#F4F6F8`, in both themes.
- Panel below the art: padding 16 on every side, tint `rgba(15,19,24,.14)` dark, `rgba(236,241,246,.35)` light.
- Title row, gap 8: title 15/20 600 with "…", artist 13/18 in the wash secondary, then a 32px heart in the text colour. The artist line always stays the artist, also while another device plays.
- Seek bar 4px, r2, 12 above, the Slider track with the Accent fill. No times.
- Controls 12 below the seek line, spread across the width: shuffle and repeat (36px, wash secondary), previous and next (36px), and the 40px accent play/pause in the exact centre of the window.

### This computer

The user plays the music on this computer with Coral's built-in server, in the app, with no network port. Or Desktop uses a Coral server that already runs on the same data folder.
- **First start:** the sign-in page's ground (wash, dot grid, logo, "Coral") with a 400px column, then one glass group (the sign-in field group) of two 72px rows: a 22px glyph in the wash's secondary colour, the title 17/22 600, one 13/18 line in the wash's secondary colour, a 16px chevron. Row hover is the Row hover fill.
  - "Use this computer" / "Listen to music on your computer."
  - "Connect to a server" / "Sign in to your Coral server." It opens the sign-in page.
  - It shows when nothing was chosen yet. Someone who used a server before (a server is remembered) gets the sign-in page.
- **Use this computer:** the chevron becomes the 18px spinner ("Starting Coral") and both rows are disabled while the server starts. Then the owner signs in with no password, Home opens, and an empty library opens the wizard that adds music over it (see "Adding music"). When the audio engine's dialog shows, the wizard opens after it closes. Cancel leaves Home's empty library.
  - When a Coral server already has the data folder and answers, Desktop signs in to it with local sign-in and starts no server. When that server refuses local sign-in, the sign-in page opens with its address, the Password ring and "Enter your username and password".
- **Later starts** open Home at once. The server starts beside the window, and the pages load when it is up.
- **Problems** replace the two rows, in the "Can’t reach Coral" layout (title 22/28 700, line 15/20 secondary 8 below, the card button "Try again" 24 below, which reads "Trying…"), then plain 15px links in the wash's secondary colour:
  - another Coral has the data folder and can't be reached: "Coral is already open" / "Another Coral is using the music library on this computer. Close it and try again." Then "Connect to a server".
  - the server doesn't start: "Coral can’t start" / "Coral can’t open the music library on this computer. The log has the details." Then "Show log" (the log folder with coral-desktop.log selected) and "Connect to a server".
  - On a later start they cover the window the same way.
- **The Coral server on the same folder stops:** the "Can’t reach <host:port>." card, with Settings and Try again. Each retry (Try again, and every 5 s) starts again: a server that has the folder again is used, else the built-in server starts, and the card goes. Play on then hides.
- **What the library on this computer shows:**
  - No Play on control, no Downloads and no offline mode (it is a server on this computer).
  - Settings: no Sessions row (only this computer connects), no Streaming quality (tracks play from their files), no Sign out (the owner signs in with no password). The Library row switches.
  - Account: no "Change password" card while the user has no password.
  - The wizard that adds music has "Choose folders" in place of the server's folder list (see "Adding music").
  - Home's empty library reads "Choose the folder that has your music. Coral adds new files from it."
  - Home with no albums while a folder's first scan waits, is held for the GPU answer or runs shows the scan card and no "Add your music", until the first albums are in.
- **Music folder gone** (the folder isn't on this disk, checked on open and every 30 s): Home shows a notice in the offline card's look (56 tall, r12, a 22px warning glyph in the error colour, 15/600 text, a "Music folders" dialog button): "Can’t find the music folder <path>." or "Can’t find <n> music folders.". In Music folders the row's count reads "Can’t find this folder" in the error colour. Both go when the folder is back.
- **Switching** (Settings › Library): to a server opens its saved session, else the sign-in page. To this computer runs "Use this computer". The built-in server stops when Desktop uses a server. Nothing is deleted: the server's session and both libraries stay.
- **Signing in** to the library on this computer needs nothing from the user and stores no token: the app signs in as the owner when it connects (the API's local sign-in), again when the connection changes, and again after a 401. Only this device's id and the owner's name are kept with the preferences, so Settings › Sessions shows this computer once.
- **Closing** the app stops the built-in server: its workers, its databases, then the data folder.

### Downloads

Downloads exist only when the desktop app talks to a server on **another machine**. A server on this machine (localhost, 127.0.0.1/::1, or any of this machine's own addresses), hosted by the app or running as a separate process, gets no Downloads, since the files are on this disk. Then there's no Downloads row, no Download item and no offline mode. Web has no Downloads.

- **Sidebar:** a "Downloads" row after Playlists, with a download glyph. While anything downloads, a 16px progress ring in the secondary colour sits at the row's right edge.
- **Album and playlist pages:** a 40px download circle sits after Shuffle, before ♡ and ···. It is glass (the Pill fill with the glass pill edge). Glyphs are 20px.
  - Idle: a ↓ glyph.
  - Downloading: a 24px accent progress ring around a 5×5 stop square (r1), in the accent text colour. Clicking it stops the download and keeps the tracks already done.
  - Downloaded: a ✓ glyph. ··· holds "Remove download".
- **Track rows:** a downloaded track shows a 16px ↓ before its duration, in the page's secondary colour, stroke 1.75. The track downloading now shows a 16px ring there.
- **Quality dialog:** the dialog at 440px, top 240. Its title is "Download <name>", with "N tracks · X GB free on this Mac" below it (15/22 secondary, 8 under the title, 20 above the options).
  - Two options: "Original quality", showing the format ("FLAC • 24-bit / 44.1kHz", or "FLAC • Mixed"), and "AAC 320 kbps" / "Converts lossless tracks". Each shows its size on the right.
  - Options are 68 tall, gap 12, padding 0 16, r12, fill `rgba(255,255,255,.06)` dark / white light, with an inset 1px hairline when not selected. The selected option has a 2px ring, the accent text colour in dark and the accent fill in light. Name 17/22 600, format line 13/18 secondary, size 15px secondary tabular.
  - The buttons are Cancel and Download.
  - An already-lossy item offers Original quality only.
  - The dialog appears only when New downloads is "Ask".
- **Downloads page:** a 640px column. The h1 has 24 below. Cards use the Settings card style, 32 apart, with 17/22 600 section headers and 12 below them.
  - **Storage card:** "4.2 GB on this Mac" with a bar and a legend: Coral, Other, Free.
    - Padding 16. "4.2 GB" is 28/34 700, then "on this Mac" 15px secondary on the same baseline, gap 8.
    - The bar is 8 tall, r4, 12 above and below. Coral is the Accent fill. Other is `rgba(255,255,255,.32)` dark, `rgba(17,24,33,.28)` (#47111821) light. Free is `rgba(255,255,255,.13)` dark, `rgba(17,24,33,.07)` (#12111821) light. The legend labels carry the meaning, so the faint Free swatch is fine.
    - Legend: 13px secondary, gap 24. Each label has an 8px dot, 8 before the text.
  - **Downloading:** the current item shows a ring with a stop square, "5 of 8 downloaded · 4.2 MB/s", time left and a 4px bar. Waiting items show "Waiting · 188 MB" and an ×.
    - Current item: padding 12 8 16 16, 44px art (r4), gap 16, title 15/20, artist 13/18 secondary, a 36px stop button holding a 24px ring. The status line is 13px secondary, with "40 s left" at the right, margin 12 8 8 0. The bar is 4 tall, r2, track `rgba(255,255,255,.13)`, fill the Accent fill.
    - Waiting rows: 64 tall, padding 0 8 0 16. The × is a 32px button with a 16px secondary glyph.
    - Separators between items start past the art.
  - **On this Mac:** 64px rows showing kind and count, with the size on the right.
    - Rows: gap 16, 44px art r4. Artists get a 44px round person tile in the Tile fill. Playlists get a 44px mosaic of 22px quarters. The second line reads "Kind · N tracks", plus " · 320 kbps" for converted items, 13px secondary. The size is 15px secondary.
    - Hover: the Row hover fill and a 32px trash button with an 18px glyph in the error colour. It is hidden at rest.
  - **Settings card:** "New downloads" opens a menu: Ask, Original quality or AAC 320 kbps. "Location" shows the folder path and "Change" (with no ellipsis), which opens the system folder picker.
    - New downloads: a 52px row, the value 15px secondary, then a 14px ⌄. Location: a 56px row, padding 0 12 0 16, the label, then the path in 15px secondary (right-aligned, middle-truncated), then Use default when it shows, then Change. Separators in this card span its full width.
    - Change is a small glass pill.
    - When the folder isn't the default (~/Music/Coral), a quiet text button **Use default** sits before Change. It moves the files back, as Change does. It is 13/600 secondary text.
    - **Folder unavailable** (drive unplugged, no permission): downloading pauses. At the top of Downloading, a notice with an alert icon: "Downloads paused. Coral can’t save to <path>. Connect the drive or choose another folder." (path middle-truncated to one line). Location has no line under it in this state, so the message appears once. Items read "Paused · 5 of 8 downloaded" and "Paused · 188 MB". The notice and the Paused states clear by themselves when the folder returns.
      - The notice is a card in the Settings card style, r12, a 16px alert icon in the error colour, and 13/18 text in the text colour. The paused item's ring shows a small dot in its middle in place of the stop square.
    - **Change to a folder Coral can't write:** the folder stays as it was, with no dialog. The line under Location reads "Coral can’t write to “<folder name>”. Choose another folder." until the next Change. It is 13px in the error colour, inside the card under Location.
    - The footnote reads "With Ask, you choose the quality each time. Downloads play when you’re offline." It is 13/18 secondary under the card, padding 0 16, 32 below.
  - **Last:** "Remove all downloads", a 52px card, centred 15/600 in the error colour. It opens the dialog "Remove all downloads?" with the body "This removes <size> of music from this Mac. You can download it again later." and Cancel and a destructive "Remove all".
- **Sign out** deletes the downloads. With downloads on the computer it first opens the dialog "Sign out?" with the body "Signing out also removes <size> of downloads from this Mac." ("this PC" on Windows, "this computer" on Linux) and Cancel and a destructive "Sign out". With none it signs out at once.

### Convert

Convert › in a menu starts with a preset at once. "More…" opens the window. The server makes the files, and the app writes them into a folder on this computer.

- **Window:** 920 × 720 (at most the window less 32), centred, the dialog's surface. "Convert 7 tracks" 22/700. Under a hairline: Close and Convert. The focus starts on Convert.
- **Left (232):** the presets as nav rows (40 tall). The picked one has a ··· with Copy and Delete. "New preset" is at the bottom. Delete shows a toast with Undo. The last preset stays.
- **Right:** one page that scrolls, in Settings' cards with 44px rows. Name; Format (a segmented control: MP3, AIFF, WAV, FLAC, ALAC, AAC), Quality or Bit depth, Lossy tracks; Folder, If a file exists, the template; Tags; Other files; When done. A change is kept at once.
- **ID3 version** shows for MP3 and AIFF.
- **Template:** the tag editor's field and its Templates menu. Under it "{album?} can be empty. {track? - } adds “ - ” only after a number.", or what is wrong with the template, in the error colour. Convert is then off, and a click on that preset in the menu opens the window with it picked.
- **New names:** as Tag to filename's list. Tracks with a problem come first, then four names, then "Show all 13".
- **Files that exist** (If a file exists: Ask): "10 files exist already", with Cancel, Replace and Skip (the primary).
- **Progress:** a toast that stays, "Converting · 5 of 13" with a bar and Cancel. Another toast takes its place for a moment.
- **End:** "13 files converted." with Open folder. With failed files the dialog "2 files not converted" lists each with its reason.

### Burn to CD

"Burn to CD…" in an album's and a playlist's menu opens a page (Windows so far). The CD gets no gaps between its tracks.

- **Page:** the h1 "Burn to CD". At the left the search and the tracks, at the right a 336px column, 48 between them. The column stays in view while the tracks scroll. With less than 760 for both, it is below the tracks.
- **Add tracks:** the text field. Up to 8 results under it, each with a 32px + that puts the track on the CD (✓ once added, the Accent fill). The playlist doesn't change.
- **Tracks:** "16 of 17 tracks", and the link "Untick all" / "Tick what fits". Rows of 52: a tick box, the number on the CD, the 40px cover, title and artist, the duration. The whole row ticks. At first, what fits is ticked, from the top. A track that can't go on a CD is dimmed and says why in place of its artist.
- **Right column:** Album and Artist (fields). An 8px bar of how full the CD is, "78:55 of 79:57" and "1:02 free", or "3:20 too long" with the bar in the error colour; Burn is then off. A card with Burner, Disc and Speed, a card with the switches, and Burn as an accent pill over the whole width.
- **Switches** take the Accent fill on this page, not the brand coral: they sit beside the ticks and Burn.
- **While it burns:** a 440px dialog over the page. The disc is 76px, as tall as the three lines beside it: "Burning…" (22/700), "About 7 minutes left", "4 of 16 · Headspace" (15/20 secondary). Under them the bar, then "Don’t open the drive." and the percentage. Before that "Getting the music…" with Cancel, after it "Checking the CD…". The dialog can't be closed while the CD burns or is checked, and neither can Coral's window.
- **The disc** is lavender and white, melting into each other, with a clear hub. It rests while Coral gets the music and turns once a second while the drive works. While the CD is written, it also glows in blue, lilac and mint, stronger and closer in light mode. With reduced motion it stands still.
- **End:** "Your CD is ready" with Done, "CD check failed" when only the check failed, or "The CD didn’t work out", both with the reason and Back.

### Offline on desktop

With a server on another machine, when the server can't be reached.
- **Offline pill:** on every page, first in the top bar's right group, with no text beside it. 32 tall, padding 0 12, full radius, gap 8, the Pill fill with the glass pill edge, a 16px cloud-slash glyph and "Offline" 13/600 in the text colour. It replaces the server-unreachable card.
  - Clicking it opens an anchored popover reading "Coral can’t reach <server>. Only downloaded music plays until Coral reaches the server.", with Try again and Settings buttons (Settings opens Settings with the focus on Library, and the popover closes). The pill's accessibility label carries the same text.
  - The popover is the menu surface (r12, .5px menu edge, menu shadow), 300 wide, padding 16, 8 under the pill with its right edge on the pill's. It holds the text in 13/20, then Try again and Settings 16 below, 12 apart. Try again is the 40px dialog button in the Pill fill and reads "Trying…" while it retries.
- **Every list and page shows the whole collection:** the sidebar playlists, Artists, Albums, Playlists, Search, and album and artist pages. Items with no local files are greyed (opacity .4), don't play, and still open. Partly downloaded items look normal.
- On an album page, missing tracks are greyed, and downloaded tracks keep their ↓. The details line reads "14 May 2021 · N of M tracks downloaded", with the parts of the date Coral knows. A playlist page reads "Playlist · N of M tracks downloaded".
- With nothing downloaded on the page, Play and Shuffle are disabled at .4. Play then takes the Pill fill in place of the accent.
- More like this and Sonically similar hide, since they need the server. The download circle and server-only actions dim to .4.
- Search under Tracks, Albums or Artists lists the results saved on this computer. The count is of the rows shown. The line under it, 13px in the same colour, reads "Offline. These are the saved results." All shows no extra text. "Only downloaded music plays" lives only in the Offline pill's popover and accessibility label.
- If a page's data was never cached, show the page error with Downloads and Try again.
- Everything restores in place on reconnect.
- **Playlists page:** Favourites and Recently played stay listed. Recently played greys out when none of its tracks is downloaded. The "New playlist" button and row are greyed (.4) and stay visible.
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
- **Search:** an icon toggle (the ↓ glyph, 36px circle, filled while on) after the scope pills. It lists the server's matches that are downloaded, then every other download that matches on this computer (title, artist, album, genre, year, label, catalogue number).
- **Behaviour:** the setting is per screen, remembered, and works online too. By default everything is listed, with missing items greyed while offline. Home and album pages are never filtered.
- **Empty states:** a title and one pill button.
  - Search, nothing downloaded matches: "Nothing downloaded matches “<term>”" with a "Show everything" pill that turns the filter off.
  - Albums, Artists or Playlists with nothing downloaded: "Nothing downloaded yet" with a "Show all <albums|artists|playlists>" pill that turns the filter off.

### This computer can't play audio

When the audio engine (libmpv) doesn't load (the DLL is missing, broken or the wrong architecture), the app still opens, so the user can browse and play on other devices.
- **Hub:** register with `canPlay: false`. Other devices then leave this computer out of their Play on menus.
- **Play here:** Play, Shuffle, a click on a track or Play next/Play later with nothing playing elsewhere start nothing. No queue loads and the player bar stays as it is. The banner shows:
  - "This computer can’t play audio" / "Coral can’t find libmpv. Reinstall Coral to fix it." For LoadFailed: "Coral can’t load libmpv. …". For StartFailed: "Coral can’t start libmpv. …".
  - On Linux: "Coral can’t find libmpv. Install it with your package manager." When it loads but fails on Linux: "Coral can’t load libmpv. Install it with your package manager." ("Update it" for the older-version reason).
  - When another device is online, it has a "Play on…" button that opens the Play on menu. With no other device online, there's no button.
  - It shows again on each attempt and goes away like the other banners.
- **Where "Play on…" opens:** the device menu (280px) anchors to the button, right-aligned with it, with its bottom 8px above the banner. The banner stays while the menu is open. This works whether or not the player bar is showing. The player bar stays hidden until something plays.
- **Picking a device there** plays what the user tried to play (the album, playlist or tracks, from the track they picked) on that device. The menu and banner then close, and the player bar appears in remote mode.
- **While another device plays,** the controls drive that device as usual.
- **Play on menu:** "This computer" stays first, disabled at .4 with "Can’t play" (13px secondary) at the row's right end, so the user can see why. The other online devices work as usual. Picking one plays there (`Transfer` with `play: true`).
- There is no sticky banner and no Settings line. It shows only when the user tries to play here.

### libmpv dialog

- **When and where:** every launch where libmpv fails. The dialog (440px, r16) on the scrim over Home, after the main window appears. The dialog top is 240. No player bar shows behind it. Afterwards the can't-play banner applies.
- **Error look:** a 32px warning glyph in the error colour above the title, 12 above it. The title is in the text colour, with 16 below.
- **Body:** 15/21 secondary text, then a hairline detail box, then "Reinstall Coral to fix it."
  - The detail box: 12 above, padding 12, r8, the Card fill with a hairline edge, 13/18 secondary, the first line 600 in the text colour, wrapping anywhere, no monospace. The last line has 12 above.
  - On Linux, where libmpv comes from the distribution, the last line is "Install libmpv with your package manager, then reopen Coral." (NotFound and LoadFailed) or "Update libmpv with your package manager, then reopen Coral." (the older-version reason). No distro-specific command, since package names differ (libmpv2, mpv-libs, mpv). StartFailed keeps "Reinstall Coral to fix it." everywhere.
- **Copy by the engine's `Kind`:**
  - **NotFound:** title "Coral can’t find libmpv". Body: "Coral needs libmpv to play music on this computer. You can browse and play on your other devices." Box: "Looked for libmpv-2.dll in" / "<Coral’s folder> and the system’s library path". The file name follows the platform.
  - **LoadFailed:** title "Coral can’t load libmpv". Body: "Coral needs libmpv to play music. It didn’t load, so music can’t play on this computer. You can browse and play on your other devices." Box: the path, then a plain reason ("It was built for a different processor." / "It’s missing a library it needs." / "The system blocked it."). The raw loader text goes to the log only. An unrecognised error shows the path alone. A missing symbol (an older libmpv) gives the reason "It’s an older version Coral can’t use."
  - **StartFailed:** title "Coral can’t start libmpv". Body: "Coral needs libmpv to play music. It didn’t start, so music can’t play on this computer. You can browse and play on your other devices." Box: "libmpv said" / the mpv error string. With no error string, the box is the single line "It couldn’t create a player."
- **Buttons:** "Show log" (glass) opens the log folder with coral-desktop.log selected, and the dialog stays open. "Continue" (accent) closes it. Enter and Esc close it, and focus starts on Continue.

### Errors

For an error nobody expected. A failed click has its own words ("Couldn’t reach the server.").
- All three are toasts with the 20px warning glyph and a "Show log" button, which shows coral-desktop.log selected in its folder. No stack traces on screen.
- **Error in the window:** "Something went wrong." for 4 seconds. The app goes on. The same error shows it once per run.
- **Next start after a crash:** "Coral closed unexpectedly". It stays until Show log, Esc or music plays on this computer (another device’s music leaves it). A kill or a power cut shows nothing.
- **Settings can’t be read:** "Coral can’t read your settings" / "Coral now uses the default settings.". It stays the same way.
- **Coral can’t open its window:** the system’s message box, titled "Coral can’t start": "Coral can’t write to this folder: <path>" or "Something went wrong. The log is here: <path>".
- Desktop toasts show over every page, sign-in and setup too, and over an open dialog.

### Not on desktop yet

The desktop app doesn't have these yet. They follow in their own task.
- The cover glow on the playlist and Queue pages.
- The empty playlist's "+ Add music" pill and its line.
- The Queue page's drop line and auto-scroll.
- The dot in a paused download's ring.
