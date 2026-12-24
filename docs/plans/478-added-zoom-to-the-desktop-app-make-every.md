# 478: Added zoom to the desktop app: make everything larger or smaller with Ctrl + and Ctrl −

## In the app now

The box has no display, so I drew the real main window in a headless view test on the `coral` server (real music),
signed in, Home at 1440×900 and at the smallest window, 768×640:

- Ctrl + (the `=` key) and Ctrl + on the number pad change nothing. The frames before and after the keys are the same,
  pixel for pixel. There is no zoom and no View › Zoom item on the Mac.
- A spike: the whole window content under a 2× `LayoutTransformControl`. Text and icons stay sharp. Covers get blurry:
  cards load the 300 px Medium picture and decode it at twice the laid-out width, too small at 2×. Menus open at the
  right place but at 100 %, since popups live in the window's overlay layer, outside the content.
- The smallest window at 200 % lays out like 384×320. I drew the window at that size: the rail runs under the player
  bar, the account circle sits on top of Artists, the album header and Settings cards are cut off on the right.
  At 512×427 (150 %) the album's Shuffle button and the player bar's right end are cut off.

So the layout cannot go below 768×640. The user chose (question in the task): the layout keeps 768×640, the window
grows with the zoom, and Zoom In stops at the largest step the screen holds.

## Goal

- Ctrl + and Ctrl − (⌘ on the Mac) make the whole app larger and smaller. Ctrl 0 puts it back to 100 %. Text, covers,
  spacing and icons change together, as in a browser.
- Steps: 80, 90, 100, 110, 125, 150, 175, 200 %.
- Every window, dialog, menu, submenu, flyout and tooltip follows at once. Coral remembers the zoom.
- The layout follows: at 150 % a 1200 wide window lays out like 800 wide and gets the rail.
- Sharp text and icons, covers loaded large enough, clicks, drags and scrolling on the right place. The zoom multiplies
  the system's display scaling.
- Mac: View › Actual Size (⌘0), Zoom In (⌘+), Zoom Out (⌘−).
- No row in Settings, no other new UI. The one visible addition is the toast.

## What gives way at small sizes

The app's layout never goes below its 768×640 minimum:
- The window's minimum size is 768×640 times the zoom. Zoom In makes a smaller window larger, and keeps it on its screen.
  The new frame is the new size plus the old frame's margins; once the native window has its new size, Coral checks
  its real frame against the work area again.
- The space used is the screen's work area, without the taskbar, Dock or menu bar. Zoom In stops at the largest step
  whose 768×640 × zoom fits there, less the window's own frame. Example: a 1366×768 laptop with a 40 px taskbar holds
  110 % (100 % with a 38 px title bar), a 1920×1080 screen holds 150 %, a 2560×1440 screen holds 200 % (at 100 %
  system scaling; the system's scaling counts too).
- At that step a further Zoom In shows "150 %. That is the most this screen can hold."
- On start (and when the window moves to another screen) Coral uses the saved zoom, or the largest step that fits when
  it is smaller. The saved choice stays as it was, so the larger screen gets it back.
- Zoom Out and Ctrl 0 always work. 80 % and 90 % fit wherever 100 % does.
- A maximised or full screen window is never resized. Zoom In stops at the largest step whose 768×640 × zoom fits in
  the window as it is.
- The mini player (320×456, fixed) becomes 320×456 × zoom. It checks its own screen with its own size and shows the
  largest step that fits there, at most the app's.
- A window saved at 100 % and opened at 200 % grows to the zoomed minimum and stays on its screen (`WindowPlace.Fit`).

## Copy

| Where | Before | After |
|---|---|---|
| Toast after a zoom key or menu item | — | "125 %" (the new step) |
| Toast when Zoom In can go no further | — | "150 %. That is the most this screen can hold." (the step it is at) |
| Mac View menu | — | "Actual Size" |
| Mac View menu | — | "Zoom In" |
| Mac View menu | — | "Zoom Out" |

The toast is the app's own `ToastViewModel` with no cover and no undo. The menu names are Apple's.

## How it works

### The zoom value

- `ShellViewModel` (new partial `ViewModels/Zoom.cs`): `Zoom` (the chosen step, saved), `ShownZoom` (the step in use,
  at most the largest that fits), `ZoomIn()`, `ZoomOut()`, `ResetZoom()`. The steps are one array.
  `MaxZoom` is set by the main window from its screen. All on the UI thread, no locks.
- `Preferences` gets `double? Zoom` (null: 100 %). Saved with `SavePrefs` as the other choices.
- Zoom Out from a capped step goes one step under the shown step, and that becomes the saved choice. Zoom In past the
  cap keeps the saved choice and shows the "most this screen can hold" toast.

### Drawing it

- `MainWindow.axaml` and `MiniPlayerWindow.axaml`: the root content goes inside a `LayoutTransformControl` with a
  `ScaleTransform` of `ShownZoom`. Layout, hit testing, pointer positions, drags (`Bar`, playlist reorder, window
  drag) and scrolling all go through Avalonia's transform, so they stay right. The dialogs (`ModalLayer`) and the
  toast are inside the content, so they zoom with it.
- Popups (menus, submenus, flyouts, tooltips) are overlays outside the content. Avalonia's
  `Popup.InheritsTransform` scales a popup by its anchor's transform and tracks changes while it is open
  (`Popup.UpdateHostSizing`, `TransformTrackingHelper`). A `Popup` style in `Styles.axaml` turns it on for every
  popup (Avalonia does not allow overriding the default on `Popup` itself).
- Popup offsets are not scaled by Avalonia. `MenuHost` multiplies its offsets (shadow room, the 4 px gap, the player
  bar's `above`) by the zoom. The submenu offsets in `Styles.axaml` (−18, −14) and the player bar's tooltip offset
  (−8) get the same, by a binding to the zoom. Flyouts have no offsets.
- macOS: the room for the traffic lights stays 52 real pixels (`SidebarPanel`/`RailPanel` top margin is 52 ÷ zoom).
  Windows caption buttons are Coral's own drawing and zoom with the rest (approved). Linux's title bar is drawn by the
  desktop, so Coral can't zoom it; it keeps the system's size.
- Windows snap layouts: Coral's maximise button had no system role, so Windows 11 never opened its snap layouts on it
  (also on main). It now has `Win32Properties.NonClientHitTestResult = MaxButton`, Avalonia's way to give a drawn
  button that role. Avalonia finds it by hit testing the window, so it follows the zoom. To try on Windows.

### Layout

- `MainWindow.UpdateLayoutMode`: tablet when `ClientSize.Width ÷ zoom < 1024` (now `ClientSize.Width < 1024`).
- `ContentWidth` already comes from `ContentArea.Bounds`, which is in zoomed units, so card grids follow.
- `MinWidth`/`MinHeight` = 768×640 × zoom. `FitToScreen`, `OpenWhereItWas` and `WindowPlace.Fit` use those. The saved
  window place stays in real pixels.
- The largest step: from `Screens.ScreenFromWindow(this).WorkingArea ÷ Scaling`, checked on open, on a zoom key, and
  when the window moves to another screen (`PositionChanged`, `ScalingChanged`).

### Sharp pictures

- `Cover` decodes at `laid-out width × RenderScaling × zoom` (at least 2×, as now). An explicit `DecodeWidth` (album
  header 464, mini player 640) is multiplied by the zoom.
- Zoomed in, when the screen pixels a cover covers (laid-out width × display scale × zoom) are more than the page's
  picture has, `Cover` asks for the next size: `size=Small` (100 px) → `Medium` (300) → `Original`. At 100 % and less
  it keeps the page's size, so 100 % loads what it always did. Example: a 169 card keeps Medium up to 175 % on a 1×
  display and takes Original at 200 %. Both URL forms the app uses carry `size=` (`/api/artwork/{id}?size=…` and
  `api/Artwork?albumId=…&size=…`). `ImageStore` keeps caching per URL and width.
- `Decorations` and `Wash` draw their own bitmaps at `RenderScaling`; they use `RenderScaling × zoom` (one line each).
  They draw again when their size changes, which a zoom of the main window causes. No more code for them.
- Text and vector icons are drawn by Skia at the final scale, so they stay sharp (seen in the spike).

### Keys

- `ShellViewModel.ZoomKey(Key, string? symbol, KeyModifiers)`: Ctrl (⌘ on the Mac), with or without Shift, no Alt.
  - In: `Key.OemPlus`, `Key.Add` (number pad), or the symbol `+` or `=` (US `=` key, and `+` with Shift).
  - Out: `Key.OemMinus`, `Key.Subtract`, or the symbol `-`.
  - Reset: `Key.D0`, `Key.NumPad0`, or the symbol `0`.
  - `KeyEventArgs.KeySymbol` covers keyboards where + needs Shift, or sits on another key (German `+` key).
- `MainWindow`'s tunnel key handler calls it. The mini player has no toast, so the zoom keys do nothing there and the
  Mac View zoom items are greyed while only it shows; it follows the zoom set in the main window. These keys have no meaning in a text field on
  Windows, Linux or macOS, nor in Avalonia's `TextBox`, so they work while typing, as in a browser. A control that
  handles the key first keeps it.
- Input methods (checked in Avalonia's source): on Windows a key the IME takes arrives as `Key.ImeProcessed`, which
  `ZoomKey` ignores. On Linux (IBus, Fcitx) Avalonia gives each key to the input method first and passes on only the
  keys it doesn't take (`X11Window.Ime.cs`). macOS: ⌘ keys go to the menu first, as in every Mac app; not tried.
- Accessibility shortcuts stay with the system: only Ctrl (⌘) with or without Shift zooms, so Windows Magnifier
  (Win +, Win −, Ctrl Alt …), macOS Zoom (⌥⌘ =, ⌥⌘ −) and GNOME's magnifier (Super Alt =) are left alone.
- Mac: the View menu items (after Up Next, before Enter Full Screen, as in Safari) with ⌘0, ⌘+ and ⌘−, through
  `MacMenu.Add`. Window › Coral already had ⌘0 to bring the main window back. ⌘0 is Actual Size while the main window
  shows, and Window › Coral while it doesn't (the mini player, or closed to the Dock), with `MacMenu`'s `keyed`. Avalonia gives `Key.OemPlus` the `=` key as its key equivalent (`KeyTransform.mm`), so the menu
  shows ⌘= and takes ⌘=. ⌘+ (Shift =) reaches the window, whose handler zooms in too.

## Files

- `src/clients/Coral.Desktop/ViewModels/Zoom.cs` (new): steps, `Zoom`, `ShownZoom`, `MaxZoom`, the three actions,
  the toasts, `ZoomKey`.
- `src/clients/Coral.Desktop/Services/PreferencesStore.cs`: `Zoom`.
- `src/clients/Coral.Desktop/Views/MainWindow.axaml(.cs)`: the transform, min size, layout mode, largest step, keys,
  Mac margins.
- `src/clients/Coral.Desktop/Views/MiniPlayerWindow.axaml(.cs)`: the transform, size, keys.
- `src/clients/Coral.Desktop/Views/MacMenu.cs`: three View items.
- `src/clients/Coral.Desktop/Views/Zoom.cs` (new): the zoom in use for the views, and its transform.
- `src/clients/Coral.Desktop/Views/MenuHost.cs`, `Views/Styles.axaml`, `Views/PlayerBar.axaml`: the popup style, offsets × zoom.
- `src/clients/Coral.Desktop/Views/Controls/Cover.cs`, `Views/Decorations.cs`, `Views/Controls/Wash.cs`: pixel sizes.
- `docs/design/web/README.md`: one line under the desktop window section about zoom and its minimum size.
- Tests in `tests/clients/Coral.Desktop.Tests`.

## Tests

- `ZoomTests` (no views): steps up and down, the ends (80, 200), Ctrl 0, the cap and its toast, Zoom Out from a
  capped step, the saved choice kept on a smaller screen, prefs saved and read back.
- `ZoomKeyTests`: Ctrl `=`, Ctrl Shift `=`, Ctrl `+` symbol, number pad + − 0, Ctrl `-`, Ctrl 0, ⌘ on the Mac,
  Alt and no modifier ignored, keys in a focused search field.
- `ZoomViewTests` (headless, `ViewShell.Create()`):
  - At 150 % a 1200 wide window is in tablet; at 100 % it is not.
  - A menu from a ··· button is 1.5× wide and hangs 4 × 1.5 under the button, right edges aligned. A submenu and a
    tooltip are scaled too. A menu open while the zoom changes follows.
  - A click on a zoomed nav button hits it.
  - A card's cover asks for `Medium` at 100 % and 110 %, and `Original` at 200 %.
  - A drag on the volume bar at 150 % sets the volume under the pointer.
  - The window grows to the zoomed minimum; the largest step from a given work area.
  - A maximised window keeps its size and Zoom In stops at what fits it.
  - A window saved at 100 % (1000×700 near the bottom right) opens at 200 % as 1536×1280, inside the screen.
  - The mini player is 320×456 × zoom; the largest step for its size on a given screen.
  - On Windows the maximise button (and its icon) has the MaxButton role, and hit testing finds it at 200 %.
  - Magnifier keys and `Key.ImeProcessed` are left alone.
- Screenshots for the pull request (`CORAL_VIEW_OUT`, real music from `RealServer.SignIn()`): Home, an album, Settings
  and an open menu at 80, 150 and 200 %, in the smallest window (768×640 × zoom) and a normal one (1440×900, which
  grows to 1536×1280 at 200 %). Windows' caption buttons at 200 % (`Chrome.ForceWindows`). Linux's title bar is the
  system's and can't be drawn headless.
- The whole `Coral.Desktop.Tests` suite, and a look at `PlayerBarLayoutTests` with zoom.

## Open questions

- The Mac menu can't be tried in this box. From Avalonia's source the Zoom In item shows ⌘= (Apple's apps show ⌘+);
  both keys zoom in.
- Snap layouts on the maximise button and the Mac menu need a real Windows and Mac to try.
