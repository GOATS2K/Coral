# 424: Coral.Desktop: the mouse's back and forward buttons go back and forward

## Goal

The side buttons of a mouse go back and forward in the main window, as in a browser and as the top bar's two round
buttons do (`GoBack` / `GoForward` in `ViewModels/ShellViewModel.cs`). XButton1 is back, XButton2 is forward.
Desktop only. Coral.Web, Coral.iOS and the server don't change.

## What Avalonia does today (11.3.23, read in its source)

- **Windows** (`Avalonia.Win32/WindowImpl.AppWndProc.cs`): `WM_XBUTTONDOWN/UP` become `XButton1Down/Up` or
  `XButton2Down/Up` (from the high word of wParam). `WM_NCXBUTTONDOWN` too. `WM_APPCOMMAND` is not handled, so a
  driver that sends only `APPCOMMAND_BROWSER_BACKWARD` reaches nothing.
- **macOS** (`native/Avalonia.Native/src/OSX/AvnView.mm`, `otherMouseDown`/`otherMouseUp`): `buttonNumber` 3 and 4
  become XButton1 and XButton2.
- **X11** (`Avalonia.X11/X11Window.cs` and `XI2Manager.cs`): buttons 8 and 9 become XButton1 and XButton2.
- **Headless** (`Avalonia.Headless/HeadlessWindowImpl.cs`): `MouseDown(point, MouseButton.XButton1)` raises the same
  raw event, so the tests drive the real path.
- **Browser keys:** Windows maps `VK_BROWSER_BACK/FORWARD` to `Key.BrowserBack/BrowserForward`. X11 leaves `Key`
  at `None` (its keysym rows are commented out) but sets `PhysicalKey.BrowserBack/BrowserForward` (keycodes 166/167).
  macOS maps neither (rows commented out in `KeyTransform.mm`).
- **Alt+Left / Alt+Right:** Coral does nothing with them today (`HandleKey` returns false for any modifier). In a
  text field Avalonia's TextBox may move the caret. This stays as it is.
- Avalonia's own controls ignore the side buttons: `Button` presses and releases only on Left; `FocusManager`
  focuses only on Left; `Gestures` taps only on Left or Right; menu items click only on Left. Coral's own drag
  handlers (`BeginDrag`, the mini player's and sign-in's drag areas, `Bar`, the playlist and Up next reorder) check
  the left button.

Only Windows' and macOS' paths were checked in source. X11 was too, and the headless tests run the code above that
layer on Linux. No real mouse was tried on any system. The PR says so.

## What changes

### `Views/MainWindow.axaml.cs`

One window-wide tunnel handler for `PointerPressedEvent` (registered with `handledEventsToo: true`), ahead of every
control:

1. If the press's `PointerUpdateKind` is not `XButton1Pressed` or `XButton2Pressed`, return.
2. **A menu or popover is open** (the press lands on the `LightDismissOverlayLayer`): leave the press unhandled, so
   Avalonia's light dismiss closes the menu. Remember this press. The app's `ContextMenu` passes the dismiss press
   through to the control under it (`OverlayDismissEventPassThrough = true`, `Popup.PassThroughEvent` raises the same
   args again). When the handler sees the remembered press again, it marks it handled and returns. So the press
   closes the menu and does nothing else. No navigation.
3. **Inside an open menu or popover** (the source is inside an `OverlayPopupHost`): mark it handled and close the
   menu. The host's logical parent is its `Popup` (`Popup.cs` sets it with `SetParent(this)`). Walk up the logical
   tree to the outermost `ContextMenu` (a submenu's popup sits under the root menu) and `Close()` it; for any other
   popup (a Flyout such as the banner's Play on menu) set the outermost `Popup.IsOpen = false`. No navigation.
   A press inside a popup never reaches the window: its route goes host → `Popup` and ends there, since a `Popup`
   has no visual parent (`Interactive.InteractiveParent`). So a static class handler on `OverlayPopupHost` (tunnel,
   handled too) passes side-button presses in a main-window popup to the same handler.
4. Otherwise mark it handled, so no row, card, button, text field or drag area acts on it, and call
   `Shell.SideButton(back: kind == XButton1Pressed)`.

The empty search field's tunnel handler (`Search.AddHandler(PointerPressedEvent, ..., handledEventsToo: true)`) opens
Search on any press today. It returns for a side-button press (same check as step 1).

The `KeyDownEvent` tunnel handler maps an X11 `Key.None` with `PhysicalKey.BrowserBack/BrowserForward` to
`Key.BrowserBack/BrowserForward` before it calls `HandleKey`.

### `ViewModels/Keys.cs`

- `SideButton(bool back)`: does nothing when not signed in (the sign-in page), while `Modal` is set (a dialog), or
  while setup shows (see below).
  Else it runs `GoBack` or `GoForward`, which already do nothing at the end of history.
- `HandleKey`: `Key.BrowserBack` and `Key.BrowserForward` (no modifiers) call `SideButton` and return true.

### Not changed

- The mini player is its own window and gets no handler, so it ignores the buttons.
- Before sign-in the window shows only the sign-in view; `SideButton` checks `IsSignedIn`. Sign out also clears
  history.
- **Setup (task 414).** This branch has no setup page yet. Task 414 adds a `SetupView` whose step 2 runs while the
  shell is already signed in, with the pages hidden behind it. When this task is built, if 414 is on main, rebase on
  it and make `SideButton` (and the browser keys) also do nothing while `Shell.Setup` is set (or `IsSettingUp`), with
  test 11 below. If 414 is not merged yet, the PR says so, and 414's branch adds the check when it merges second.
  When this was built (main at 1c2c5a52), 414 was not merged. The PR says so; the user told 414 to add the check
  and test 11 if this task merges first.

### `docs/design/web/README.md`

Under "Desktop" → "Window", after "Touch screens (Windows)":

- — → "- **Mouse side buttons:** back and forward go back and forward, like the top bar's buttons. They do nothing
  while a dialog is open. With a menu open, a press closes the menu."

No other copy. No look changes, so no screenshots.

## Files

- `src/clients/Coral.Desktop/Views/MainWindow.axaml.cs`
- `src/clients/Coral.Desktop/ViewModels/Keys.cs`
- `docs/design/web/README.md`
- `tests/clients/Coral.Desktop.Tests/SideButtonTests.cs` (new)

## Tests

Headless `[AvaloniaFact]` tests from `ViewShell.Create()` and `Window()`, pressing with
`window.MouseDown(point, MouseButton.XButton1)` then `MouseUp`, at the centre of the control under test:

1. **Back:** Home → Albums, XButton1 over the page → Home. `CanGoForward` is true.
2. **Forward:** then XButton2 → Albums.
3. **Nothing to go to:** one page only. XButton1 and XButton2 leave `CurrentPage` the same object, and nothing throws.
4. **Track row:** an album page with stubbed tracks, opened after Home. XButton1 over a `tr` row → Home.
   `Player.Current` is null (nothing plays) and the row has no focus.
5. **Card:** Albums (stubbed albums) after Home. XButton1 over a card → Home. No album page was opened
   (history forward is Albums).
6. **Empty search field:** at the end of history, XButton1 and XButton2 over the field: `CurrentPage` is never a
   `SearchPageViewModel`. With history, XButton1 over it goes back.
7. **Dialog open:** `Modal = new ConfirmDialog(...)`. XButton1 over the dialog and over the scrim: page and
   `Modal` unchanged.
8. **Menu open:** the test first checks the menu drew in the window's overlay layer (its `OverlayPopupHost` is a
   child of `OverlayLayer.GetOverlayLayer(window)`, and the light-dismiss layer shows), so the headless tests run the
   app's popup path. The test app (`Snapshots.cs`) needs no change: the headless window has no native popups
   (`HeadlessWindowImpl.CreatePopup` returns null), so Avalonia falls back to overlay popups.
   Then: right-click a track row (the row menu opens). XButton1 elsewhere on the page: the menu is closed,
   `CurrentPage` unchanged, nothing plays. A second XButton1 goes back.
9. **Sign-in page:** after `SignOut()`, XButton1 does nothing and nothing throws.
10. **Browser keys:** `KeyPress(Key.BrowserBack)` goes back, `Key.BrowserForward` goes forward; the X11 form
    (`Key.None` with `PhysicalKey.BrowserBack`) goes back too. Not with a dialog open.
11. **Setup** (only once 414 is in): while setup shows after sign-in, XButton1 and XButton2 leave `CurrentPage`
    unchanged.
12. **Press inside a menu:** right-click a track row, then XButton1 over a menu item: the menu is closed, the item's
    action did not run, `CurrentPage` unchanged. The same for the Play on banner menu (a Flyout).
13. **Player bar:** a track loaded and paused. XButton1 over the Play button goes back; the player is still paused.
    XButton1 over the seek bar: back, and the position is unchanged.
14. **Up next panel:** the panel open with a queue. XButton1 over an Up next row goes back; nothing plays and the
    queue order is unchanged.
15. **Text field:** a page with a text field (the Settings device name field, or a dialog-free field on the page).
    XButton1 over it goes back; the field did not take focus.
16. **Drag area:** XButton1 over the top bar's empty part and over the sidebar's drag area goes back. No drag starts
    (headless `BeginMoveDrag` is not observable, so the test checks the press reached `SideButton` and was handled
    before `BeginDrag`, which also checks the left button).

Run: `dotnet test tests/clients/Coral.Desktop.Tests` (all of it, to see nothing else changed).

## Open questions

- Alt+Left / Alt+Right stay unhandled. They could become back and forward, as in browsers, but the task asks only
  to report them.
- `WM_APPCOMMAND` on Windows is not handled by Avalonia. Mice whose driver sends only that will not work. Fixing it
  would need a Win32 message hook; left out.
