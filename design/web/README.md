# Coral big-screen design: web and Avalonia desktop (Round W1)

The user approved this for the proof of concept on 2026-12-04: "All boards are approved for the proof of concept."

- **Canvas:** "Coral — web client design" (https://claude.ai/artifact/QcPbgChCcDJQEsUMNFuyss), Final page, version `1796384218-1b90`.
- **Renders:** PNGs in `design/review/web/w1-*.png`.
- **Board source:** exact CSS for every board in `design/web/boards/*.html`. Open one in a browser; the art is in `design/web/art/`.
- **iOS rules:** behaviour, copy and states not covered here come from the iOS canvas's Final page, whose PNGs are in `design/review/`.
- **Anything not drawn:** a screen, state, menu or dialog with no board gets designed first. Ask the design session **"Coral Web design"** via SendMessage, and don't invent UI.

## Big-screen flow (both platforms)

| Region | Spec |
|---|---|
| Sidebar | 240px. T1 logo (34px) + "Coral" 20/700. Search field 36px, r10. Nav rows Home / Artists / Albums / Playlists: 40px, r10, 22px icon + 15/600 label. The active row has a pill background and coral text. Below a hairline: Favourites, Recently played, then playlists with 32px 2×2 mosaics, rows 44px. Bottom: account initial circle, username, Settings gear. |
| Top bar | 64px over the content: back/forward circles 36px, and page actions (sort, New playlist) on the right. Transparent at rest; frosted with a hairline once content scrolls under it. |
| Player bar | 88px, full window width, frosted glass with a top hairline. Left (300px): 56px art r6, title 15/600, artist 13 link, heart. Centre (520px): shuffle, prev, 40px accent play/pause circle, next, repeat, gap 20; seek bar 4px with times 12px tabular. Right (300px): Up next toggle, volume icon + 96px slider, expand. |
| Now playing panel | 360px on the right, opened by the Up next toggle. Sleeve layout: full-bleed 360px art with close and ··· glass circles, and a glass panel attached below holding the title 22/700, artist, heart, "Up next" (4 rows, See all → Queue page), and "More like this" with the ∞ autoplay toggle. Content reflows to 4 cards per row. |
| Page header | Album, Artist and Queue: the cover Wash behind the top ~600px, with the blurred upside-down cover as an overlay. 232px art (Artist: person-glyph tile; Queue: 2×2 mosaic), title 48/700 −0.025em, artist 17/600, details 13. Pills: Play/Pause (accent) and Shuffle (glass), plus 40px heart and ··· circles. |
| Track rows | 52px, r8 hover background, number column 24px. On hover the number becomes ▶ and ··· shows. The playing row has an accent title and bars. Duration 13 tabular. |
| Card rows | 6 columns at desktop width, gap 24, art r8 with a 0.5px inner edge, title 15/600, subtitle 13. Section header 22/700 with a baseline "See all" / "See discography". |

Breakpoints:
- **Desktop (≥1024):** the layout above.
- **Tablet (768–1023):** a 76px icon rail replaces the sidebar, and the player bar drops volume.
- **Narrow (<768):** the iOS layout: floating glass tab bar plus a search circle, and a 56px mini player pill with a 2px progress line.

## Tokens

| | Dark | Light |
|---|---|---|
| Ground | `#0F1318` | `#E3E9EF` |
| Text | `#EEF2F6` | `#111821` |
| Secondary | `#9AA3AE` (on ground), `hsl(h 16% 82%)` on washes | `#4F5A67` |
| Accent fill | `hsl(h 85% 66%)`, dark text `#10141A` on it | `hsl(h 35% L)`, white text on it |
| Accent text | `hsl(h 85% 85%)` | `hsl(h 35% L)`, the same colour as the fill |
| Brand (nothing playing / nav) | `#FF6B5E`, active nav text `#FF8A7F` | `#7C403C` |
| Hairline | `rgba(255,255,255,.08)` | `rgba(17,24,33,.10)` |
| Glass (bars) | `rgba(22,27,34,.72)` blur 24 saturate 1.6 | `rgba(236,241,246,.80)` |
| Pill / tile | `rgba(255,255,255,.13)` / `.08` | `rgba(17,24,33,.07)` |
| Art inner edge | white 12% | `#111821` 10% |

- **Light accent L** starts at 36% and drops in 0.5% steps until it reaches 4.5:1 against the light Wash top `hsl(h 32% 84%)`. That leaves 36% for reds, blues and purples, and goes down to about 30% for yellows and greens (hues roughly 30–195). White on the fill then passes for every hue too. Added 2026-12-04 after the desktop worker measured about 3:1 for yellow covers.
- **Hue** comes from the cover: pick by area × colourfulness, ignoring near-black and near-white. With no colourful area, fall back to coral (hue 5).
- **Dark wash stops** at 0 / 45% / 70% / 100% of the wash height: `hsl(h 40% L)`, with L capped so luminance stays ≤ .075 / .055 / .032 before the ground.
- **Light wash:** `hsl(h 32% 84%)` to `hsl(h 22% 88%)`, then the ground.
- **Dot grid:** 20px, .5px dots `#46505c`/`#3a434e` at 30% (light: `#B9C3CD`/`#C6CED7`).
- **Type:** Inter only, weights 400/600/700. Bold only at 20px and up, except short labels. Tabular figures for times and counts.
- **Contrast:** text must reach 4.5:1, measured on rendered pixels.

## Avalonia desktop

- Same flow and tokens as the web. Set `ExtendClientAreaToDecorationsHint=true` and draw your own chrome.
- **macOS:** `TransparencyLevelHint=AcrylicBlur` (native blur) shows behind the sidebar only; the content area paints the solid ground. Sidebar tint `rgba(22,26,32,.66)` dark, `rgba(236,240,244,.60)` light. The traffic lights take the sidebar's top 52px.
- **Windows 11:** `Mica` behind the sidebar, tint `rgba(15,19,24,.80)` / `rgba(227,233,239,.80)`. Caption buttons are 46×32 at the top right; the sidebar's top padding is 44px.
- **Linux, or no blur available:** a solid sidebar (`rgba(255,255,255,.025)` over the ground, or `#EAEFF4` light).
- **Mini player window:** 320×440. 320px art with an expand glass circle (back to the full window); panel with title, artist, heart, seek bar and the five controls.

## Rules carried over from iOS (don't break them)

- Say "track", never "song". Use sentence case, and "Various artists".
- No artist images: use the person-glyph tile.
- No grey detail text on section headers, and no subtext under titles.
- No file specs in the UI, and no monospace fonts.
- **Playback context:** the album or playlist page the queue was started from shows Pause on its accent pill while playing.
- **More like this:** a tapped track plays from More like this and never joins the queue. Show 10 rows, then a "Show more" pill (+10, up to 90). Autoplay (∞) is on by default.
- **Album page:** the details line starts with the genre when more than half the tracks share it. "More by <artist>" follows the iOS R71 rules (at most 4 releases, See discography). Compilations read "Various artists", with each track showing its own artists. With 2+ artists the artist line opens a chooser; on desktop, ask the design session how that looks.
- **Search:** pills All / Tracks / Albums / Artists, and Top result has no Play button.
- **Queue:** drag handles always shown, no ⊖ circles. Removal is the row's ··· menu on desktop (swipe on touch).
- **Not drawn yet** (ask first): web has no Download/offline and no "Play on" menu. Also missing: track context menus, Settings, sign-in, Artists/Albums list pages, the playlist page, the full-window Now playing, and empty, loading and error states.

## Round W2: sign-in and first-run setup (2026-12-04, delegated)

Canvas `1796384904-26e0`, Final page; roll back to `1796384218-1b90`. Renders: `design/review/web/w2-*.png`.

- **Layout:** a centred 360px column (400px for the setup steps) on the coral (hue 5) Wash plus the dot grid. The T1 mark is 96px (120px at narrow width), with "Coral" 34/700 under it. Fields sit in one glass group: 52px rows, a 22px icon, 17px text, and separators inset to the text. The button is 50px full width; it stays disabled (pill background, 38% text) until every field is filled.
- **Web sign-in:** Username and Password only. The web app is served by the server itself, so there's no Server field. On a failed login (401), the Password field gets a 1.5px ring and a warning icon, and "Username or password is incorrect" shows under the group. Error colour is `#FF8A80` dark, `#A3352E` light.
- **Web first run (`/api/auth/status` → requiresSetup):** two steps with a step indicator (a 20px active pill and a 6px dot).
  1. "Create the admin account": Username and Password, then Continue. This calls register.
  2. "Add your music": one list of folders, each row showing its track count or "Scanning", then an add field with the placeholder "/path/to/music" and Add (disabled while the field is empty), then Done. Done goes to Home, which shows its scanning state.
- **Desktop (Avalonia) sign-in:** sits inside the window chrome. Fields are Server, Username and Password.
  - An unreachable server gives a ring on Server and "Can’t reach this server".
  - When the server needs setup, a line under the group reads "This server hasn’t been set up yet. Use Coral’s web UI to complete setup.", the same copy as iOS R20.

## Round W3: library pages (2026-12-04, delegated)

Canvas `1796386143-c6ce`; roll back to `1796384904-26e0`. Renders: `design/review/web/w3-*.png`. These boards are desktop-only; at narrow widths every page follows its iOS Final counterpart.

- **Every page:** an h1 34/700, with page actions (sort, grid/list switch) as top-bar icons.
- **Playlist:** like the album page. The header is a 232px 2×2 mosaic, the title 48/700, then "Playlist · N tracks · M min" and Play, Shuffle, ···. Rows have 40px art, title, artist and duration, with ··· on hover. The wash takes the hue of the first cover.
- **Favourites:** no art header. Segmented pills Tracks / Albums / Artists, with Play and Shuffle on the right of the same row. The Albums tab is the card grid; the Artists tab uses the Artists-page cells.
- **Recently played:** card grids grouped by day: Today, Yesterday, then Earlier this week and Earlier this month. Playlists show their mosaic with the subtitle "Playlist".
- **Tracks:** the h1, then the count line 13px ("7,661 tracks"). A "Find in tracks" field (320px) sits left of Play and Shuffle. Sort is in the top bar. There's no letter index.
- **Artists:** a 4-column grid of 64px cells: 48px person tile, name 17/400, "N albums". Sort is in the top bar.
- **Albums:** the 6-column card grid, row gap 28. The top bar has sort plus the grid/list switch; the list view uses the iOS R32AlbumsList rows.
- **Discography:** reached from See discography. The h1, then jump pills Albums / EPs / Singles / Featured in (only the ones that have releases; none is selected, they scroll to their section), then sections with 22/700 headers and cards subtitled "Album · 2019". The wash is the newest release's hue. The top bar has sort plus the grid/list switch.

### Rulings after W3 (2026-12-04, delegated)

- **Account initial in dark mode:** `#10141A` text on the `#FF6B5E` circle (6.7:1). White on it only reached 2.8:1. Light mode keeps white on `#7C403C`.
- **Sort menus:** the iOS R32 glass menu with a checkmark.
  - Albums: Recently added / Title / Artist / Year.
  - Artists: Name / Most albums.
  - Tracks: Title / Artist / Album.
  - Discography: Newest / Oldest / Title.
  - No option without data behind it.
- **Recently played, beyond "Earlier this month":** one group per month, labelled with the month name ("November"), plus the year when it isn't the current year ("November 2025").
- **Artists cells:** hide "N albums" when the artist has no albums of their own.
