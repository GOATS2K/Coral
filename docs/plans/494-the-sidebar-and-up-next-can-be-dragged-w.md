# 494: The sidebar and Up next can be dragged wider or narrower

## Goal

In the web and desktop apps, people drag the sidebar's edge and the Up next panel's edge. Both apps have the same
limits and remember both widths. The approved design is `design/resizable-bars` (7a8ad10b). This plan starts from it.

## In the app now

**Web, main:** the sidebar is 240 and Up next 360. Neither has an edge to drag. The 76 rail comes only under 1024, and
its circle at the bottom does nothing.

**Web, the design branch**, with the test library, playing an album, Up next open, on Albums:

| What I did | What I saw |
|---|---|
| Dragged both edges as far as they go, window 1280 | Sidebar 420, panel 560, content 300 (one column of cards) |
| Made that window 1100 | Content 120. "Albums" is cut off and a card shows half |
| Made it 900, then 1280 again | The rail at 900, then 420 and 560 again. Good |
| Pulled the sidebar in | It snaps to 76. Good |
| Opened Search with the narrow sidebar | An empty page with **no search field**: the page's own field shows only under 1024 |
| Double-clicked the sidebar's edge | 240 again. Good |
| Saved 5000 and `"x"` as widths, then reloaded | Sidebar 5000, content 0. The page is unusable |

**Speed:** with 3,000 albums, Albums draws 200 cards first and more on scroll. With 200 cards a drag step took a median
of 23 to 27 ms of layout, over the 16 ms of a frame. With off-screen cards skipped (`content-visibility: auto`) it took
8 ms. The box was busy, so only the difference counts. The branch also draws the whole page again in React and writes
to localStorage on every step.

**Desktop, main** (headless, real music): the sidebar is 240 at 1440 wide. At 950 the rail shows. Its circle opens a
menu with Favourites, Recently played and Settings, so Desktop already has a way to Settings.

## What changes

### Widths, the same in both apps

| | Least | Most | Double-click | Pulled in further |
|---|---|---|---|---|
| Sidebar | 200 | 420 | 240 | under 138 it snaps to 76 |
| Up next | 300 | 560 | 360 | stays at 300 |

- **The content keeps at least 420.** That is about what Desktop has today at 1024 with Up next open (424).
- When both bars don't fit, Up next gives way first, down to 300, then the sidebar. **With both at their widest in a
  window of 1100: sidebar 380, Up next 300, content 420.** At 1024: 304, 300 and 420.
- Giving way changes only what shows. The chosen widths stay saved and come back in a larger window or when Up next closes.
- A drag stops where the content would go under 420. It never moves the other bar.
- Arrow keys move a focused edge by 16. From 200 the next step in gives 76, and one step out gives 200 again.
- A saved width that is not a number becomes the normal one. One outside the limits becomes the nearest allowed.
- Under 1024 there are no edges and the layout is as today. The player bar does not change.

### Web

- `Edge` as in the branch, split into small named functions.
- During a drag the edge sets the CSS variable on `#shell` directly, at most once per frame. The atom and localStorage
  get the width once, when the drag ends. So React draws nothing during a drag, except when the sidebar snaps.
- Making room is CSS `min()` and `max()` on the two variables, so a window resize needs no code.
- Off-screen cards and album rows skip layout with `content-visibility: auto`. I check that the scroll position, the
  "Artist · Year" fitting and the cards' hover look stay the same. If they don't, I look for another way to reach the
  speed goal and say so in the PR.
- With the narrow sidebar at any width, the Search page shows its own field and Playlists shows its Tracks tile, as
  under 1024. "+ Add music" on a playlist opens Search.
- The rail's circle is a link to Settings, also from 768 to 1023 (as in the branch).
- The right edge works from 1024. The branch has it from 1100, but the panel is already beside the content at 1024, and
  Desktop does the same.

### Desktop

- **GridSplitter does not fit.** I read its source (11.3.23): it writes the column width itself between the column's
  minimum and maximum, so it can't jump from 200 to 76, and its arrow keys have the same limit. Its base, `Thumb`,
  measures from itself while it moves. So: one small control, `BarEdge`, with Avalonia's pointer capture, `DoubleTapped`,
  key events and the `SizeWestEast` cursor. It measures from the window's grid, so zoom works too.
- `Tablet` means two things today: a small window, and the rail showing. A new `RailShown` (small window, or the sidebar
  pulled in) decides the rail, the Search page's field, the Tracks tile and where Ctrl F goes. `Tablet` keeps the player
  bar, the header sizes and Up next over the content.
- `Preferences` gets `SidebarWidth` and `UpNextWidth` (null: the normal width), saved when a drag ends.
- The circle keeps its menu, which has Settings.
- Card rows are built again only when the number of columns changes, as when the window is resized today.

### Copy

| Where | Before → after |
|---|---|
| Sidebar's edge, for screen readers, both apps | — → Width of the sidebar |
| Up next's edge, for screen readers, both apps | — → Width of Up next |
| Rail's circle, web: name and tooltip | — → Settings |

The branch says "Width of the panel". The app calls it Up next everywhere.

## Files

Web (`src/clients/Coral.Web`)
- `src/lib/barWidths.ts` (new): the limits, snap, key steps and reading a saved value. No imports, so `bun test` can run it.
- `src/ui/Edge.tsx` (new), `src/App.tsx`, `src/state/atoms.ts`, `src/ui/Shell.tsx`, `src/index.css`
- `src/pages/Library.tsx`: "+ Add music" checks that the sidebar's field shows
- `e2e/resizable-bars.spec.ts` (new), `tests/clients/Coral.Web.Tests/barWidths.test.ts` (new)

Desktop (`src/clients/Coral.Desktop`)
- `Services/BarWidths.cs` (new): the same rules, with no views
- `Views/Controls/BarEdge.cs` (new), `Views/MainWindow.axaml` and `.cs`, `Views/Styles.axaml`
- `Views/SearchView.axaml`, `Views/PlaylistsView.axaml`, `ViewModels/ShellViewModel.cs`, `ViewModels/Pages.cs`
- `Services/PreferencesStore.cs`
- `tests/clients/Coral.Desktop.Tests/BarWidthsTests.cs` and `ResizableBarsTests.cs` (new)

Docs: `docs/design/web/README.md` gets the widths, limits, edges, the 420 rule and the rail's circle (Regions,
Breakpoints, Page frame, Sidebar, Tablet, Up next panel, Window, Tablet window).

No server, API, database or iOS change.

## Tests

1. **Rules, both apps:** limits, snap, key steps, 1100 and 1024 with both at their widest, bad saved values.
2. **Web e2e (desktop size):** drag each edge, snap and pull out, double-click, arrow keys, reload, bad saved values,
   1100, then 900 and back, Search and Settings from the narrow sidebar. Phone size: no edges.
3. **Desktop view tests** with a real window and mouse input: the same list, with a new window on the same preferences
   as the reload, and one run at 150 % zoom.
4. **No stutter:** 3,000 albums, scrolled down so that many cards are loaded, before and after. Goal: a median drag step
   under 16 ms on a quiet box. A web e2e test checks that a drag saves once and does not draw the page again. A Desktop
   test counts how often card rows are built. The numbers go in the PR.
5. The full existing web and desktop suites, and eslint.
6. **Screenshots for the PR**, real music: normal, widest, narrow, and 1100 with both at their widest, for both apps.

## Open questions

None block the work. I assumed:
- The content's minimum is 420, and Up next gives way before the sidebar.
- Desktop's circle keeps its menu. It leads to Settings and also to Favourites and Recently played, which the rail lacks.
