# 469: The scroll bar in the desktop app can be grabbed

## Goal

In Coral.Desktop you move the mouse to the right edge of anything that scrolls, the bar gets wide enough to hit, you
grab the thumb and drag, and the page follows. It stays wide and stays held while you drag, also when the mouse
leaves the bar sideways. A click above or below the thumb moves one page. With 30,000 tracks the thumb is still large
enough to grab and the drag is smooth. When you don't use it, it goes back to the thin line and hides, as the design
rules say (`docs/design/web/README.md`, "Scrollbars: the system's overlay scrollbar, which shows while scrolling and
on hover").

## What happens today (found on main)

Systems tried: **Linux only**, in this box. It has no Windows and no Mac. I drove the real views (MainWindow on
`ViewShell` with `RealServer.SignIn()`, the coral service's library, Tracks page, 1440×900) with Avalonia headless
mouse events (`MouseMove`, `MouseDown`, `MouseUp`) and read the hit test, the thumb's drawn rectangle, the offset and
`ScrollBar.IsExpanded` after each step. Avalonia is 11.3.23; I read the Fluent theme's `ScrollBar.xaml`,
`ScrollViewer.xaml`, `ScrollBar.cs`, `Track.cs` and `Thumb.cs` (11.3 branch).

How Fluent's bar is built: the `ScrollBar` is a 16px column laid over the content (`AllowAutoHide=True` spans the
content under it). The thumb is laid out 16px wide but drawn with `RenderTransform="scaleX(0.125) translateX(-2px)"`,
so at rest it is a **2px line**, and hit testing uses that transform. Only after the pointer has stayed on the bar for
`ShowDelay` (0.5 s) does `IsExpanded` turn on and the thumb grow to 16px.

What I saw:

1. **At the top of a page the thumb can't be hit at all.** The page `ScrollViewer` (`MainWindow.axaml`, `Scroller`)
   fills the content area under the top bar. The top bar (`Border#TopBar`, 64px, 92px on Windows) has
   `Background="Transparent"`, so it takes every click across its whole width, the bar's top 64px too. At offset 0 the
   thumb (here 50px tall, y 16 to 66) is fully under the top bar: the hit test at the thumb's centre returns
   `Border TopBar`. Hovering there never expands the bar, and press + drag 200px leaves the offset at 0. This is the
   state a tester sees first on every page, and on Windows the covered strip is 92px.
2. **Before the 0.5 s delay only a 2px strip grabs.** Mid-page (offset 5000), the hit test at the drawn 2px line
   (x 1436 to 1438) finds the thumb, and a drag there works. 10px to its left, in the same 16px column, the hit test
   returns the track's `Rectangle TrackRect`, which does nothing. A quick move to the edge and a press, as people do,
   mostly misses.
3. After hovering 0.5 s the thumb is 16px wide and the drag works. Dragging out sideways kept it held and wide for
   2.5 s in my run (the thumb has the pointer captured). This must stay so; the test covers it.
4. With the 2px line, a click "above or below the thumb" lands on the page buttons only after expansion.

5. **After a drag that ends away from the bar, Fluent's bar stayed wide.** A press captures the pointer. While it
   is captured, Avalonia clears the pointer-over state (`PointerOverPreProcessor.GetEffectivePointerOverElement`), and
   after the release no exit reaches the bar, so `ScrollBar.IsExpanded` never turned off. Whether it collapsed during
   the drag depended on timing.
6. **Windows (from Avalonia's source, not run):** with the extended client area, `WM_NCCALCSIZE` makes the whole window
   rect client, and `WindowImpl.HitTestNCA` answers `HTRIGHT` for its right `borderThickness` (8px at 100%, scaled
   with DPI) before any control sees the mouse. Fluent's thin line sits 2 to 4px from the right edge, so on Windows
   it is inside the resize zone. The pointer shows the resize arrow there and a press resizes the window.

The real app on Linux X11 (Xvfb, a real XTest mouse, the coral service) showed the same: on main a press 3px into the
bar at the thumb did nothing and the page stayed at the top.

## What changes

All in `src/clients/Coral.Desktop`.

1. **Coral's own ScrollBar theme** (`Views/ScrollBar.axaml`, merged into `App.axaml`), Fluent's parts, colours and
   arrows, for every `ScrollViewer`: pages, sidebar list, Up next, Queue, search, Quick search, dialogs.
   - The thumb is laid out across the whole bar width at all times, so the whole 16px column grabs it, at rest too. At
     rest it draws the 2px line inside that area (its `Padding`), in place of Fluent's scale transform.
   - Page buttons above and below the thumb take clicks at rest too, so a click moves one page.
   - Thumb minimum length 40px (Fluent: 16px).
2. **`Views/Controls/ScrollBarReveal.cs` owns when the bar is wide** (the `wide` class): 0.1 s after the pointer comes
   on the bar, wide while the thumb is held (also when the pointer leaves sideways), back to the thin line 2 s after
   the pointer has left and the thumb is let go. It runs on the UI thread with one `DispatcherTimer` per bar and no
   locks.
3. **The page bar starts under the top bar**: `ScrollViewer.page` gets a 64px top margin (92px on Windows).
4. **Windows**: `MainWindow` adds the `win` class, and the bars at the window's right edge (the page and Up next,
   `ScrollViewer.edge`) keep an 8px right inset, out of the resize border.

No copy changes. No new screens. The look at rest and when wide stays Fluent's overlay bar.

## Files

- `src/clients/Coral.Desktop/Views/ScrollBar.axaml` (new), `App.axaml`
- `src/clients/Coral.Desktop/Views/Controls/ScrollBarReveal.cs` (new)
- `src/clients/Coral.Desktop/Views/Styles.axaml`, `MainWindow.axaml`, `MainWindow.axaml.cs`, `NowPlayingPanel.axaml`
- `tests/clients/Coral.Desktop.Tests/ScrollBarTests.cs` (new)

## How it is tested

New `ScrollBarTests` (`[AvaloniaFact]`, from `ViewShell.Create()`; fake API with 30,000 tracks on the Tracks page):

- **Grab at the top of a page**: move the mouse to the bar column at the thumb's height, press, drag 200px down. The
  offset moves by the dragged share of the scroll range. Fails on main (the top bar takes the press).
- **Grab at once, anywhere in the column**: mid-page, move and press at once (no wait) 3px from the bar's left edge.
  The drag moves the page. Fails on main (only the 2px line grabs).
- **Held while dragging sideways**: press the thumb, move 300px left, wait past `HideDelay`, move down. The bar is still
  expanded and the page still follows. Release, wait past `HideDelay`: the bar is collapsed.
- **Page click**: a click below the thumb moves the offset by one viewport.
- **30,000 tracks**: the thumb is at least 40px; a drag in 20 steps moves the offset in 20 rising, even steps (no jump
  back).
- **Everywhere**: every bar in the window (pages, sidebar, Up next, card rows) has Coral's theme, and a press 3px into
  the sidebar's bar grabs its thumb. Up next has at most 6 rows and doesn't scroll at the window's minimum size, so
  it is checked for the theme only.
- **Windows**: with the `win` class the page bar ends 8px from the window's right edge and starts at 92px.
- **It still hides**: after hover and `HideDelay` with the mouse away, the thumb draws as the thin line.
- Headless renders (`CORAL_VIEW_OUT`) of the bar at rest, on hover and while dragged, dark and light, with real music
  from `RealServer.SignIn()`, for the task.
- The real app under Xvfb with an XTest mouse on Linux, the same steps, written down in the PR.
- The whole `Coral.Desktop.Tests` suite.

## Open questions

1. Windows and Mac were not run. The Windows resize border comes from reading Avalonia's source; a tester on Windows
   confirms the 8px inset. On a Mac the window border is outside the window, so no inset there.
2. The wide width stays Fluent's 16px.
