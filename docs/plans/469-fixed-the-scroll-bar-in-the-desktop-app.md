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

Not checked yet (needs the real windowing system):

- **Windows**: whether the resize border of the extended client area (`ExtendClientAreaChromeHints.NoChrome` in
  `MainWindow.ConfigureChrome`; Avalonia's `WindowImpl.HitTestNCA` returns `HTRIGHT` for the right `borderThickness`
  of the window rect) lies on top of the bar's right pixels. Fluent puts the thin line at the bar's right edge, which
  is the window's right edge when Up next is closed.
- The real app on Linux X11 with a real mouse. During the build step I will run it under Xvfb and move the mouse with
  XTest (python-xlib in /job/work), to check the same steps outside headless. libmpv is missing in the box, so
  playback is off there.

## What changes

All in `src/clients/Coral.Desktop`, mostly `Views/Styles.axaml`.

1. **Coral's own ScrollBar theme** (a `ControlTheme` for `ScrollBar`, based on Fluent's, in `Views/Styles.axaml` or a
   new `Views/ScrollBar.axaml` merged into the app styles). One theme for every `ScrollViewer`: pages, sidebar list,
   Up next, Queue, search, Quick search, dialogs.
   - The thumb is laid out across the whole bar width at all times, so the whole 16px column grabs it, at rest too. It
     draws a thin line inside that area at rest (a child `Border` that changes width) in place of Fluent's
     `RenderTransform` scale, which shrinks the hit area.
   - The bar widens as soon as the pointer is on it: `ShowDelay` about 0.1 s (from 0.5 s). It keeps Fluent's
     `HideDelay` (2 s) after the pointer leaves.
   - While the thumb is pressed the bar stays expanded (`:pressed` on the thumb keeps the wide look, and the bar does
     not collapse until it is let go). After release away from the bar it collapses after `HideDelay`.
   - Page buttons above and below the thumb take clicks at rest too (transparent fill), so a click moves one page.
   - Thumb minimum length 40px (Fluent: 16px), so a long list keeps a thumb you can hit.
   - Colours stay Fluent's resources, so dark and light look as today.
2. **The bar starts under the top bar.** On the page `Scroller` in `MainWindow`, the vertical bar gets a top margin of
   the top bar's height (64, or 92 on Windows, set next to `PageColumn.Margin` in `ConfigureChrome`). The content still
   scrolls under the frosted top bar; only the bar is shorter. Other scroll areas get the same if a header lies over
   them (I check Up next, Queue and Quick search in the build step).
3. **Window edge (Windows)**: if the right resize border overlaps the bar, the bar keeps a right inset equal to that
   border so both work. This is decided on Windows (open question 1).

No copy changes. No new screens. The look at rest and when expanded stays Fluent's overlay bar.

## Files

- `src/clients/Coral.Desktop/Views/Styles.axaml` (the `ScrollViewer` style, the new `ScrollBar` theme), or a new
  `Views/ScrollBar.axaml` if the theme is long.
- `src/clients/Coral.Desktop/Views/MainWindow.axaml` and `MainWindow.axaml.cs` (the bar's top margin on `Scroller`).
- Maybe `Views/NowPlayingPanel.axaml`, `Views/QuickSearchView.axaml`, `Views/ModalLayer.axaml` if a header lies over
  their bar.
- `tests/clients/Coral.Desktop.Tests/ScrollBarTests.cs` (new).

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
- **Everywhere**: each `ScrollViewer` kind (sidebar list, Up next, Quick search list, a dialog list) has Coral's bar
  theme, and a press 3px into its bar grabs the thumb.
- **It still hides**: after hover and `HideDelay` with the mouse away, the thumb draws as the thin line.
- Headless renders (`CORAL_VIEW_OUT`) of the bar at rest, on hover and while dragged, dark and light, with real music
  from `RealServer.SignIn()`, for the task.
- The real app under Xvfb with an XTest mouse on Linux, the same steps, written down in the PR.
- The whole `Coral.Desktop.Tests` suite.

## Open questions

1. Windows: does the right resize border overlap the bar? I can't run Windows here. I will check Avalonia's
   `HitTestNCA` against the window and client rects and say what I found; a tester on Windows confirms it. If it
   overlaps, the bar gets a right inset (change 3).
2. Mac: not tried. Avalonia draws the same bar there; the macOS window border is outside the window, so I expect no
   fight with resizing.
3. The expanded width stays Fluent's 16px. Say if you want it wider.
