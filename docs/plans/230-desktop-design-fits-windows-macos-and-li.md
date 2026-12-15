# 230: Desktop design fits Windows, macOS and Linux: settle where the README and the app differ

## Goal

The user's principle (2026-12-15): the design language comes from iOS, and each app feels at home on its platform.

- From iOS: colour, materials, type feel, tone, and what makes a component Coral's.
- From the platform: density, control sizes, menus, hover, focus, keyboard, pointer, dialogs and windows.

#229 did this for the web and settled `docs/design/web/README.md` to match Coral.Web. This task does it for Coral.Desktop:
1. Compare the README (shared parts and "Desktop") with `src/clients/Coral.Desktop` (`App.axaml`, `Theme`, `Views`). Every difference is in the tables below, with the three "code:" remarks.
2. Choose per difference. The web's value (the README after #229) is the default where Windows, macOS and Linux agree. A value differs per system only where the systems differ.
3. After this, the README and the code say the same thing. No "code:" remarks remain.
4. List where the app feels like an iPhone or a web page on a desktop. Nothing there changes here.

## How the choices were made

- **Same as the web by default.** Sizes, spacing, radii and colours are not platform things. Where the desktop differs from the README without a reason, the code changes to the README's (the web's) value. That is most rows.
- **The code wins** where Avalonia draws differently from a browser (text line boxes, no backdrop blur inside a window, no outline offset), or where the desktop value follows the spacing scale and the README's does not (README-only desktop lines, like Downloads).
- **Per system** only for window chrome, dialog button order and the system title bar on Linux.
- **Not built on desktop** (playlist cover glow, the empty playlist state, Queue glow and drop line, the paused ring dot): a feature, not a value. The README lists them as "Not on desktop yet". Building them is a follow-up (open question 1).

"README" in the Choice column means the code changes. "Code" means the README line changes. "New" means neither had it.

In the Web column, "= README" means the web has the README's value, and "—" means the web has no such thing.

## The table

### Tokens (App.axaml, Palette.cs)

| What | README | Code | Web | Choice (all systems unless said) | Why |
|---|---|---|---|---|---|
| Token home | "Palette.cs holds the fixed ones", "code:" pointer in the intro | `App.axaml` theme dictionaries hold every brush. `Palette.cs` is used only for the wash's ground stop | CSS variables | Code. README names `App.axaml`. `Palette.cs` keeps only Ground (its unused fields go) | One source of truth |
| Palette.cs `Hover` `.08` remark | remark | unused (`RowHover` is `.06`) | `.06` | Code (remark goes) | Nothing differs on screen |
| Menu and dialog edge, light | `.10` | `.12` (`MenuEdge`) | `.10` | README | Same as the web |
| Slider track, light | `.10` | `.14` | `.10` | README | Same as the web |
| Field (search, Find in tracks), light | `.06` | `.07` | `.06` | README | Same as the web |
| Grid/list switch track | Row hover fill | `.04` (`SegTrack`) | Row hover fill | README | Same as the web; one token less |
| Glass pill edge (pills, round buttons) | top highlight `.18` dark, `.5px .08` light | never drawn (`PillSheen` unused) | drawn | README: pills, glass circles, Cancel, small pills get the edge | Part of the iOS glass material |
| Menu and tooltip surface | glass `.88` + blur 30 | solid `#1E232B` / `#F6F8FA` | glass | Code | Avalonia popups can't blur what's behind them |
| Toast and banner surface | floating glass `.42` + blur | the menu surface | floating glass | Code | Same reason. `.42` without blur is unreadable |
| Field focus ring and caret | accent text (dark), accent fill (light) | fixed coral `BrandRing` | accent | README. Caret: the text colour | Same as the dialog's primary button |
| Download quality: chosen ring | accent text / fill | `BrandRing` | — | README | Same rule as the field |

### Window and chrome (MainWindow)

| What | README | Code | Web | Choice per system | Why |
|---|---|---|---|---|---|
| Who draws the window frame | the app, r12 (mac) / r8 (Win), own edge and shadow | the OS draws corners, edge and shadow | — (the browser) | Code: the system's own corners, edge and shadow everywhere | Each OS draws its own frame; ours would look wrong next to other apps |
| Linux title bar | own chrome | the system title bar (no extended client area); sidebar top padding 24 | — | Code: Linux keeps the system title bar and its buttons | GNOME, KDE and others each draw their own; Coral can't match them all |
| macOS | traffic lights over a 52px sidebar strip, AcrylicBlur | same | — | Code (no change) | |
| Windows | Mica, 44 top padding, 46×32 captions | same | — | Code (no change) | |
| Windows caption glyphs at rest | text colour, stroke 1.2 | secondary, stroke 1.25 ("Code:" remark) | — | Text colour (README), stroke 1.25 (code) | Windows 11 draws them in the text colour; 1.2 vs 1.25 is not visible |
| Sidebar blur numbers (60/1.7, 90/1.3) | "how the design shows it" | the OS blur | — | Code: line goes | The OS blurs; the app sets only the tint |
| Window size | drawn at 1440×900 | 1440×900, min 1024×640, shrinks to the screen's work area, centred | — | Code, as a rule | Already the behaviour |
| Double-click the top strip | not said | maximizes on Windows; macOS handles its own title strip | — | Code, as a rule | Each system's own behaviour |

### Focus, keyboard, menus

| What | README | Code | Web | Choice | Why |
|---|---|---|---|---|---|
| Focus ring | 2px, offset 2, accent | 2px on the control's edge, text colour | outline offset 2, accent | Code, for desktop | Avalonia has no outline offset; the text colour reads on every cover, like Windows' own focus |
| Menu under a button | 4 under | 6 | 4 | README | Same as the web |
| Context menus | the same styled menu on macOS and Windows | same, Linux too | — | Code, adds Linux | One menu; see the report for native macOS menus |
| Tooltips | title tooltip: padding 8 12, r8, 13/18, the menu surface, level 2 shadow | Fluent's default tooltip for every tooltip | the title tooltip only | README look for every desktop tooltip | Coral's surface; Fluent's grey box looks foreign on macOS and Linux |
| Scrollbars | not said | overlay bars that hide (all), but the sidebar list has none | hidden in the sidebar | New: the overlay scrollbar everywhere, sidebar list too | Desktop users expect to see where a long list is |

### Shell, toasts, dialogs

| What | README | Code | Web | Choice | Why |
|---|---|---|---|---|---|
| Toast padding | 0 4 0 8 with Undo, 0 16 0 8 without | 8 8 8 12 always | same as README | README, with 8 top and bottom (a desktop toast can wrap to 2 lines) | Same as the web |
| Undo | 32 tall, 0 12, r8 | 34, 0 16, r17 | README | README | Same as the web |
| Banner padding | 12 12 12 16 with a button, 12 16 without | the toast's 8 8 8 12 | README | README | Same as the web |
| Banner width | 520 | 480 (toast), 560 (can't-play banner) | 520 | README 520; the can't-play banner keeps 560 | Its second line stays on one line |
| Toast position | 20 above the player bar | 24 | 20 | README | Same as the web |
| Small pills (Sign out, Rename, Recommend again, Change, Merge, Add) | 32 tall | 34, r17 (Rename overrides to 32) | 32 | README | Same as the web |
| Quiet and accent text buttons (Keep apart, Undo, Show) | not said | 34 tall | 32 | 32 | Same row as the small pills |
| Up next toggle when on | Pill fill, accent glyph | no on state | README | README | Same as the web |
| Dialog button order | right-aligned, Cancel then primary | same everywhere | — | macOS and Linux: Cancel, then primary. Windows: primary, then Cancel | Each system's own order (Windows: OK Cancel; macOS and GNOME: Cancel OK) |
| Make one artist dialog width | 420 | 480 | 420 | README | One dialog width |
| Merge dialog width | 420 | 440 | 420 | README | One dialog width |
| Dialog top | 260; libmpv 250; download quality 230 | 260; 240 for the taller ones (libmpv, download quality, merge, make one artist) | — | Code | One top for the taller dialogs; no visible gain from 10px steps |
| Merge wizard buttons | not said | Cancel or Back, then Next or Merge | Cancel or Back, then Next or Merge | Code, on every system | Back stays before Next, as a path reads |
| libmpv detail box padding | 10 12 | 12 12 | — | Code | On the scale |
| Offline pill gap | 6 ("code: 8") | 8 | — | Code | On the scale |
| Offline popover | "Code:" remark | menu surface, 300, padding 16 | — | Code, as a rule | Nothing differs |
| Card grid | auto-fill, 150 min, gap 24 | always 6 columns (4 with Up next), row gap 32 | auto-fill, gap 24 | README: columns from the content width, gap 24 both ways | A resizable window needs it; at 1024 wide 6 columns were 100px cards |

### Player bar, Up next panel, mini player, Play on

| What | README | Code | Web | Choice | Why |
|---|---|---|---|---|---|
| Shuffle and repeat glyphs | 18 | 20 | 18 | README | Same as the web |
| Up next panel top padding | 16 | 12 | 16 | Code | The Desktop rule: the header lines up with the back/forward row |
| Up next panel left hairline | 1px | none | 1px | README | Same as the web |
| More like this header | 17/22 600, 16 above | Bold, 24 above | 17/22 600, 16 above | README | Same as the web |
| Up next empty lines | aligned with the row text | padding 4 12, at the rows' left edge | padding 4 12 | Code | The web has the same 4 12; the README line was wrong |
| Play on volume row | padding 0 12 4 12 | left 44 | padding 0 12 4 12 | README | The user's #229 choice |
| Play on hint | padding 8 12 12, full width | 44 8 10 4 | padding 8 12 12, full width | README | The user's #229 choice |
| Mini player expand top | 10 | 12 | — (no desktop mini player) | Code | On the scale |
| Mini player expand blur | blur 16 | none | — | Code | No in-window blur in Avalonia |
| Mini player panel tint | `.14` dark, `.35` light | none | — | README | |
| Mini player seek 10 above, controls 8 below | 10, 8 | about 8, 6 | — | README (12, 8) | On the scale |

### Pages

| What | README | Code | Web | Choice | Why |
|---|---|---|---|---|---|
| Album title nudge | −6 | −8 | −6 | Code | Avalonia's line box puts the cap height 2px lower than a browser's |
| Playing bars | 55/100/70% | the bars move | 55/100/70% | Code, as a desktop line | As iOS |
| Dark glow mask | from 30% down | fades in over 25%, out to 100% | from 30% down | Code, as the desktop line | Matches the approved desktop renders |
| ↓ mark in rows | fixed `#9AA3AE` | the page secondary | `#9AA3AE` | Code | `#9AA3AE` is 2.3:1 on the light ground |
| Lists, 48 below | always | only when a section follows | only when a section follows | Code: "48 above the next section" | The page ends there |
| Per-page wash heights | Home 520, artist 560, Queue/Discography 600 | 640 everywhere | = README | README | Same as the web |
| Artist header | 40 below, Pill fill tile, title and buttons at the bottom | 32, Tile, centred | = README | README | Same as the web |
| Artist sections | header, Your most played, then sections | releases first, then Most played, then Appears on | = README | README | Same as the web |
| Queue header | title and details at the top, buttons at the bottom, gap 4 | centred stack, gap 2 | = README | README | One page header (the #229 choice) |
| Queue empty line | wash secondary, 15/20 | Secondary, 15 | = README | README | |
| Row with art, playing layer | `.45` | `.50` | `.45` | README | |
| Search pills | 32 below | 24 | 32 | README | |
| Search columns | 2 : 3 | 1 : 1 | 2 : 3 | README | |
| Top result card | Pill fill + edge, content at the bottom gap 16, name 28/34 −.02em, person tile r12 Tile fill | Tile fill, tile at the top, 28 −0.4, r8 Pill | = README | README | |
| Search album cards | the album card (hover play, ···, focus ring) | a plain card | the album card | README | Same card everywhere |
| Search Artists section, See all on Tracks | not said | there | = Code | Code, as a rule | Already the behaviour |
| No results body | 15/22 | 15 | 15/22 | README | |
| Artists grid | −12 both sides | the last cell ends 12 inside | −12 both sides | README | A layout bug |
| Playlists tiles | Pill fill + edge, icon tiles in the Tile fill, white heart, light Favourites `#7C403C`, name 17/22 | Tile + hairline, Pill icon tiles, heart in the text colour, `#FF6B5E` in light | = README | README | Same as the sidebar and the web |
| No playlists row | 56 tall, 40 tile, 15/600, padding 0 12, hover, 8 below, 15/22 | 64, 56 tile, 17, padding 4, no hover, 24 | = README | README | |
| Favourites content | 24 below the pills | 28 | 24 | README | |
| Recently played, Discography h1 | 24 below | 16 | 24 | README | |
| Discography sections | 32 apart | 44 | 32 | README | |
| Home illustration | shadow `0 10 24 .4` (light .18), .5px edge on every square, button glow | level 1, coral square without edge, no glow | = README | README | |
| Page error | max 520, 15/22 | 560, 15 | max 520, 15/22 | README | |
| Skeleton | header 32 below, bars r4, row bars 14 tall r4, title bars 140–260 | 48, r9/r7, 13 r6.5, 200–359 | = README | README | |
| Spinner stroke | 2.4 | 2.5 | 2.4 | README | |
| Settings separators | full width | inset 52 in Server and App | full width | README | The user's #229 choice |
| Settings chevron, value | 16, tabular | 18, not tabular | 16, tabular | README | |
| Account card name | 17/22 | 17 | 17/22 | README | |
| Account card labels | not said | 600 | 600 | Code, as a rule | |
| Sessions | name 15/20, line tabular | 15, not tabular | 15/20, tabular | README | |
| Music folders | rows 52, counts tabular, Add 15/600 | 56, not tabular, 13 | = README | README | |
| Sound analysis | h1 24 below, explainer 15/22 max 520 | 8, 15, no max | = README | README | |
| Hidden tracks | explainer max 520, title 15/20, no rule under the last row | no max, 15, a rule under every row | = README | README | |
| Manage artists | + rows gap 12, intro 15/22, h1 24 below, intro 24 below | 10, 15, 18, 44 | = README | README | On the scale |
| Downloads coral bar, dot, ring | the accent | fixed coral | — (no Downloads) | README | Accent things take the cover accent |
| Downloads artist tile | Tile fill | Pill | — | README | |
| Downloads: bar 10 below, legend gap 20, dot 6, item padding 12 8 14 16, art r6 gap 14, ring 28, status 10 8 6 0, location right 10, footnote 28 below | as said | 12, 24, 8, 12 8 16 16, r4 16, 24, 12 8 8 0, 12, 32 | — | Code | On the scale; small art is r4 |
| Downloads settings card separator | from 16 | from 16 | — | README rule: full width | The user's #229 choice: rules in cards run edge to edge; #229 left the Downloads cards for this task |
| Downloads paused notice | Pill fill | the Settings card | — | Code | Same as the cards around it |
| Sign-in wash | 630 | 503 | 630 | Code | Scaled to the 720 sign-in window |
| Sign-in separators | full width, between every row | none between Server and Username, the other inset 50 | full width | README | The user's #229 choice |
| Sign-in error ring | around the group | around the wrong field | around the group | Code, desktop line | Three fields; the ring says which one |
| Sign-in button | 20 below the group | 24 | 20 | Code | On the scale |
| Masked dots | 20px, 4 spacing | the system's dots at 17 | 20px, 4 spacing | Code | Avalonia's password box |
| Checkbox and radio | browser's 18px | own 20px | browser's 18px | Code, desktop line | Desktop draws its own; 20 is Windows' size |
| Card focus ring | radius 10 | 10 inside, 12 outside | radius 10 | Code | The same ring |

## Not on desktop yet (README lists these)

- Playlist page cover glow, Queue cover glow.
- Empty playlist: "+ Add music" pill and its line.
- Queue page drop line and auto-scroll.
- Downloads: the paused ring's dot.

## What changes

### Docs
- `docs/design/web/README.md`: every row above. The intro's Palette.cs "code:" sentence goes, and "Desktop" gets the window, focus, tooltip, scrollbar and dialog button order lines and the "Not on desktop yet" list. No "code:" remark stays.

### Code (built as the design in this commit)
- `App.axaml`: light `MenuEdge`, `SliderTrack`, `SearchField`; `SegTrack` = Row hover; `BrandRing` uses go to the accent.
- `Theme/Palette.cs`: only Ground stays.
- `Views/Styles.axaml`: pill edge, toast and banner padding, Undo, small pills and text buttons 32, field focus ring and caret, tooltip look, Up next on state, quality option ring.
- `Views/MainWindow.axaml(.cs)`: caption glyphs, sidebar scrollbar, toast classes and 20 bottom, wash height per page, card columns from the content width.
- `Views/Controls/DialogButtons.cs` (new): the button row that puts the primary first on Windows. Every dialog uses it.
- `Views/MenuHost.cs`: 4 under the button.
- `Views/PlayerBar.axaml(.cs)`, `PlayOnMenu.axaml`, `NowPlayingPanel.axaml`, `MiniPlayerWindow.axaml`, `ModalLayer.axaml`: the rows above.
- Page views: `AlbumView`, `ArtistView`, `QueueView`, `SearchView`, `ArtistsView`, `ArtistCellRowView`, `CardRow`, `CardGridRowView`, `PlaylistsView`, `FavouritesView`, `RecentlyPlayedView`, `DiscographyView`, `TrackCoverRow`, `HomeView`, `PageStateView`, `SettingsView`, `AccountView`, `SessionsView`, `MusicFoldersView`, `SoundAnalysisView`, `HiddenTracksView`, `ArtistNamesView`, `DownloadsView`, `SignInView`; `ViewModels/PageViewModel.cs` (wash height, skeleton widths), `ShellViewModel.cs` (card columns).

No copy changes. No endpoints change.

## Tests

- `dotnet test tests/clients/Coral.Desktop.Tests`: all pass. Tests that pin a value this task changes (card columns, sizes) move to the new value.
- New `PlatformDesignViewTests.cs`: draws each changed place with real music (`RealServer.SignIn()`), dark and light, cropped, to `CORAL_VIEW_OUT`. A Windows pass (`Chrome.ForceWindows`) draws the caption buttons and the dialog button order. The same test on main gives the before shots.
- A unit test for the dialog button order on Windows and elsewhere, and for card columns at 1024, 1440 and 1440 with Up next.
- After approval: read the README once more against the code, and grep it for "code:".

## Desktop feel: things to pick from (no change in this task)

Most useful first.
1. **No keyboard shortcuts** beyond Space and the media keys. Proposal: Ctrl/Cmd+F to Search, Ctrl/Cmd+←/→ previous/next, Ctrl/Cmd+↑/↓ volume, Ctrl/Cmd+, Settings, Ctrl/Cmd+L the playing album, Alt+←/→ (Cmd+[ / ]) back and forward, the mouse's back and forward buttons.
2. **Single click plays a track row**, as on a phone. Desktop players select on click and play on double-click or Enter. Proposal: click selects, double-click or Enter plays, Shift and Ctrl/Cmd extend the selection, and the row menu acts on all selected rows.
3. **No menu bar on macOS.** Mac users expect Coral, File, Edit, View, Controls, Window, Help, and the shortcuts live there. Proposal: an Avalonia `NativeMenu` with About, Settings (Cmd+,), Controls (Play, Next, Previous, Shuffle, Repeat) and Window (Mini player).
4. **Window size and position are not kept.** It opens at 1440×900 in the centre each time. Proposal: save the size, position and maximized state, and restore them on the same screen.
5. **Closing the window quits** while music plays. Proposal: on macOS, closing the window keeps Coral playing in the Dock (click the Dock icon to show it). On Windows and Linux, ask once or add a tray icon with play/pause.
6. **No Dock or taskbar controls.** Proposal: a Dock menu on macOS (Play/Pause, Next, Previous) and taskbar thumbnail buttons on Windows.
7. **No drag and drop.** Proposal: drag rows, cards and the player's track onto a sidebar playlist or onto Up next.
8. **Menus look the same on every system.** macOS menus are denser (22px rows, 13px text). Proposal: keep Coral's menu on Windows and Linux, and use a 28px row with 13px text on macOS.
9. **One font everywhere (Inter).** iOS uses SF Pro. Proposal: the system font on macOS (SF Pro, the iOS feel) and Segoe UI Variable on Windows, Inter on Linux. Text fits need a check after.
10. **The volume ignores the mouse wheel** and the seek bar has no time on hover. Proposal: the wheel over the volume changes it by 5%, and hovering the seek bar shows the time there.

## Open questions

1. Build the "Not on desktop yet" features here, or in a follow-up task? Default: a follow-up; the README lists them meanwhile.
2. Dialog button order on Linux: GNOME puts Cancel first, KDE puts OK first. Default: Cancel first (GNOME, the most common desktop).
