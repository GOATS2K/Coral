# The narrow sidebar has the same items as the full one (desktop and web)

## In the app now

Both apps ran on the `coral` server's real music, with 3 and with 24 playlists: 950 × 900, 950 × 640, and 1280 wide with the
sidebar pulled in, dark and light.

- The rail has Home, Artists, Albums, Playlists and Search. Search is last; the full sidebar has it first.
- Mixes, Tracks, Favourites, Recently played, Downloads (desktop) and the playlists are missing. Tracks and Mixes are two
  clicks away, through tiles on the Playlists page.
- On a playlist's page the rail lights Playlists. The full sidebar lights the playlist.
- The desktop's account circle opens a menu with Favourites, Recently played, Downloads and Settings. The web's opens
  Settings, and does not light there.
- Tracks dragged over Playlists open a list beside the rail.

## Goal

Everything in the full sidebar is one click away in the rail, in the same order, with the same icons and the same item lit,
in both apps.

## Design (in this commit, on the task as screenshots)

- **Order:** Search, Home, Artists, Mixes, Albums, Tracks, Playlists, Downloads (desktop, when the sidebar has it), a
  hairline, Favourites, Recently played, the playlists. The account circle stays at the bottom.
- **Items:** 60 × 48 (was 56), gap 2 (was 4), icon over name. Favourites, Recently played and the playlists are their 32 px
  pictures from the sidebar in 60 × 44, r12. Their name shows in a tooltip at the right.
- **Many playlists:** they scroll. The items above them, the logo and the circle stay.
- **Low window:** a rail under 660 high drops the names under the icons (40 per item, the name in the tooltip). Under 560
  the items and the playlists scroll as one. The height is the window's less the player bar.
- **Lit:** as in the full sidebar. A playlist's page lights the playlist.
- **Dragging tracks:** a playlist in the rail takes them directly, with the ring the sidebar has. Its name shows at once,
  level with the item's top, clear of the chip. The list that opened beside the rail goes.
- **Account circle:** it opens Settings in both apps and lights there. The update dot stays. The desktop's menu goes,
  because each of its items is in the rail.
- **Playlists page:** the Tracks and Mixes tiles show only on phones (web). The phone tab bar does not change.

### Copy

No new words. Reused names in new places:

- Rail items: — → "Mixes", "Tracks", "Downloads"
- Tooltips in the rail: — → "Favourites", "Recently played", the playlist's name, and in a low window each item's name
- Desktop, the circle's tooltip: "More" → "Settings"
- Desktop, the circle's name for screen readers: "More" → "Settings" or "Settings, update available" (the gear's own)

## What is left to build

The commit has the look: XAML, styles, CSS, the web's `Rail` and its tooltip. Tests that look for the old rail fail until
the build step.

- `src/clients/Coral.Desktop/Views/FileDrag.cs`: show the name of the rail's playlist while tracks are over it, and close it
  after. The rail scrolls near its edge also when it scrolls as one.
- `src/clients/Coral.Desktop/ViewModels/ShellViewModel.cs`: remove `RailSection`, `RailMenuLit`, `RailMenu`.
- `src/clients/Coral.Desktop/ViewModels/TrackDrag.cs`: remove `RailPlaylistsOpen`.
- `src/clients/Coral.Desktop/ViewModels/Pages.cs`, `Views/PlaylistsView.axaml`: remove the Tracks and Mixes cards and
  `SidebarRow`, and the track count that only the Tracks card used.
- `src/clients/Coral.Desktop/ViewModels/LibraryPages.cs`: an old comment about the rail.
- `src/clients/Coral.Web/src/state/trackDrag.ts`: remove `list`.
- `src/clients/Coral.Web/src/ui/Tip.tsx`: check the tooltip in Firefox and with the keyboard.
- `docs/design/web/README.md`: "Bar widths", "Sidebar" (the Tracks and Mixes rows), "Tablet (834 wide)", "Dragging tracks",
  "Playlists", "Tracks", "Tablet window" and the update notice.

## Tests

Changed, with no new test where an old one covers it:

- Desktop `TabletLayoutTests`: the playlist page lights its playlist in the rail; the menu's test becomes "the rail has the
  sidebar's items in the sidebar's order".
- Desktop `TrackDragTests`: a playlist in the rail takes the track. `ResizableBarsTests`: the circle opens Settings.
  `MixTests`, `SideButtonTests`: as they need. The view tests `TabletLayoutViewTests`, `TabletPagesViewTests` and
  `TrackDragViewTests` lose the menu and the list.
- Web `e2e/track-drag.spec.ts`: dropping on a playlist in the rail (also Firefox). `e2e/resizable-bars.spec.ts`: the rail has
  the sidebar's items, and with 30 playlists in a low window the last one can be reached. `e2e/tracks.spec.ts`: the tile only
  on phones.

Run: those desktop classes plus `PlayerBarTests`, `TracksPageTests` and `ZoomViewTests`; those three web specs at both sizes,
plus `mixes-page` and `playlist`; `bunx eslint .`. Pull requests have checks for the rest. Then both apps side by side again,
with Windows and macOS chrome, and the web in Firefox.

## Open questions

None. Assumed: "the same order" puts Search first, and the desktop's circle opens Settings directly, as on the web.

## Size

About 250 lines of app code added and 170 removed, most of them in this commit.
