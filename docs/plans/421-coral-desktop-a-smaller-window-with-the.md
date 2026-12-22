# 421: Coral.Desktop, a smaller window with the icon rail (768 to 1023 wide)

## Goal

The desktop window can be 768 wide (it stops at 1024 today), so Coral fits a ~950×1530 FancyZones side zone. Below
1024 the app uses the tablet layout from `docs/design/web/README.md` ("Breakpoints", "Tablet (834 wide)"). At 1024 and
wider nothing changes. The layout switches live while the window is resized or snapped, both ways, with the page,
its scroll position, the search text and an open Up next panel kept. Under 768 (the phone layout) is out of scope.

## Design (for approval; screenshots are on the task)

The tablet rules leave four things open for Desktop. Proposed:

1. **Settings from the rail.** The initial circle at the rail's bottom is a button (tooltip "More"). It opens the app
   menu above it, left edges aligned, 8 clear: the username as a header, then Favourites, Recently played, Downloads
   (only when the server is on another machine), a separator, Settings. The circle's 60×56 item takes the active
   look while one of those pages is open.
2. **Downloads, Favourites, Recently played, playlists.** The first three are in that menu. Playlists are reached from
   the rail's Playlists page, which lists them all. On a playlist page the rail lights Playlists.
3. **Volume.** The right group keeps Play on, Up next, Volume and mini player (4 × 36 fits in 240). The volume
   button opens a menu panel 8 above the bar, right edges aligned (as Play on's menu): a mute button and a 160px
   slider. At 1024+ the button mutes and the 96px slider stays in the bar, as now.
4. **The rail's top.** The rail keeps the sidebar's top inset per platform: 52 on macOS (the traffic lights end at
   x 72, inside the 76 rail), 44 on Windows, 24 on Linux, then the 36px logo (4 above, 16 below). Windows' caption
   buttons stay at the top right over the content. The logo is a drag area, like the sidebar's brand row.

Other tablet lines as the rules say: the 76px rail (Home, Artists, Albums, Playlists, Search), the Search page's own
field (the sidebar field's look, 8 below the top bar, 24 above the pills), player bar groups 240 / 360 / 240, page
header art 180 with 24 to the text and a 34/41 title (album, playlist, artist, Queue), and the Up next panel over
the content at the right with the panel shadow (cards don't reflow).

### Copy (before → after)

- — → "Search" (rail item label; the other rail labels reuse Home, Artists, Albums, Playlists)
- — → "More" (tooltip and name of the rail's initial circle)
- — → "Favourites", "Recently played", "Downloads", "Settings" (rail menu rows, the names the sidebar uses)
- — → "Volume" (tooltip of the tablet volume button; the 1024+ button already reads "Volume")
- — → "Mute" (the mute button in the volume panel)
- — → "Search" (placeholder of the page's own field, as the sidebar's)

### Rule lines to add to "Desktop" after approval

A "Tablet window" section under "Desktop" with the four points above, the 768×640 minimum, and that the limit is in
the app's units (any display scaling). "Window" changes "never below 1024×640" to "never below 768×640".

## What changes (code)

Done in this commit (the design, so it can render):
- `Views/MainWindow.axaml(.cs)`: MinWidth 768; the `Rail` beside the hidden `Sidebar`; `Frame` grid column 0 is 76 or
  240; `UpNextHost` wraps the Up next panel and moves over the content with `PanelShadow` in tablet; the rail menu;
  the rail's top inset per chrome; the rail gets the sidebar's tint. `ShellViewModel.Tablet` is set from
  `ClientSize.Width < 1024`.
- `ViewModels/ShellViewModel.cs`: `Tablet`, `TabletBelow`, `RailMenu()`, `RailMenuLit`, `GoSearchCommand`.
- `ViewModels/PageViewModel.cs`, `Pages.cs`: `NavSection.Search` (the Search page lights the rail's Search item).
- `Views/PlayerBar.axaml(.cs)`: tablet column widths; the volume button with its panel.
- `Views/SearchView.axaml`: the page's own search field in tablet.
- `Views/Styles.axaml`: `Button.rail`, `StackPanel.railItem`, and page header classes `headArt`, `headText`,
  `headName` with `.tablet` sizes; `Album/Playlist/Queue/ArtistView.axaml` use them (same 232/32/48 at 1024+).
- `Views/Chrome.cs`: `ForceMac` for the render harness (the macOS top inset on another OS).
- `tests/.../TabletLayoutViewTests.cs`: the design renders (real music, both chromes, both themes).

After approval:
- **Keep state across the switch.** The switch only toggles visibility, columns and classes; the page, history,
  `SearchText` and `NowPlayingOpen` live in the shell. Check that the content `ScrollViewer` keeps its offset when the
  column width changes, and that focus in the sidebar field moves to the page field (and back) with the caret kept.
  No flicker: `Tablet` only depends on the window width, never on content size, so no layout loop.
- **Playlist page lights Playlists in the rail** (rail only; the sidebar keeps the playlist row).
- **Every page from 768 to 1023:** go through Home, Search, Albums, Artists, Album, Artist, Discography, Playlists,
  Playlist, Favourites, Recently played, Tracks, Queue, Downloads, every Settings page, sign-in, dialogs, toasts and
  menus at 768 and 950 (plus 414's two setup steps once 414 is in main). Fix what is cut off: likely spots are fixed widths in Settings rows, the playlist header's
  buttons, the Discography/Artist headers, `PageStateView`'s 232 skeleton (gets `headArt`), the Search two-column row
  and Top result at 692 content, the toast width, the top bar's page actions next to the caption buttons, and
  `MenuHost` menus anchored near the rail.
- **Task 414 (setup from the desktop app):** 414 adds a `SetupView` and a Setup state to `MainWindow.axaml` and
  `ShellViewModel`, the same files this plan changes. If 414 merges first, rebase on it and keep its setup view
  working with the `Tablet` switch (it sits outside the signed-in grid, as sign-in does, so the rail and sidebar
  stay hidden there). Its two setup steps join the 768/950 check and the screenshots. If 414 isn't merged when this
  PR opens, the PR says so, and the setup steps are checked in whichever task lands second.
- **`FitToScreen`** keeps using MinWidth, now 768.
- **Rules:** add the approved lines to "Desktop" in `docs/design/web/README.md`.

## Tests

View tests (headless, `ViewShell.Create()`, fake API) in `tests/clients/Coral.Desktop.Tests/TabletLayoutTests.cs`:
- The window's MinWidth/MinHeight are 768/640.
- At 1023 wide: `Tablet` is true, the rail shows, the sidebar is hidden, column 0 is 76, the Search page field shows,
  the volume button shows and the slider hides, the header art is 180.
- At 1024: all of that is the 1024+ layout.
- Resize 1440 → 900 → 1440 on an album page scrolled down, and on Search with text: same page object, same scroll
  offset, same `SearchText`, Up next still open.
- Up next open at 950: the panel's bounds overlap the content area and the content width is unchanged (card columns
  stay the same); at 1440 it sits beside the content.
- The rail menu lists Favourites, Recently played, Settings, and Downloads only with downloads.
- Screenshots of every page listed above at 950 wide, and 414's setup steps when it is merged (real music, `RealServer.SignIn()`), added to the task.
- Renders at 1440 the same as before: run `HiddenTracksViewTests` and `PlaylistMoreLikeThisViewTests` (the stable ones)
  plus Home/Album renders on main and on the branch, and compare pixel for pixel.
- Display scaling: Avalonia lays out in DIPs, so `ClientSize` is already in app units; a test sets a render scaling of
  1.25 and 1.5 and checks the switch at 1023/1024 DIPs.

## Decisions (approved)

- Settings, Favourites, Recently played and Downloads are in the initial circle's menu.
- Volume is a panel from the volume button.
- The rail's Search item focuses the page's own field; Down in the empty field goes to the first recent search,
  as in the sidebar's field. Up from the first recent search goes back to the page's field in tablet.
- Task 424 (mouse back and forward) merged first. Its window-wide handler works over the rail and the logo's drag
  area (`SideButtonTests.OverTheRail`).
- Task 414 (setup) isn't in main yet. The PR says so, and whichever lands second checks the setup steps at 768/950.
- Tests: `TabletLayoutTests.cs` (fake API) and `TabletPagesViewTests.cs` (every page at 950 and 768 with real music).

## Web has the same gaps

Coral.Web's rail (`Rail` in `Shell.tsx`) has no way to Settings, Favourites, Recently played or playlists: its
initial circle is a plain `span`. The PR will say so. Web isn't changed here.
