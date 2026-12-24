# 494: The sidebar and Up next can be dragged wider or narrower

## Goal

In the web and desktop apps, people drag the sidebar's edge and the Up next panel's edge. Both apps have the same
limits and remember both widths. The approved design is `design/resizable-bars` at **0e5fa5b7**. The user tried it in
Firefox on their PC: "Dragging is great!" The web build takes that version over and keeps how it drags.

## In the app now

**Web, main:** the sidebar is 240 and Up next 360. Neither has an edge to drag. The 76 rail comes only under 1024, and
its circle at the bottom does nothing.

**Web, the first design (7a8ad10b)**, with the test library, playing an album, Up next open, on Albums:

| What I did | What I saw |
|---|---|
| Dragged both edges as far as they go, window 1280 | Sidebar 420, panel 560, content 300 (one column of cards) |
| Made that window 1100 | Content 120. "Albums" is cut off and a card shows half |
| Made it 900, then 1280 again | The rail at 900, then 420 and 560 again. Good |
| Pulled the sidebar in | It snaps to 76. Good |
| Opened Search with the narrow sidebar | An empty page with **no search field**: the page's own field shows only under 1024 |
| Double-clicked the sidebar's edge | 240 again. Good |
| Saved 5000 and `"x"` as widths, then reloaded | Sidebar 5000, content 0. The page is unusable |

**The design now (0e5fa5b7)**, from reading its code: a width outside the limits is corrected, but `"x"` still gives no
width. The content at 1100 and the missing search field are as in the table. Its measured times at 1908x1000, given with
the design:

| Browser | First design | Now |
|---|---|---|
| Chromium, 125 covers | about 100 ms a movement | 95 % of the frames within 14 ms |
| Playwright's Firefox, no graphics card | about 130 ms a frame | 56 ms (14 layout, about 27 there without any cards) |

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
  window of 1100: sidebar 380, Up next 300, content 420.** At 1024: 244, 360 and 420.
- Giving way changes only what shows. The chosen widths stay saved and come back in a larger window or when Up next closes.
- From 1024 to 1099 Up next stays at 360 with no edge, as in the design. There only the sidebar gives way.
- A drag stops where the content would go under 420. It saves only the bar that is dragged.
- While the sidebar is dragged, Up next holds the width it shows. It takes its chosen width again when the mouse is let
  go. The narrow sidebar can always be pulled out to 200, and Up next then gives way.
- The edge's line looks the same in both apps on hover, focus and drag.
- Arrow keys move a focused edge by 16. From 200 the next step in gives 76, and one step out gives 200 again.
- A saved width that is not a number becomes the normal one. One outside the limits becomes the nearest allowed.
- Under 1024 there are no edges and the layout is as today. The player bar does not change.

### Web

- **Take over the design's code as it is on the branch.** These parts make the drag fast and stay:
  - `--side-user` and `--np-user` are `@property` lengths on `.app` that are not inherited. A movement gives new styles
    to `.app` alone.
  - `Edge` writes them directly, once per frame. No React render and no write to storage until the mouse is let go.
  - `fitYears` waits while an edge is dragged. `fitYearsAgain()` runs once at the end.
  - Only while dragging: cards outside the window are skipped (`content-visibility`), and hover buttons and blur are
    left out.
- **The narrow sidebar's circle** has the colours of the wide one, in light and dark, as on the branch.
- Added to the design, with no extra work per movement in script:
  - `min()` and `max()` in the two `grid-template-columns` lines make room for the content.
  - A drag starts from the width that shows and stops at the room there is. The room is read once, when the drag starts.
  - A saved value that is not a number becomes the normal width.
- With the narrow sidebar at any width, the Search page shows its own field and Playlists shows its Tracks tile, as
  under 1024. "+ Add music" on a playlist opens Search.
- The rail's circle is a link to Settings, also from 768 to 1023 (as in the branch).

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
- Up next has its edge from 1100, as on the web.
- **The drag takes the same care as the web:**
  - Pointer moves only note the width. The column gets it once per frame. Preferences are saved once, at the end.
  - Only what is visible is laid out. Albums, Artists, Tracks and playlists already draw only the rows near the window.
    Discography, Search and Playlists get the same with `CardGrid`. Home and an artist's page have a few rows only.
  - A change of columns made every row and card of the page again: 0.3 s and more on Albums, 2.5 s on Discography.
    `CardGrid` takes the place of the rows on Albums, Favourites, Discography, Search and Playlists. It has tiles only
    near the window and moves them when the columns change.

### Copy

| Where | Before → after |
|---|---|
| Sidebar's edge, for screen readers, both apps | — → Width of the sidebar |
| Up next's edge, for screen readers, both apps | — → Width of Up next |
| Rail's circle, web: name and tooltip | — → Settings |

The branch says "Width of the panel". The app calls it Up next everywhere. No other text differs from the branch.

## Files

Web (`src/clients/Coral.Web`)
- `src/lib/barWidths.ts` (new): the branch's limits, `fit` and `step`, moved out of `Edge.tsx`, with the room rule and
  reading a saved value. No imports, so `bun test` can run it.
- `src/ui/Edge.tsx` (new), `src/lib/fitYears.ts`, `src/App.tsx`, `src/state/atoms.ts`, `src/ui/Shell.tsx`, `src/index.css`
- `e2e/resizable-bars.spec.ts` (new), `tests/clients/Coral.Web.Tests/barWidths.test.ts` (new)

Desktop (`src/clients/Coral.Desktop`)
- `Services/BarWidths.cs` (new): the same rules, with no views
- `Views/Controls/BarEdge.cs` (new), `Views/MainWindow.axaml` and `.cs`, `Views/Styles.axaml`
- `Views/CardGrid.cs` (new), in the place of `CardGridRowView`, on the five pages above
- `Views/SearchView.axaml`, `Views/PlaylistsView.axaml`, `ViewModels/LibraryPages.cs`, `ViewModels/ShellViewModel.cs`, `ViewModels/Pages.cs`
- `Services/PreferencesStore.cs`
- `tests/clients/Coral.Desktop.Tests/BarWidthsTests.cs` and `ResizableBarsTests.cs` (new)

Docs: `docs/design/web/README.md` gets the widths, limits, edges, the 420 rule and the rail's circle (Regions,
Breakpoints, Page frame, Sidebar, Tablet, Up next panel, Window, Tablet window).

No server, API, database or iOS change.

## Tests

1. **Rules, both apps:** limits, snap, key steps, 1100, 1099 and 1024 with both at their widest, bad saved values.
2. **Web e2e (desktop size):** drag each edge, snap and pull out, double-click, arrow keys, reload, bad saved values,
   1100, then 900 and back, Search and Settings from the narrow sidebar. Phone size: no edges.
3. **Desktop view tests** with a real window and mouse input: the same list, with a new window on the same preferences
   as the reload, and one run at 150 % zoom.
4. **Web times, Chromium and Firefox**, both at 1908x1000 with 125 covers, then with 3,000 albums and many loaded by
   scrolling. The same script runs on 0e5fa5b7 and on the build, in the same box, one after the other:
   - Chromium: 95 % of the frames within 14 ms, as in the design.
   - Firefox without a graphics card: no slower than the design (56 ms a frame), with layout listed apart.
   - A change that helps one browser and slows the other stays out.
   - Firefox comes from Playwright, matching the repo's version, in the work folder. The repo and CI don't change.
   - A web e2e test checks that a drag writes storage once and does not render the page in React.
5. **Desktop times, release build:** Discography at 1908x1000 with 300 covers, and Albums with 3,000 albums. Home never
   has that many. A script moves the edge for a few hundred frames and lists median, 95 % and longest, with layout and
   drawing apart. `CORAL_DRAG_TIMES=1` runs it (`ResizableBarsTests.DragTimes`). Goal: 95 % of the frames within 14 ms, as in Chromium. The box has no graphics card, so if drawing
   alone is over that, the PR says so and layout has to stay within it.
   A view test checks that rows off screen are not laid out during a drag, and that preferences are saved once.
6. **The PR has a table with the times of Chromium, Firefox and Desktop**, next to the design's numbers.
7. The full existing web and desktop suites, and eslint.
8. **Screenshots for the PR**, real music: normal, widest, narrow (light and dark), and 1100 with both at
   their widest, for both apps.

## Measured

All at 1908x1000, in a box with no graphics card that other work shares (load 6 to 8 on 8 cores). Times are ms, median /
95 %. Work is one frame's script, styles, layout and paint on the page's thread. The design is 0e5fa5b7.

| Web | Layout, build | Layout, design | Work, build | Work, design |
|---|---|---|---|---|
| Chromium, 125 covers | 1.8 / 2.9 | 1.9 / 3.5 | 6.3 / 9.9 | 6.4 / 11.6 |
| Chromium, 3,000 albums, 1,000 cards loaded | 5.3 / 8.2 | 5.0 / 8.1 | 18.5 / 39.4 | 17.7 / 35.1 |
| Firefox, 125 covers | 7 / 10 | 8 / 11 | 10 / 14 | 11 / 15 |
| Firefox, 3,000 albums, 1,000 to 1,200 cards loaded | 28 / 37 | 28 / 37 | 32 / 45 | 32 / 43 |

| Desktop, release build | Layout, rows of cards | Layout, `CardGrid` | Whole frame, `CardGrid` |
|---|---|---|---|
| Albums, 3,000 albums | 8.8 / 291 | 7.2 / 24 (18.5 in another run) | 47 / 92 |
| Discography, 300 covers | 62 / 2,507 | 6.1 / 13.6 | 53 / 73 |

Style and layout of one drag step, forced 200 times in the page, 125 covers, ms per step (fastest / quarter / median).
Two runs of the same build differ by up to 1.6 ms in the median, so only a gap larger than that counts.

| | Build | Design |
|---|---|---|
| Firefox | 5.25 / 5.53 / 6.00 | 5.17 / 5.53 / 5.83 |
| Firefox, Up next open | 5.83 / 6.55 / 7.78 and 5.92 / 6.53 / 9.40 | 6.10 / 6.95 / 8.47 and 5.78 / 6.45 / 7.63 |
| Chromium | 1.70 / 2.28 / 2.82 | 1.92 / 2.36 / 2.58 |

- The web build is as fast as the design in both browsers, also in Firefox with Up next open, where the build's
  columns differ from the design's.
- Desktop's whole frame is mostly drawing without a graphics card, so it is over 14 ms here.
- Desktop's layout is within 14 ms for 95 % of the frames on Discography. On Albums the frames where the number of columns
  changes are over it.

## Open questions

None block the work. I assumed:
- The content's minimum is 420, and Up next gives way before the sidebar.
- Desktop's circle keeps its menu. It leads to Settings and also to Favourites and Recently played, which the rail lacks.
