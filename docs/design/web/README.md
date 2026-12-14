# Coral big-screen design: web and Avalonia desktop (Round W1)

The user approved this for the proof of concept on 2026-12-04: "All boards are approved for the proof of concept."

- **Canvas:** "Coral — web client design" (https://claude.ai/artifact/QcPbgChCcDJQEsUMNFuyss), Final page, version `1796384218-1b90`.
- **Renders:** PNGs in `docs/design/review/web/w1-*.png`.
- **Board source:** exact CSS for every board in `docs/design/web/boards/*.html`. Open one in a browser; the art is in `docs/design/web/art/`.
- **iOS rules:** behaviour, copy and states not covered here come from the iOS canvas's Final page, whose PNGs are in `docs/design/review/`.
- **Anything not drawn:** a screen, state, menu or dialog with no board gets designed first. Ask the design session **"Coral Web design"** via SendMessage, and don't invent UI.


- **Copy rule** (the user, 2026-12-06, for all screens): "Keep your copy brief, accessible to non-English native speakers and do not use negative contradictions like "this, not that" or "Nothing is lost; they continue when the folder is back"." Short sentences, common words, one idea each. No "X, not Y", no reassurance lines, no filler, idioms or dash asides.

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
- **Narrow (<768):** the iOS layout: floating glass tab bar plus a search circle, and a 56px mini player pill with a 2px progress line. The mini player's artwork matches iOS: 34px, radius 8, with 14px from the pill's left end, 10px between art and text, and 10px on the right (the user: "Artwork looks weird in the mini player compared to iOS").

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

- Say "track", never "song". Use sentence case, except "Various Artists", which is title-cased everywhere (user ruling, 2026-12-04).
- No artist images: use the person-glyph tile.
- No grey detail text on section headers, and no subtext under titles.
- No file specs in the UI, and no monospace fonts.
- **Playback context:** the album or playlist page the queue was started from shows Pause on its accent pill while playing.
- **More like this:** a tapped track plays from More like this and never joins the queue. Show 10 rows, then a "Show more" pill (+10, up to 90). Autoplay (∞) is on by default.
- **Album page:** the details line starts with the genre when more than half the tracks share it. "More by <artist>" follows the iOS R71 rules (at most 4 releases, See discography). Compilations read "Various Artists", with each track showing its own artists. With 2+ artists the artist line opens a chooser; on desktop, ask the design session how that looks.
- **Search:** pills All / Tracks / Albums / Artists, and Top result has no Play button.
- **Queue:** drag handles always shown, no ⊖ circles. Removal is the row's ··· menu on desktop (swipe on touch).
- **Not drawn yet** (ask first): web has no Download/offline and no "Play on" menu. Also missing: track context menus, Settings, sign-in, Artists/Albums list pages, the playlist page, the full-window Now playing, and empty, loading and error states.

## Round W2: sign-in and first-run setup (2026-12-04, delegated)

Canvas `1796384904-26e0`, Final page; roll back to `1796384218-1b90`. Renders: `docs/design/review/web/w2-*.png`.

- **Layout:** a centred 360px column (400px for the setup steps) on the coral (hue 5) Wash plus the dot grid. The T1 mark is 96px (120px at narrow width), with "Coral" 34/700 under it. Fields sit in one glass group: 52px rows, a 22px icon, 17px text, and separators inset to the text. The button is 50px full width; it stays disabled (pill background, 38% text) until every field is filled.
- **Web sign-in:** Username and Password only. The web app is served by the server itself, so there's no Server field. On a failed login (401), the Password field gets a 1.5px ring and a warning icon, and "Username or password is incorrect" shows under the group. Error colour is `#FF8A80` dark, `#A3352E` light.
- **Web first run (`/api/auth/status` → requiresSetup):** two steps with a step indicator (a 20px active pill and a 6px dot).
  1. "Create the admin account": Username and Password, then Continue. This calls register.
  2. "Add your music": one list of folders, each row showing its track count or "Scanning", then an add field with the placeholder "/path/to/music" and Add (disabled while the field is empty), then Done. Done goes to Home, which shows its scanning state.
- **Desktop (Avalonia) sign-in:** sits inside the window chrome. Fields are Server, Username and Password.
  - An unreachable server gives a ring on Server and "Can’t reach this server".
  - When the server needs setup, a line under the group reads "This server hasn’t been set up yet. Use Coral’s web UI to complete setup.", the same copy as iOS R20.

## Round W3: library pages (2026-12-04, delegated)

Canvas `1796386143-c6ce`; roll back to `1796384904-26e0`. Renders: `docs/design/review/web/w3-*.png`. These boards are desktop-only; at narrow widths every page follows its iOS Final counterpart.

- **Every page:** an h1 34/700, with page actions (sort, grid/list switch) as top-bar icons.
- **Playlist:** like the album page. The header is a 232px 2×2 mosaic, the title 48/700, then "Playlist · N tracks · M min" and Play, Shuffle, ···. Rows have 40px art, title, artist and duration, with ··· on hover. The wash takes the hue of the first cover.
- **Favourites:** no art header. Segmented pills Tracks / Albums / Artists, with Play and Shuffle on the right of the same row. The Albums tab is the card grid; the Artists tab uses the Artists-page cells.
- **Recently played:** card grids grouped by day: Today, Yesterday, then Earlier this week and Earlier this month. Playlists show their mosaic with the subtitle "Playlist".
- **Tracks:** the h1, then the count line 13px ("7,661 tracks"). A "Find in tracks" field (320px) sits left of Play and Shuffle. Sort is in the top bar. There's no letter index.
- **Artists:** a 4-column grid of 64px cells: 48px person tile, name 17/400, "N albums". Sort is in the top bar.
- **Albums:** the 6-column card grid, row gap 28. The top bar has sort plus the grid/list switch; the list view uses the iOS R32AlbumsList rows.
- **Discography:** reached from See discography. The h1, then **filter pills** All / Albums / EPs / Singles / Featured in / Remixer in / Appears in (W14 below), then sections with 22/700 headers and cards subtitled "Album · 2019". The wash is the newest release's hue. The top bar has sort plus the grid/list switch.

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

Canvas `1796387505-148f`, Final page; roll back to `1796386143-c6ce`. Renders: `docs/design/review/web/w4-*.png`. These are desktop and tablet boards; at narrow widths every menu is the iOS bottom sheet (R34TrackMenu).

- **One menu, two ways in:** a row's or card's ··· (hover) and right-click open the same menu. ··· anchors it under the button with its right edge aligned to the button's; right-click opens it at the pointer. It flips to stay inside the window. Right-click only replaces the browser menu on rows, cards, artist cells and the player bar's track; everywhere else the browser's own menu stays. Shift+F10 and the Menu key open it on the focused row.
- **Look:** 248px wide (submenus 232), padding 6, r12. Background `rgba(30,35,43,.88)` dark / `rgba(246,248,250,.92)` light, blur 30 saturate 1.6, a .5px edge and a shadow. Items are 36px, r8, an 18px icon in the secondary colour, and 15px text. The highlighted item gets the pill background. Group separators are 1px hairlines inset 10px. Destructive items use the error colour (`#FF8A80` / `#A3352E`) for text and icon. A submenu shows a chevron, opens beside its item (to the left when there's no room on the right), and lines its first item up with its parent item.
- **Keyboard:** arrow keys move, Enter picks, → and ← open and close a submenu, and Esc closes and returns focus to whatever opened the menu.
- **Track:** Play next, Add to queue, Add to playlist ›, Add to favourites / Remove from favourites, a separator, then Go to Album and Go to Artist. Hide Go to Album on that album's own page. With 2+ main artists, Go to Artist becomes a submenu of their names (iOS R79). In a playlist, a last group holds "Remove from playlist" (destructive). No Download on web.
- **Add to playlist ›:** New playlist, a separator, then the playlists with 24px mosaics, most recently changed first.
- **Queue row:** Play next, Add to playlist ›, Add to favourites, a separator, Go to Album, Go to Artist, a separator, then Remove from queue (destructive, no confirmation).
- **Album (card or page ···):** Play next, Add to queue, Add to playlist ›, Add to favourites, a separator, then Go to Artist (a submenu with 2+ artists). A focused card gets a 2px ring in the text colour while its menu is open.
- **Artist:** Play next, Add to queue, Add to favourites, a separator, then Discography.
- **Playlist header ···:** Rename, Add to queue, a separator, then Delete playlist (destructive; its confirmation dialog comes in Round W5).
- **Toast:** after Play next or Add to queue, a 48px glass pill centred over the content, 20px above the player bar. It shows the cover at 30px, "Playing next" or "Added to queue" in 15/600, and Undo in accent text. A toast with an action (Undo) lasts 8 seconds; one without lasts 4. Every toast stays while hovered or while its button has keyboard focus, and the timer starts again when it leaves. A new toast replaces the old one. This applies to every toast, including Merged, Kept apart and "X is one artist". Use `role="status"`.
- **Album artist chooser:** clicking the artist line on an album with 2+ album artists opens a centred 400px dialog. The background is `#1B2027` dark / `#F1F4F7` light, r16, over a scrim of `rgba(0,0,0,.55)` dark / `rgba(17,24,33,.28)` light. It has the title "Artists" 22/700 and a 32px close circle. Rows are 60px: a 40px person tile, the name 17px and a chevron, with separators inset to the text. Esc, × or a click on the scrim closes it; focus is trapped inside while it's open.
- **Avalonia:** the same menu, drawn by the app (a styled ContextMenu, not the native one), so it looks the same on macOS and Windows.

## Round W5: playlist dialogs, playlists sort, Settings (2026-12-04, delegated)

Canvas `1796387719-82ba`, Final page; roll back to `1796387505-148f`. Renders: `docs/design/review/web/w5-*.png`. At narrow widths these follow their iOS Final counterparts: R19 New playlist, R20 Settings and its pages.

- **Dialog (shared):** 420px centred, top 260. Background `#1B2027` dark / `#F1F4F7` light, r16, padding 24, over the same scrim as the artist chooser. Title 22/700, then the body, then the buttons right-aligned with gap 12. Buttons are 40px pills, 15/600: Cancel is glass, the primary is the accent fill: the playing cover's accent, or coral (hue 5) when nothing plays (shared with iOS, eaa4825), and destructive is the error colour filled, with `#10141A` text dark / white text light. Enter confirms, Esc cancels, focus is trapped, and on open focus goes to the field (or to Cancel when there's no field).
- **Text field:** 44px, r10, 17px. Background `rgba(255,255,255,.06)` dark / white light; a 1px hairline at rest and a 2px accent ring when focused.
- **New playlist:** opened from Playlists' "New playlist" pill and from Add to playlist › New playlist. A 72px tile with the note glyph sits next to the "Playlist name" field. Create stays disabled until the name has text. Opened from Add to playlist, the track goes into the new playlist and the toast reads "Added to <name>". After Create from the Playlists page, open the new playlist.
- **Rename:** the same dialog, titled "Rename playlist", with the 72px mosaic, the field prefilled and all of it selected, and Save.
- **Delete:** "Delete <name>?" with the body "Deletes <name> on every device. The tracks stay in your library." (the iOS copy), then Cancel and "Delete playlist" (destructive). Afterwards go back to Playlists.
- **Playlists sort:** the sort icon in the top bar opens the W4 menu (220px) with a checkmark column: Recently changed (default), Recently added, Name. Its right edge lines up with the button's.
- **Settings:** a page, not a dialog, reached from the sidebar gear. While Settings or one of its pages is open, the gear gets the active nav look (pill background, coral glyph). Content is a 640px column under the h1, made of cards: background `rgba(255,255,255,.05)` dark / `rgba(255,255,255,.55)` light, r12, hairline edge, 52px rows with a 22px icon, 15px text, value and chevron. Group headers are 17/600 in the text colour.
  - **Account card:** a 76px row with a 52px initial circle, the username 17/600 and the role (desktop: `host · role`), leading to Account. Under it, Sessions with its count.
  - **Server (admins only):** Music folders (count) and Sound analysis ("N at once").
  - **App:** Appearance as an inline segmented control (Match system / Light / Dark), then Streaming quality with a value and a ⌄ that opens the W4 menu: Original, 320 kbps, 256 kbps, 192 kbps, 128 kbps. There's one quality, since there's no Wi-Fi/mobile split on big screens. No Equalizer and no Downloads on web.
  - **Sign out:** its own card, centred 15/600 in the brand text colour.
- **Account page:** an 88px initial circle with the name 22/700 and the role, then a Username / Role card, then "Change password": a card with three fields (Current, New, Repeat new) and a right-aligned "Change password" pill, disabled until all three are filled and New matches Repeat.
- **Sessions page:** "This browser" (the desktop says "This computer") with no button, then "Other sessions": 64px rows with the device, a "kind · last seen" line, a glass Sign out pill, and a last row "Sign out all other sessions".
- **Music folders page:** the W2 setup list (path, count or "Scanning · n of m") ending in the add row (/path/to/music and Add), then a card with "Scan all folders now". Sound analysis follows iOS R20's page in the same column.
- **Sign out:** clear the session and show the sign-in screen, and stay there. Don't sign in again automatically, even when local-network sign-in would allow it. The next sign-in only happens when the user presses Sign in. On desktop, keep the Server field filled.

## Round W6: loading, empty and error states (2026-12-04, delegated)

Canvas `1796388055-a851`, Final page; roll back to `1796387719-82ba`. Renders: `docs/design/review/web/w6-*.png`. At narrow widths these follow the iOS Final states (R15, R16, R17, R27). The copy matches iOS, with "Tap" changed to "Click".

- **Before the first play** there's no player bar, and the sidebar runs the full window height.
- **Home loading:** the h1, then a 22px ring spinner and "Loading your library…" 15px secondary. Show it only after 300ms; a faster load shows nothing.
- **Home couldn't load:** the h1, then the server's message (or "Couldn’t reach the server.") 15px secondary, and a glass "Try again" pill; it reads "Trying…" while it runs. Every page that fails to load uses this pattern under its h1 (iOS R17PageError).
- **No music on the server (R27):** a coral (hue 5) wash, then a centred 420px column about 120px below the h1. It holds the stacked-squares illustration, "Add your music" 22/700, and "Point Coral at the folder on the server where your music lives. It finds new files on its own after that." A 50px accent pill, "Add a music folder", opens Settings › Music folders. Non-admins see the same text without the button, plus "Ask the server’s admin to add one." The sidebar has no playlists then.
- **Nothing played yet:** sections with data render normally. A section waiting on plays keeps its header and shows one secondary line instead. "New to you": "Play a few albums and music you haven’t heard yet that sounds like them will show up here." A section that's empty for any other reason stays hidden (W1 rule).
- **Page loading (album, artist, playlist):** a skeleton of the header (232px art block, title, details, two pills) and 8 row bars, in `rgba(255,255,255,.06)` dark / `rgba(17,24,33,.07)` light. No shimmer animation. Again, only after 300ms.
- **Server unreachable mid-session:** a 56px card above the h1 on whatever page is open. It shows a warning icon in the error colour, "**Can’t reach the server.** What’s already loaded keeps playing, and Coral reconnects on its own.", and Try again. It goes away by itself on reconnect. Controls that need the server (play something new, favourite) show the same card rather than failing silently.
- **Can't play a track:** the artist line in the player bar and in Now playing becomes "Can’t play this track · skipping" in the error colour, on one line. Then skip to the next track after 2 seconds (iOS behaviour).
- **Now playing, nothing up next:** the Up next header with no See all, then "Nothing up next. More like this keeps playing when this track ends." With autoplay off, the line reads "Nothing up next." The More like this header keeps ∞. When the track has no analysis: "Coral hasn’t analysed how this track sounds yet. Similar tracks show up here once it has."
- **Favourites, empty tab:** the segmented control stays and Play/Shuffle hide.
  - Tracks: "Tracks you favourite show up here. Click ♡ in the player, on Now playing or in any track’s ··· menu."
  - Albums: "Albums you favourite show up here. Click ♡ on any album."
  - Artists: "Artists you favourite show up here. Click ♡ on any artist."
- **Playlists, none yet:** under "Your playlists", a "New playlist" row (56px plus tile) and "Make a playlist here, or with Add to playlist in any track’s ··· menu."
- **Search, no results:** centred, 120px down: "No results for “term”" 22/700 and "Check the spelling, or try an artist, album or track name."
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

These apply to web and desktop. Where a board still shows the old text, the ruling wins.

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

## Round W7: Downloads on desktop (2026-12-04, user asked; canvas 1796397874-10be, roll back to 1796388055-a851)

The user: "Desktop clients that aren't also hosting the server should be able to download music." Downloads exist only when the desktop app talks to a server on **another machine**. A server on this machine (localhost, 127.0.0.1/::1, or any of this machine's own addresses), whether hosted by the app or running as a separate process, gets no Downloads: the files are already on this disk. The user, 2026-12-05: "The Windows/Desktop is still showing the download functionality even though I'm using the localhost server." When the app hosts the server itself, everything is already on disk, so there's no Downloads row, no Download item and no offline mode. Web still has no Downloads. Behaviour follows iOS Stop 14, Round 62 and Round 82; the boards are `Ava*Download*`, `AvaOffline*` and `AvaNotDownloaded`.

- **Sidebar:** a "Downloads" row after Playlists, with a download glyph. While anything downloads, a 16px progress ring in the secondary colour sits at the row's right edge.
- **Album and playlist pages:** a 40px download circle sits after Shuffle, before ♡ and ···.
  - Idle: a ↓ glyph.
  - Downloading: an accent progress ring around a stop square. Clicking it stops the download, keeping the tracks already done.
  - Downloaded: a ✓ glyph. ··· holds "Remove download".
- **Track rows:** a downloaded track shows a 16px ↓ in the secondary colour before its duration. The track downloading now shows a 16px ring there instead.
- **Menus:** track, album, artist and playlist menus get "Download" after Add to playlist. Once downloaded, it reads "Remove download", with no confirmation. The item is never hidden.
- **Quality dialog:** this is the W5 dialog at 440px. Its title is "Download <name>", with "N tracks · X GB free on this Mac" below it ("this PC" on Windows).
  - It offers two options: "Original quality", showing the format ("FLAC • 24-bit / 44.1kHz", or "FLAC • Mixed"), and "AAC 320 kbps" / "Converts lossless tracks". Each shows its size on the right, and the selected option has a 2px accent ring.
  - The buttons are Cancel and Download.
  - An already-lossy item offers Original quality only (iOS R62).
  - The dialog only appears when New downloads is "Ask".
- **Downloads page:** a 640px column.
  - **Storage card:** "4.2 GB on this Mac" with a bar and a legend: Coral, Other, Free.
  - **Downloading:** the current item shows a ring with a stop square, "5 of 8 downloaded · 4.2 MB/s", time left and a 4px bar. Waiting items show "Waiting · 188 MB" and an ×.
  - **On this Mac:** 64px rows (artists get a person tile, playlists a mosaic) showing kind and count, with the size on the right. Hovering a row shows a trash button in the error colour.
  - **Settings card:** "New downloads" opens a menu: Ask, Original quality or AAC 320 kbps. "Location" shows the folder path and "Change" (no ellipsis; the user: "Change... -> Change please"), which opens the system folder picker. Boards `AvaDlLocCustom`, `AvaDlLocMissing`, `AvaDlLocUnwritable`.
    - When the folder isn't the default (~/Music/Coral), a quiet text button **Use default** sits before Change; it moves the files back, as Change does.
    - **Folder unavailable** (drive unplugged, no permission): downloading pauses and nothing is lost. At the top of Downloading, a notice with an alert icon: "Downloads paused. Coral can’t save to <path>. Connect the drive or choose another folder." (path middle-truncated to one line). No line under Location in this state, so the message appears once. Items read "Paused · 5 of 8 downloaded" and "Paused · 188 MB". The notice and the Paused states clear by themselves when the folder returns.
    - **Change to a folder Coral can't write:** nothing changes, no dialog. The line under Location reads "Coral can’t write to “<folder name>”. Choose another folder." until the next Change. The footnote reads "Ask shows the quality choice each time. Downloads keep playing when Coral can’t reach the server."
  - **Last:** "Remove all downloads" in the error colour, which asks for confirmation in a W5 dialog.
- **Offline or server unreachable (iOS R82, revised):** the user: "Do not hide missing files, you are misrepresenting their collection." On every page an "Offline" pill (cloud-slash glyph) sits at the right of the top bar, in place of the W6 server-unreachable card, with no text beside it. Clicking the pill opens an anchored popover reading "Coral can’t reach <server>. Downloaded music plays; the rest comes back when it reconnects.", with a Try again button. The pill's accessibility label carries the same text.
  - Every list and page shows the whole collection: the sidebar playlists, Artists, Albums, Playlists, Search, and album and artist pages. Items with no local files are greyed (opacity .4), don't play, and still open. Partly downloaded items look normal.
  - On an album or playlist page, missing tracks are greyed, and downloaded tracks keep their ↓. The details line reads "<year> · N of M tracks downloaded".
  - With nothing downloaded on the page, Play and Shuffle are disabled at .4.
  - More like this and Sonically similar hide, since they need the server. The download circle and server-only actions dim to .4.
  - Search shows no extra text: "Only downloaded music plays" lives only in the Offline pill's popover and accessibility label.
  - If a page's data was never cached, use the W6 error state with Downloads and Try again.
  - Everything restores in place on reconnect.

### iOS Round 83 on desktop: "Downloaded only" (2026-12-04)

The user: "Allow the user to show only offline content on those screens too." This applies to desktop in remote-server mode only (board `AvaDownloadedOnly`, canvas 1796398135-a0de, roll back to 1796397874-10be).

- **Artists, Albums and Playlists:** the sort menu gets a separator, then a "Downloaded only" checkbox row. While it's on, the sort button is filled (text-colour circle with a ground-colour glyph), and its label reads "Sort and filter, Downloaded only on".
- **Search:** an icon toggle (the ↓ glyph, 36px circle, filled while on) after the scope pills.
- **Behaviour:** the setting is per screen, remembered, and works online too. By default everything is listed, with missing items greyed while offline. Home and album pages are never filtered.
- **Empty states (shared copy, iOS canvas 1796404456-1abf):** the W6 empty layout with a title and one pill button, no subtitle (the user: "Remove the subtitle copy. The button is enough."; iOS canvas 1796405218-f384).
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
  - Light: Other `rgba(17,24,33,.28)` (#47111821), Free `rgba(17,24,33,.07)` (#12111821), as drawn. The legend labels carry the meaning, so the faint Free swatch is fine.

### Shared offline rulings from iOS (2026-12-04, iOS commit 18552a5)

- **One disabled opacity, on web and desktop:** everything greyed or disabled uses opacity .4: buttons, pills, rows, cards and icons. It replaces the W5 disabled-button text colour (`rgba(…, .38)`) and any .35.
- **Clicking a greyed item offline is never silent (desktop):** show the W4 toast (the queue toast's surface and position) with a cloud-slash glyph. The text matches iOS:
  - a track: "<title> isn’t downloaded" / "It’ll play when you’re back online.". Use the full title, including "(feat. …)". The first line wraps to at most two lines in a toast up to 480px wide, which grows past 48px when needed. If it still doesn’t fit, shorten only the title with "…", so "isn’t downloaded" always shows (for example "For Your Sampling Pleasure A. B… isn’t downloaded");
  - an album, playlist or artist with nothing local: "Nothing here is downloaded" / "It’ll play when you’re back online.".
- **New playlist offline (desktop):** the Playlists "New playlist" button and row are greyed (.4), not hidden. Clicking shows the toast "You’re offline" / "You can make playlists when you’re back online.". The download circle and the Download menu item show "You’re offline" / "You can download music when you’re back online." when clicked offline.
- **Playlists page offline:** Favourites, Recently played and Tracks stay listed. Recently played and Tracks grey out when none of their tracks is downloaded.

## Round W8: Play on (remote control) (2026-12-04, user asked; revised to iOS R84; canvas 1796402923-a9d4; roll back to 1796402539-9817 for the first draft, or 1796398135-a0de for none)

The user: "You may re-introduce the concept of remote control again." The contract is draft 4 of `docs/plans/remote-control-api.md` on local main. Shared rules come from iOS Round 84 (iOS canvas 1796402629-aa8b, commit f926754). The boards are `WebPlayOnMenu`, `WebPlayOnMenuRemote`, `WebPlayingElsewhere`, `WebPlayingDeviceOffline`, `WebPlayOnRefused`, `WebRenameDevice` and `AvaPlayOnMenu`. This applies to web and desktop alike.

- **Play on control:** a 36px icon button (screen and speaker glyph, secondary colour), first in the player bar's right group, before Up next.
  - While another device plays, it becomes a 32px pill: the device's kind glyph (16px) and its name, 13/600 in the playing track's accent text, on the pill background.
  - Its label is "Play on, playing on <device>".
  - It stays at tablet width; at narrow widths, follow iOS R84.
- **Device menu:** the W4 menu surface, 280px wide, right-aligned to the control and 8px above the player bar. Its rows are 44px: a 22px kind glyph (browser, computer, phone, tablet) and the name in 15px.
  - **Order:** see "Device order in the menu" below. Web and desktop have no platform output picker, so nothing follows.
  - **Active device:** accent text with a ✓. If it supports volume, a 32px volume slider sits under its row; it's the active device's volume (SetVolume). The iPhone has none.
  - **Offline devices:** not listed (the user, via iOS R84 commit 6c9bac3: "The "Play on" screen should not display offline clients."). There are no greyed or "Offline" rows. A device that goes offline drops out of the open menu.
  - **No other devices online:** after "This browser" / "This computer" (checked, with its volume row) comes the W4 menu separator hairline, then "Open Coral on another device to play there." It is 13/18 secondary text, not interactive, inset to line up with the device names, with 8px above and 10px below. This matches iOS R84PlayOnMenuAlone (84f121f) at desktop scale.
  - **Connecting:** clicking a row transfers playback (`Transfer(id, play: isPlaying)`). A ring replaces the ✓ position on the target row for up to 10 s.
- **While another device plays:**
  - The player bar's artist line always stays the artist (revised 2026-12-06; the user: "Aha, then I missed that when I approved the design. This design is a regression."). The device shows only in the Play on pill on the right (glyph and name in accent), never in place of the artist.
  - The controls drive that device, and seek and progress follow the pushed state.
  - The bar's volume control shows only if the device supports volume.
  - Track lists, the Now playing panel and Up next show the remote state as usual.
- **Banners:** these use the W4 toast as two lines with the kind glyph.
  - **Playing device went offline** (after the 20 s grace): "<device> went offline" / "Pick up where it stopped.", with a 32px accent "Play here" pill. It stays until Play here, until anything plays, until the device comes back, or until Esc dismisses it. Clicking its body does nothing. The player bar shows paused, and its Play also resumes here.
  - **Timeout:** "Couldn’t play on <device>" / "It didn’t respond. Check that Coral is open there."
  - **Any other transfer failure** (not Timeout, and NeedsUserGesture from a device that isn't a browser): "Couldn’t play on <device>" / "The music stayed on this browser." ("this computer" on desktop). If the music was playing on a third device, the line reads "The music stayed on <that device>." If nothing was playing anywhere (for example a W9 pick), the banner is the title only. Shared with iOS (canvas 1796428448-466a).
  - **NeedsUserGesture** (browsers only; from any other device it uses the line above, or "Couldn’t play this on <device>" for a whole request): "Couldn’t play on <browser name>" / "Click in the Coral tab there, then try again." The same copy is used when a Play, PlayTracks or other command reaches a tab nobody has clicked, and that tab reports a NeedsUserGesture problem (backend 1779eef). It never falls through to "Nothing here is downloaded".
  - **Nothing playable** (trackId null), shared with iOS bec42ee:
    - NotDownloaded: "Nothing here is downloaded on <device>" / "Download it there, then try again."
    - Any other reason except NeedsUserGesture: "Couldn’t play this on <device>", title only.
  - **One track couldn’t play** (a problem with a trackId, alone within 10 s): "“<title>” couldn’t play on <device>" / "Skipped to the next track." It's the same for every reason. The full title wraps to two lines, and only the title truncates (the offline toast rule).
  - If the track isn't in the queue this client knows, the line reads "A track couldn’t play on <device>" without quotes, and the second line is the same.
  - Several per-track problems in a row collapse into one: "Some tracks couldn’t play on <device>".
  - The music keeps playing where it was: the old device stops only once the new one has started.
- **This device (iOS R85):** rename lives on the W5 Sessions page, not in a Settings row. The "This browser" / "This computer" card's row gets a 32px "Rename" pill where other rows have Sign out. It opens the W5 dialog "Rename this browser" / "Rename this computer": the name field (prefilled, focused), the footnote "Your other devices show this name in Play on.", and Cancel / Save. Save calls `PATCH /api/devices/{id}`. An empty name restores the system default. Session rows show device names as Play on does (for example "iPhone 17 Pro", "saturn").
- **A failed transfer closes the Play on menu** before its banner shows.
- **Contrast on art (iOS eaa4825):** wherever the device pill sits over cover art, its glass fill is rgba(10,12,16,.82) in every state, so the accent text keeps 4.5:1 over bright covers. That's the narrow (<768) Now playing top bar on web. On that dark glass the pill's text and glyph use the dark scheme's accent text, hsl(h 85% 85%), in both themes, as iOS does and like the fixed-light round buttons beside it. Those round buttons (collapse, ···) take a rgba(10,12,16,.55) fill on art, so their #F4F6F8 glyphs keep at least 3:1 over a white cover (measured 2.2:1 at the old fill on Amber). In the desktop player bar the pill sits on the bar's own surface, so it's unchanged. Accent pills (Play here, Save) always take the cover accent, never a fixed coral.
- **Rename fails:** the dialog stays open and the footnote is replaced by "Couldn’t rename this browser. Try again." ("this computer" on desktop) in the error colour (#FF8A80 dark / #A3352E light).
- **Desktop hosting the server:** quitting it takes the server away. Remotes then show the W7 offline state (the Offline pill), not "went offline".
- **Remote-only devices** (`canPlay` false) are left out of the menu.
- **Device order in the menu:** this device first, then the active device, then the other online devices by `lastActiveAt`, newest first. Offline devices aren't listed.
- **Narrow (<768, web touch layouts):** Play on opens as a bottom sheet (the house rule for touch, as on iOS R84), not the 280px anchored menu. It has the same rows, the volume row under the active device, and a grabber, and it scrolls inside the sheet up to 70% of the height.
- **Mini player (desktop):** no Play on control. Its artist line always stays the artist, also while another device plays (revised 2026-12-06; the user: "Aha, then I missed that when I approved the design. This design is a regression.").
- **Narrow web mini player (<768):** the artist line stays the artist too, as on desktop (the user, 2026-12-06, choosing between the device line and the artist: "3. Right, same as desktop."). The device shows in Now playing's Play on pill.

## Round W9: this computer can't play audio (2026-12-04, desktop; boards `AvaCantPlay`, `AvaCantPlayMenu`)

This happens when the desktop app's audio engine (libmpv) doesn't load: the DLL is missing, broken or the wrong architecture. The app still opens, so the user can browse and play on other devices.

- **Hub:** register with `canPlay: false`. Other devices then leave this computer out of their Play on menus (remote-only devices aren't listed).
- **Play here:** Play, Shuffle, a track double-click or Play next/Play later with nothing playing elsewhere start nothing. No queue loads and the player bar doesn't move. Instead the W8 banner shows:
  - "This computer can’t play audio" / "Coral can’t find libmpv. Reinstall Coral to fix it." On Linux: "Coral can’t find libmpv. Install it with your package manager." When it loads but fails on Linux: "Coral can’t load libmpv. Install it with your package manager." ("Update it" for the older-version reason), following the W11 dialog's Linux rule.
  - When another device is online, it has a 32px "Play on…" pill that opens the Play on menu. With no other device online, there's no pill.
  - It shows again on each attempt and disappears like the other W8 banners.
- **Where "Play on…" opens:** from the banner itself. The W8 device menu (280px) anchors to the pill, right-aligned with it, with its bottom 8px above the banner. The banner stays while the menu is open. This works whether or not the player bar is showing; the player bar stays hidden until something plays.
- **Picking a device there** plays what the user just tried to play (the album, playlist or tracks, from the track they picked) on that device. The menu and banner then close, and the player bar appears in remote mode.
- **While another device plays,** the controls drive that device as usual (W8 remote mode), so nothing changes there.
- **Play on menu:** "This computer" stays first but is disabled at .4 with "Can’t play" trailing, so the user can see why it isn't picked. The other online devices work as usual. Picking one plays there (`Transfer` with `play: true`).
- **No sticky banner and no Settings line.** It only shows when the user tries to play here.

## Round W10: can't reach Coral before sign-in (2026-12-05, web; boards `WebCantReach`, `WebCantReachDev`)

The Overseer asked for this after a bug the user reported. Under `bun run dev` the usual cause is the dev proxy pointing at an API that isn't running.

- **Trigger:** before sign-in (on the sign-in, setup and first-user pages), `/api` answers 502, 503 or 504, or the request fails with a network error. That includes the page's first status check and a submit.
- **The state replaces the form:** the logo and "Coral" stay, then "Can’t reach Coral" (22/700), then "The server isn’t answering. It may be starting up or offline." (15/20 secondary), then a full-width accent "Try again" button, which reads "Trying…" while it runs. It uses `role="alert"`. It has no glyph, because the logo already sits above it.
- **Coming back:** it also retries on its own every 10 s. When the server answers, the form returns with the username the user typed kept. The password is cleared.
- **Development builds only** (`import.meta.env.DEV`): under the button, a hairline card in 13/18 secondary reads "**Development build**" (in the text colour) and then "The API proxy points at <target>. Set CORAL_API to your Coral server, then restart bun dev." <target> is the proxy target that Vite logs. Production builds never show it.
- **After sign-in:** keep the W6 card ("Can’t reach the server." …) as it is. It matches iOS and the Offline pill rules. Development builds add the same proxy line under that card's text.
- The wrong-password line ("Username or password is incorrect") is unchanged. "Couldn’t reach the server." no longer appears as an inline form error.
- Contrast, measured on the renders: the secondary line is 5.1:1 dark and 5.2:1 light, and the dev card is 6.0:1 dark and 6.4:1 light.

## Round W11: libmpv startup dialog (2026-12-05, desktop; boards `AvaAudioEngineDialog`, `AvaAudioEngineLoadFailed`, `AvaAudioEngineStartFailed`)

The user asked in the desktop worker's session: "Please present a message box in error state if libmpv can't be found instead of crashing silently." They chose a startup dialog in addition to W9.

On the first draft they said: "That warning isn't descriptive enough. We fail to start the audio engine because the player can't find libmpv." They approved the revision via the approval notifier: "1, Much better." (artifact LTZLGWEsG3v5FUC1XYy2zU).

- **When and where:** every launch where libmpv fails. It's the W5 dialog (440px, r16) on the scrim over Home, after the main window appears.
- **Error look:** a 32px warning glyph in the error colour above the title. The title is in the text colour.
- **Body:** 15/21 secondary text, then a hairline detail box (13/18 secondary, first line 600 in the text colour, wrapping anywhere, no monospace), then "Reinstall Coral to fix it." On Linux, where libmpv comes from the distribution, the last line is "Install libmpv with your package manager, then reopen Coral." (NotFound and LoadFailed) or "Update libmpv with your package manager, then reopen Coral." (the older-version reason). No distro-specific command: package names differ (libmpv2, mpv-libs, mpv). StartFailed keeps "Reinstall Coral to fix it." everywhere.
- **Copy by the engine's `Kind`:**
  - **NotFound:** title "Coral can’t find libmpv". Body: "libmpv is the library Coral plays audio with. Without it, music can’t play on this computer, but you can still browse and play on your other devices." Box: "Looked for libmpv-2.dll in" / "<Coral’s folder> and the system’s library path". The file name follows the platform.
  - **LoadFailed:** title "Coral can’t load libmpv". Body: "libmpv is the library Coral plays audio with. It’s installed but didn’t load, so music can’t play on this computer. You can still browse and play on your other devices." Box: the path, then a plain reason ("It was built for a different processor." / "It’s missing a library it needs." / "The system blocked it."). The raw loader text goes to the log only. An unrecognised error shows the path alone. A missing symbol (an older libmpv) gives the reason "It’s an older version Coral can’t use."
  - **StartFailed:** title "Coral can’t start libmpv". Body: "libmpv is the library Coral plays audio with. It loaded but didn’t start, so music can’t play on this computer. You can still browse and play on your other devices." Box: "libmpv said" / the mpv error string. With no error string, the box is the single line "It couldn’t create a player."
- **Buttons:** "Show log" (glass) opens the log folder with coral-desktop.log selected, and the dialog stays open. "Continue" (accent) closes it. Enter and Esc close it, and focus starts on Continue.
- **Afterwards:** W9, whose banner now reads "This computer can’t play audio" / "Coral can’t find libmpv. Reinstall Coral to fix it." (for LoadFailed: "Coral can’t load libmpv. …"; for StartFailed: "Coral can’t start libmpv. …").

## Track rows lose the ··· button (2026-12-05, web and desktop)

The user, via the approval notifier: "1. All rows should lose the menu, it's not idiomatic on the web and users expect to be able to right click on most items. Let me know if you disagree."

- **Mouse layouts (web ≥768px, all desktop):** no hover ··· on any track row. That covers album, playlist, artist, search, favourites, recently played, Queue, the playing row, and Up next in the Now playing panel. Right-click opens the same W4 menu, anchored at the pointer. Rows don't reserve the button's space, so the duration sits at the row's right edge.
- **Keyboard:** on a focused row, the Menu key or Shift+F10 opens the same menu, anchored at the row. The row's accessible description mentions it ("Actions: Shift+F10").
- **Kept:**
  - The narrow (<768) web layouts keep the ··· on rows, because touch has no right-click. A long press also opens the menu there, and right-click works too (the user: "Web on phone sized screens is fine, but allow for right click functionality too."). Every way in (···, long-press, right-click) opens the same narrow R34-style menu, anchored at the ··· or at the finger or pointer. It isn't a docked sheet.
  - Page headers (album, playlist, artist) and the Now playing panel's header keep their round ··· button. The user: "Yes, they should."
- **Touch screens on desktop (Windows):** press-and-hold, Windows' own right-click gesture, opens the same anchored W4 menu at the finger, like right-click.
- The boards still show the hover ···. This section wins over them.

## Round W12: player bar links and the ··· menu (2026-12-05, web and desktop; boards `WebPlayerBarMore`, `WebPlayerBarTitleHover`, `AvaPlayerBarMore`)

The user asked (relayed by the Overseer): "Clicking on the artwork should take you to the album, clicking on the title should take you to where the play was initiated from, clicking on the artist should take you to the artist page. Replace the heart icon with a menu item that contains a context menu that has the same items as the iOS app." They approved the draft via the approval notifier: "The designs look great!" (artifact N1btVfAhUvnws9XWoJE38k). Their answers to the menu choices were "1. Yes. 2. Yes. 3. Add to Playlist is relevant.", "Play next is irrelevant as it's currently playing. Download is relevant only if the desktop client isn't running its own server." and "No download on web please."

- **Artwork** opens the track's album.
- **Title** opens where playback started (`context` in the playback state): the album, playlist, artist, Favourites, Tracks, discography, or search (with the query restored). A tooltip names it, e.g. "Playing from Late night rollers". If that place has no page or is gone (a deleted playlist, recommendations, `None`), the title opens the album and has no tooltip.
- **Artist line:** each artist name is its own link to that artist, so no chooser is needed. It stays the artist line while another device plays (W8, revised 2026-12-06).
- **Hover and keyboard:** the title and artist names underline on hover, and the artwork darkens slightly. Each has a focus ring. Tab order: artwork, title, artists, ···.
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
- **Not in the menu:** Play next (the track is already playing) and Equalizer (web and desktop have none).
- Phone-sized web keeps the mini player; Now playing there keeps its own iOS-style ··· menu.
- The boards show the final menu: web without Download, desktop (server on another machine) with it.

## Round W13: the Up next panel drops the artwork (2026-12-05, web and desktop; boards `WebUpNextPanel`, `AvaUpNextPanel`)

The user, from a screenshot of the desktop app: "The artwork should not be duplicated in the queue screen." They approved the draft via the approval notifier: "Looks great." (artifact Jr49cFkaSt2zs1PxtPAt14).

- **Replaces the W1 Now playing panel** (360px right column, mouse layouts). It has no cover sleeve and no title / artist / heart block. The player bar already shows them, and its ··· (W12) has favourites.
- **Header row** (40px, top padding 16): "Up next" (22/28, 700), then a **See all** link (15/600, accent) to the Queue page, then the round × button ("Close Up next"). The panel's ··· button is gone, and W12's player bar ··· replaces it. This overrides the "Now playing panel's header keeps ···" line under "Track rows lose the ··· button".
- **Then:** the next six tracks (autoplay items hidden), then "More like this" (17/22) with the ∞ autoplay toggle and its tracks, as before. The cover-tinted wash background stays.
- **Nothing queued after the current track:** the header stays, then one line, "Nothing up next." (15/20 secondary), then More like this.
- The player bar's toggle, ×, and Esc open and close it as before. At tablet width it still overlays.
- **Phone-width web** keeps the full-screen iOS-style Now playing with the big cover.
- Contrast, measured on the renders: See all is 5.3:1 dark and light. Track titles are 8.2:1 dark and 12:1 light.

### Rulings after the W12/W13 web build (2026-12-05, Web design; both clients)

These are behaviour details the spec left open. The web build settled them and Web design approved; desktop follows them too.
- **Find similar tracks** opens the Up next panel and scrolls to More like this. This is the counterpart of iOS scrolling Now playing to its similar tracks.
- **Title tooltip:** shows after 500 ms of hover, or at once on keyboard focus. Hides on leave, blur or click. Screen readers get "Playing from …" as the link's description.
- **Tooltip names:** an album, playlist or artist context uses its name. Favourites, Tracks, Search and Discography use those words. When the artist context isn't one of the track's artists, the title still opens that artist, with no tooltip.
- **Artists in the menu:** ordered Main, then Featured (the API's Guest), then Remixer.
- **Right-click** on the player bar's track opens the same W12 menu.
- **Menu position:** right-aligned to the ···, kept 8px from the window edge.
- **W13 empty lines** ("Nothing up next." and the not-analysed line): 15/20 secondary, aligned with the row text. See all stays visible when nothing is queued.

### Light-mode album glow ends above the track list (2026-12-05, web and desktop)

The Desktop implementation session found this during the Overseer's QA. In light mode, on a dark cover (e.g. Double Cup), the glow (blurred cover at .5) darkened the band behind the track list. Secondary text there measured 2.4–4.3:1. The user approved the fix via the approval notifier: "2. Yes."

- **Light only:** the glow's mask fades to 0 by the bottom of the page header (the Play / Shuffle row). The track list and everything below it sit on the plain light wash.
- **Dark** is unchanged.
- This applies to album, playlist and artist headers, wherever the glow is drawn.
- **Board bug, don't copy it:** the boards rotate the glow image 180° but keep its mask, so the mask runs upside down. The glow is strongest at its bottom edge (the end of the wash box, y≈640 on an album) and leaves a hard step there.
  - Light: the mask is 0 at the glow's top, full by 60% of the header's height, and 0 at the header bottom.
  - Dark: keep today's look, but fade the last ~20% of the glow box to 0 so there's no step.
  - No visible one-row step bigger than 2 levels (web d707537).
- Desktop blur matches the web's blur(60px). Avalonia's σ = 0.289·r + 0.5, so set the radius to match.

### Sidebar highlight and the ∞ button (2026-12-05, Web design; both clients)

- **One sidebar row lights at a time: the most specific one.** On a playlist page, the playlist's own pinned row lights, not Playlists (as Favourites and Recently played already do). Playlists lights only on the Playlists list. An album or artist page reached from a playlist lights Albums or Artists.
- **∞ (autoplay) in Up next and Now playing:** on is the accent fill with the on-accent glyph. Off is the pill fill with the text-colour glyph (≥3:1). It is never white on a pale fill. A track not yet analysed doesn't disable it: the autoplay setting is shown as it is.

## Round W14: Discography pills filter (2026-12-05, web and desktop; boards `WebDiscographyAll`, `WebDiscographyEPs`)

The user, about iOS (relayed by the Overseer): "The discography section of the artist page is designed poorly, show all types by default and only use the pills to filter." They approved this version for web and desktop via the approval notifier: "Discography pill filters are approved." (artifact P73QS8FHoVTJRMGHBfyFgV).

- **Pills:** All, then Albums / EPs / Singles / Featured in. A type only gets a pill if the artist has releases of it. They use the W3 segment style: the selected pill has the text colour fill, the others the pill fill. They're single-select, with `aria-pressed`.
- **All**, the default, lists every type under its 22/700 heading, in that order.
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

## Round W16: no cover vs loading (2026-12-05, web and desktop; boards `WebNoCoverSheet`, `WebAlbumNoCover`)

The user (relayed by the Overseer): "Web / Desktop doesn't have a default placeholder artwork for releases with no artwork like the iOS app does." They approved this via the approval notifier: "Yes, covers are approved." (artifact YGrPNkvVLZgnxzMhxf9w6R). It ports iOS R16NoCover (`NoCover`, Images.swift).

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
  - Up next rows and the player bar (56);
  - track rows with art (40);
  - sidebar (32);
  - the desktop mini player;
  - phone-width Now playing (full width);
  - search results;
  - the menus' and dialogs' small art.
- **Playlist mosaics:** each missing quarter is the tile with square corners, and the note follows the 28 px rule. A playlist with no covers at all is a single no-cover tile.
- **Wash:** a release without a cover uses the coral default hue, the same as when nothing is playing.
- **Desktop system surfaces** (Windows SMTC thumbnail, macOS Now Playing artwork): the flat iOS image, a #2A3039 → #1A1F26 vertical gradient with the note at 36% of the width in #9AA3AE.

## Round W15: album card hover, play and ··· (2026-12-05, web and desktop; user: "1. Approved."; boards `WebAlbumCardHoverDominant`, `WebAlbumCardMoreDominant`, `AvaAlbumCardMoreDominant`, `WebAlbumCardDominantSheet`)

The user asked: "On web/desktop, show a play button + menu like the old React Native codebase used to when hovering over an album card." The first draft (a white button) was rejected ("The background is too bright and the play glyph is not centered"). Muted corals were tried, then: "Take the dominant color from the artwork instead." The final design was approved.

Mouse layouts only (touch has no hover; cards there are unchanged). Applies to album cards and playlist cards.
- **Hover** over the artwork: a black overlay at 30% on the artwork (radius as the art). Keyboard focus on the card shows the same state.
- **Play** is a 48 px circle in the middle. Clicking it plays the release from the start without opening it. If that release is playing, it shows pause and stays visible without hover.
  - **Colour:** the cover's dominant colour. Bin the cover's pixels (ignore L < 8% and L > 95%) into 18 hue bins plus grey (chroma < .08) and take the bin with the most area, counting half of each neighbour bin. Use grey only when coloured pixels are under 12% of the cover. Average the hue of that bin. Then cap saturation at 40% and clamp lightness to 32–72%. Playlist cards use their mosaic image. Reference: `dom.py` in the design scratchpad, copied below.
  - **Triangle:** 22 px, dark #10141A or white, whichever has more contrast on the circle (the lowest across the test library is 4.6:1). The glyph's bounding box is centred in the circle: the path is nudged left (translate(-0.9 0) in a 24 box), since the play path's box sits right of centre.
  - **Edge:** inset 0 0 0 .5px rgba(255,255,255,.14) and shadow 0 4px 14px rgba(0,0,0,.3).
- **···** is a 32 px round button 8 px from the top-right corner, rgba(10,12,16,.55), white glyph; .75 while its menu is open. It opens the album menu below it, right-aligned: Play next, Add to queue, Add to playlist ›, Add to favourites, separator, Go to Artist (W4 menu, 248 px wide). Right-click on the card opens the same menu at the pointer.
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

## Refactoring UI rules (2026-12-05, web and desktop; audit `docs/design/review/web-refactoring-ui-audit.md`; user approved by screen)

The user read the before/after boards (Home, Up next, Settings, empty Playlists, album menu, delete dialog) and approved them, except where noted. These rules apply everywhere, not only on those screens.
- **Corner radii:** 4 (small art in rows and the sidebar), 8 (cards, cover art, rows, fields, buttons with text in a rectangle), 12 (menus, panels, toasts, settings groups), 16 (dialogs), full (pills, round buttons). Pills use a full radius instead of half their height. 1–2 px stays only on hairline bars (progress, sliders).
- **Spacing:** gaps and padding come from 4, 8, 12, 16, 24, 32, 48, 64. Values between two steps go to the larger one (10→12, 14→16, 20→24, 28→32). Fixed sizes (52 px rows, 36 px menu rows, 64 px top bar) are sizes, not spacing, and stay.
- **Type sizes:** 12, 13, 15, 17, 22, 28, 34, 48 (plus 10 for tablet rail labels), matching iOS. 14 becomes 13 (sidebar playlist names, avatar initials), 20 becomes 22, 37 becomes 34.
- **Shadows**, four levels; inner hairlines are separate and unchanged:
  - 1, raised (buttons, art): dark `0 1px 2px rgba(0,0,0,.30), 0 4px 12px rgba(0,0,0,.22)`; light `0 1px 2px rgba(17,24,33,.10), 0 4px 12px rgba(17,24,33,.10)`.
  - 2, menus and toasts: dark `0 2px 6px rgba(0,0,0,.28), 0 12px 40px rgba(0,0,0,.45)`; light `0 2px 6px rgba(17,24,33,.08), 0 12px 40px rgba(17,24,33,.18)`.
  - 3, panels over content (tablet widths): dark `0 1px 4px rgba(0,0,0,.20), 0 20px 56px rgba(0,0,0,.50)`; light `0 1px 4px rgba(17,24,33,.06), 0 20px 56px rgba(17,24,33,.22)`.
  - 4, dialogs: dark `0 24px 72px rgba(0,0,0,.60)`; light `0 24px 72px rgba(17,24,33,.28)`.
  - Accent glows under coloured buttons are not elevation and stay as they are.
- **See all** links are text colour, 600, everywhere (Up next's was accent).
- **Settings groups** in dark keep their fill and lose the 1px border; light keeps the hairline.
- **Empty Playlists:** with no playlists, the sort button and the top-right New playlist button are hidden. The New playlist row with its explainer is the only call to action.
- **Not adopted:** the quiet Sign out (the user: "Settings, I prefer the old sign out button", so it keeps its full-width card with error-coloured text) and the 960 px track-list cap (the user: "Keep the tracklisting full width"). The delete dialog already used the error colour and is unchanged.
- **Secondary text on cover-tinted surfaces** (album, playlist and artist pages, Home's wash, the Up next and Now playing panels, and the sign-in and setup screens, whose wash uses Coral's own hue) takes the cover's hue instead of the fixed grey: dark hsl(h 22% L), with L the lowest value at which it measures ≥4.6:1 on the wash's top band (lum .075, where the header's details line sits; corrected from .055 after the web build measured 4.18–4.37:1 on real covers); light hsl(h 25% L), with L the highest value at which it measures ≥4.6:1 on the wash top hsl(h 32% 84%). Check it on the pixels: the lowest measured on the boards is 4.9:1.

## Round W17: album page header (2026-12-05, web and desktop; user: "Revised album page is approved."; boards `WebAlbumW17`, `WebAlbumW17Light`)

From the user's review: "Move the album title / artist / metadata to the top of the artwork like the old Coral design and keep the buttons where they are." "Keep the tracklisting full width." "A separator of sorts between Sonically similar and More by Lenzman might be worth having."
- **Header:** the 232 px cover, then a column the cover's height. The title (48/56, 700), the artist (17/24, 600) and the details line (13/18, secondary, gap 4) sit at the top of the column. The title's cap height lines up with the cover's top edge (margin-top −6 px). The buttons (Play/Pause, Shuffle, ♡, ···) sit at the bottom, level with the cover's bottom edge (justify-content: space-between). Titles wrap to at most two lines, then end in "…".
- **Track list:** full width, unchanged. There's no width cap.
- **Separator:** between Sonically similar and More by <artist>, a 1 px rule in the divider colour (dark rgba(255,255,255,.08), light rgba(17,24,33,.10)) across the content width, 32 px above the next heading. It's decorative (aria-hidden).
- Playlist pages use the same header layout. The artist page header is unchanged.

## Sign in and Sign out share one button (2026-12-05, web and desktop; the user, via the Overseer: "One thing I noticed was that the sign in / out buttons were inconsistent. Both should use the design of the sign out button in settings.")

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
Album and playlist headers, and anywhere else a total length shows. The Overseer's QA found a 24-second album reading "0 min".
- **Under a minute:** seconds, "24 sec".
- **Under an hour:** whole minutes, rounded down: "39 min".
- **An hour or more:** "1 h 15 min", with minutes rounded down; a whole hour is "2 h", never "2 h 0 min". Never "hr".
- An empty playlist leaves the length out: "Playlist · 0 tracks".
- Track-row durations (3:41) don't change.

## Round W18: disc headers on multi-disc albums (2026-12-05, web and desktop; matches iOS AlbumView; user, via the Overseer: "Disc headers are approved."; boards `WebAlbumDiscs`, `WebAlbumDiscsLight`, `WebAlbumDiscsNarrow`)
The VM's QA run found a two-disc album listing tracks 1…14, 1…15 with nothing between the discs.
- **When:** only when the album's tracks have more than one distinct `discNumber`. A one-disc album has no header (as now).
- **Text:** "Disc 1", "Disc 2". The API has no disc titles, so there are none.
- **Style:** 13/18, 600, secondary colour (the cover-hue secondary on the album wash), left edge aligned with the track numbers (row padding 12; 16 at narrow widths). A 32 px tall heading (`h3`, so screen readers can jump between discs).
- **Spacing:** 8 above the first disc's header, 24 above each later one; the rows follow directly.
- **Untagged discs:** discNumber 0 or missing counts as disc 1, as the server's sort does (so a 0/1 album never shows "Disc 0").
- **Numbers** restart per disc, from each track's own track number, as now. Play order is unchanged (disc, then track, the server's `sortIndex`).
- **Narrow (<768):** the same header, inside the list, scrolling with it (not sticky).
- Playlists never show disc headers.

## Round W19: artist merge and "never split" names, chosen by the user (2026-12-05, web and desktop, admin only; revised after the user's note; user: "2. Yes." (approved) and "3. Yes." (push); boards `WebSettingsDupEntry`, `WebDuplicateArtists`, `WebMergeDialog`, `WebJoinDialog`, `WebArtistMenuMerge`, `WebMergePicker`, `WebMergedToast`)
The user, on the backend's automatic merge of spelling variants: "3. No, tell the designers to design an explicit artist merging feature." Then: "I want this feature to also allow us to merge together artists who frequently appear together, like "Pola & Bryson" and include them in a "no-split" rule". Nothing changes unless an admin chooses it.
- **Settings › Server › Manage artists** (admin only, after Sound analysis; was "Artist names"). Redrafted 2026-12-06 to the user's outline ("The copy and instructions are hard to parse. # Manage artists …"); board `WebManageArtists`.
  - **Header:** the 34/700 title "Manage artists", no button. Under it, 15/22 secondary: "Coral found artists you can merge." (the user) Board `WebManageArtists`.
  - **Different spellings for the same artist:** 17/600 heading, no count (the user: "Please remove the numbers after the headings"). One 56px row per group: the names (most releases first) joined with " · ", under them "5 releases". On the right **Keep apart** (quiet text button) and **Merge** (pill; opens the Merge dialog, which asks which name to keep). The card ends with a 48px row "+ Merge other artists…" (15/600, accent, plus icon, hairline above) that opens the merge wizard with nothing ticked (the user chose this entry point: "A is the one!"). With no spelling suggestions, the card holds only this row.
  - **Frequent collaborators:** same rows for names the indexer splits ("Pola & Bryson"), under it "Credited together on 84 tracks", most first. **Keep apart** and **Merge** (opens the Make one artist dialog). The card ends with a "+ Make one artist…" row, styled like "+ Merge other artists…", which opens the Make one artist dialog with an empty name. The section is always shown.
  - **Merged artists:** every merge and make-one-artist together, newest first, showing the latest 3. Row: the kept name; "From <other names, joined with and> · 5 Dec"; **Undo** as a quiet accent text button (unmerges, or splits again). Under the card, left: "N groups kept apart · **Show**" ("1 group kept apart"; a group can hold 2 or more names); right: **Show all N** when there are more than 3. Both expand in place and change to **Hide** / **Show fewer**. Show adds a "Kept apart" card below with the same rows (the names joined with " · "; the date; Undo, which returns the group to its suggestions list).
  - With no suggestions in a list, its card holds only its + row; with none in either, the intro reads "Coral checks your library for artists you can merge." (the user: "No duplicates found can be removed."). Sections are 48px apart; rows inside a card touch.
  - Toasts: "Merged into X", "X is one artist", "Kept apart: <names>", each with Undo.
- **Merge wizard** (the user: "Design a wizard where users can search for artists to merge together which shows which releases get affected."); boards `WebMergeWizard1`–`3`. A W5 dialog, 520px, with "Step N of 3" (13/600 secondary) above each title. Launched from "Merge with…" in an artist's menu, with that artist already ticked, and from "+ Merge other artists…" on Manage artists, with nothing ticked.
  1. **Choose artists to merge:** "Search for artists. Tick the ones to merge." A search field, then up to 8 results: checkbox, person tile, name, release count. Ticked artists stay ticked when the search changes. Footer left: "N artists chosen". Cancel / Next; Next is disabled until two are ticked.
  2. **Choose the name to keep:** "The merged artist gets this name." Radios with release counts; the name with the most releases is preselected. Back / Next.
  3. **Merge into <name>:** "M of N releases will change artist." Two groups, each newest first, under 13/600 secondary labels: "Changes artist" (title; "2022 · Single · 1 track"; on the right "<old name> → <kept name>") then "No change · N" (the rest, nothing on the right). The list scrolls inside the dialog (max 400px). Board `WebMergeWizard3Grouped`. Back / Merge.
  - After Merge: the dialog closes and the toast "Merged into <name>" with Undo shows; the merge is listed under Merged artists.
- **Make one artist dialog** ("Make Pola & Bryson one artist"): a Name field, prefilled with the tag's spelling and editable; a checked box "Also merge “Pola and Bryson”" (with "Same duo, spelled differently · 1 release") when another spelling exists; then "84 tracks move to Pola & Bryson. Pola and Bryson keep their solo tracks." Cancel / Make one artist (accent). Toast: "Pola & Bryson is one artist" with Undo.
- **Make one artist by name** (was Add a name…) uses the same dialog without the count or the Also merge box. The title is "Make one artist" while the name is empty and "Make <name> one artist" once typed. The body reads "Tracks tagged “<name>” will show as one artist.", and is hidden while the name is empty. Make one artist is disabled while the name is empty. If no tags contain the name, the field shows "No tracks have an artist tag containing “<name>”." in the error colour, and nothing is saved.
- **Merge dialog** ("Merge 3 artists"): "Keep the name" radio rows, each with its release count, the one with the most releases selected first. Then "All 5 releases will be under L-Side." Cancel / Merge (accent).
- **Merge with…** (admin only): the last item of an artist's ··· / right-click menu, after Discography. It opens the merge wizard with that artist ticked.
- **After merging:** a toast "Merged into L-Side" with Undo (same as Unmerge). Links to a merged-away artist open the kept one.
- **Merges are per server**, so every client shows the result after a refresh. The merged-away spellings stay searchable: "Dj Marky" finds DJ Marky.
- Desktop: the same screens in its Settings and menus. iOS: no merge controls; merged artists and never-split names show as one artist everywhere, and Undo/Unmerge/Split again happen on web/desktop. The kept artist's `releaseCount` counts the releases of all merged artists together, from the server.

## Round W20: More like this on the playlist page (2026-12-14, desktop, approved; boards `AvaPlaylistMoreLikeThis`, `AvaPlaylistMoreLikeThisLight`; the user: "The designs are approved.")

The desktop counterpart of iOS R19PlaylistRecs (plan `docs/plans/98-desktop-show-more-like-this-when-playing.md`).
- **Where:** under the playlist's track list, 48 above. Hidden for an empty playlist and offline.
- **Header:** "More like this" 22/700, with a 36px glass refresh circle on the right ("New recommendations").
- **Rows:** the playlist's 52px rows (40px art, title, artist, duration), then a 32px glass + circle ("Add <title> to this playlist"). Once added it is an accent circle with ✓ ("<title> added") until refresh. Click plays the track (open question in the plan: replace the queue, as iOS, or play without queuing). Right-click opens the W4 track menu.
- **Count:** 10 rows, then the "Show more" pill (+10, up to 50).
- **Empty:** "Coral hasn’t analysed these tracks yet." (15/20 secondary).

## Round W21: track radio (2026-12-14, web; boards `WebTrackMenuRadio`, `WebPlayingFromRadio`, `WebRadioNoSimilar`, `WebRadioUnavailable`, with Light variants; approved)

The user: "Missing ability to start 'track radio', an ephemeral playlist created from the track recommendations for a single track."
- **Track menu:** "Start radio" (radio glyph) after Add to queue. It replaces the queue with the track, then up to 50 similar tracks, and plays the track. Nothing is saved.
- **Playing from:** the title tooltip reads "Playing from <track title> radio". A radio has no page, so the title opens the playing track's album. Pages show Play, not Pause, while a radio plays.
- **Radio can't start:** the W4 toast with the track's cover, no action, 4 seconds. No similar tracks (404): "No similar tracks yet". Sound analysis unavailable (503) or another error: "Can’t start radio right now". The queue stays as it was.

## Round W21 on desktop: track radio (2026-12-14, desktop; boards `AvaTrackMenuRadio`, `AvaPlayingFromRadio`, `AvaRadioNoSimilar`, `AvaRadioUnavailable`, `AvaTrackMenuRadioOffline`, `AvaRadioOffline`, with Light variants; draft for the user's approval)

The desktop counterpart of W21 (plan `docs/plans/120-desktop-track-radio.md`). Same copy and behaviour as the web.
- **Track menu:** "Start radio" (radio glyph) after Add to queue in the right-click menu of library rows; not on queue or Up next rows, as on web. Not in the player bar ···.
- **Offline (W7):** the entry stays, greyed to .4. Clicking it shows the cloud-slash toast "You’re offline" / "You can start a radio when you’re back online.", as Download and New playlist do (shared offline rulings).
- **Playing from:** the player bar title tooltip reads "Playing from <track title> radio", and the title opens the playing track's album. Pages show Play, not Pause.
- **Radio can't start:** the W4 toast with the track's cover, no Undo, 4 seconds: "No similar tracks yet" (404) or "Can’t start radio right now" (503 or anything else). The queue stays as it was.

## Round W22: hide a track from recommendations (2026-12-14, web; boards `WebTrackMenuDontRecommend`, `WebTrackMenuRecommendAgain`, `WebDontRecommendToast`, `WebSettingsHiddenRow`, `WebHiddenTracks`, `WebHiddenTracksEmpty`, with Light variants; draft for the user's approval)

The user (QA): users want to exclude a track from recommendations, and manage the excluded tracks in Settings. Plan: `docs/plans/107-exclude-a-track-from-recommendations-ser.md`. Track radio (#97) is Round W21.
- **Track menu:** a last group with "Don’t recommend this track" (circle-slash glyph). On a hidden track it reads "Recommend this track again" (sparkle glyph). In a playlist it comes before the "Remove from playlist" group. The track menu is 272px wide (was 248) so the label fits; its right edge stays on the button's.
- **Toast:** the W4 toast with the track's cover. Hiding: "Hidden from recommendations" with Undo. Recommending again (menu or Settings): "Recommended again" with Undo. The track leaves More like this at once, and autoplay items of it that haven't played yet leave the queue.
- **Settings:** a row "Hidden from recommendations" (circle-slash glyph, count, chevron) under Sessions in the account card. It opens a W5 Settings page with the h1, then 15/22 secondary "Coral leaves these tracks out of More like this, radio and playlist suggestions.", then a card of 64px rows, newest first: 40px cover (r4), title 15px, "Artist · Album" 13px secondary, and a glass 32px "Recommend again" pill. The row leaves the list at once and the toast shows.
- **Empty:** the h1, then "To hide a track, open its menu and choose “Don’t recommend this track”." 15/22 secondary. The Settings row shows no count.
- **Narrow:** the menu item is in the iOS bottom sheet at the same place; the Settings page follows the same column.

## Round W23: hide a track from recommendations on desktop (2026-12-14, desktop; boards `AvaTrackMenuDontRecommend`, `AvaTrackMenuRecommendAgain`, `AvaDontRecommendToast`, `AvaSettingsHiddenRow`, `AvaHiddenTracks`, `AvaHiddenTracksEmpty`, `AvaHiddenTracksFailed`, `AvaTrackMenuDontRecommendOffline`, `AvaDontRecommendOfflineToast`, with Light variants; draft for the user's approval)

The desktop counterpart of W22, with the same copy and API. Plan: `docs/plans/118-desktop-exclude-a-track-from-recommendat.md`. The boards are the W22 boards in the desktop window frame (macOS for the menu and toast, Windows for Settings).
- **Track menu:** the W4 right-click menu (272px) with the W22 last group: "Don’t recommend this track" (circle-slash), or "Recommend this track again" (sparkle) on a hidden track. It comes before "Remove from playlist" and "Remove from queue". Rows have no ··· (rule "Track rows lose the ··· button").
- **Toast:** the W4 toast with the track's cover, as W22: "Hidden from recommendations" or "Recommended again", each with Undo.
- **Settings:** the W22 row under Sessions, and the W22 page and empty state, unchanged. The account line keeps the desktop's `host · role`.
- **Failed load:** the h1, then "Couldn’t load your hidden tracks." 13/18 secondary (board `AvaHiddenTracksFailed`).
- **Not in the player bar ···** (W12), as on the web.
- **Offline** (shared offline rulings): the menu item, the Settings row and the "Recommend again" pills are greyed (.4). A click shows the W4 toast with the cloud-slash: "You’re offline" / "You can change recommendations when you’re back online."
