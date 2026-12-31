using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views.Controls;

namespace Coral.Desktop.Views;

/// <summary>
/// The main window's chrome: the client area extends under the title bar.
/// macOS keeps the traffic lights (52px of the sidebar) with native AcrylicBlur behind the sidebar; Windows 11 gets
/// Mica behind the sidebar and our own 46×32 caption buttons; Linux, or no blur, gets a solid sidebar.
/// </summary>
public partial class MainWindow : Window
{
    private MiniPlayerWindow? _mini;
    private bool _spaceTaken;

    static MainWindow()
    {
        // A press inside a menu never reaches the window: its route ends at the Popup, which has no visual parent
        // (Interactive.InteractiveParent). Take side-button presses at the menu's host instead.
        PointerPressedEvent.AddClassHandler<OverlayPopupHost>((host, e) =>
        {
            if (TopLevel.GetTopLevel(host) is MainWindow window) window.OnSideButton(host, e);
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    public MainWindow()
    {
        InitializeComponent();
        Title = Services.TryCopy.Title; // "Coral (try 429)" for a try copy of a task's branch
#if DEBUG
        // Avalonia DevTools on F12 (Debug builds only; Release has no Avalonia.Diagnostics).
        this.AttachDevTools();
#endif
        ConfigureChrome();
        SearchHint.Text = Chrome.Mac ? "⌘K" : "Ctrl K";
        FitToScreen();
        SortButton.Click += (_, _) => ShowSortMenu();
        Activated += (_, _) => Shell?.WindowFocused();
        // Right-click on rows, cards, artist cells and the player bar's track, and every ··· button.
        AddHandler(ContextRequestedEvent, OnContextRequested);
        AddHandler(Button.ClickEvent, OnMoreClicked);
        // Touch: press-and-hold raises ContextRequested at the finger (Avalonia's Control.OnHoldEvent). The row is a
        // Button that still holds the pointer, so lifting the finger would also click it (play); letting go of the
        // capture once the menu is up un-presses it (Button.OnPointerCaptureLost).
        AddHandler(PointerPressedEvent, (_, e) => _pressing = e.Pointer, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerPressedEvent, OnSideButton, RoutingStrategies.Tunnel, handledEventsToo: true);
        // Ctrl/⌘-click and Shift-click pick track rows, ahead of the row's own press, so they never play.
        AddHandler(PointerPressedEvent, OnRowPressed, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, (_, _) =>
        {
            if (_clearsPick) Shell?.ClearPick();
            _clearsPick = false;
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        _ = new FileDrag(this);
        AddHandler(Gestures.HoldingEvent, (_, e) =>
        {
            if (e is { HoldingState: HoldingState.Started, Handled: true }) _pressing?.Capture(null);
        }, handledEventsToo: true);
        // Esc clears picked rows; a dialog's Esc is handled first.
        KeyDown += (_, e) =>
        {
            if (!e.Handled && e.Key == Key.Escape && Shell?.ClearPick() == true) e.Handled = true;
        };
        // Esc takes a banner that stays (went offline) away; a dialog's Esc is handled first.
        KeyDown += (_, e) =>
        {
            if (e.Handled || e.Key != Key.Escape || Shell is not { Toast.Sticky: true } shell) return;
            shell.Toast = null;
            e.Handled = true;
        };
        // Space and the media keys (ShellViewModel.HandleKey), ahead of the focused control. A Button clicks on Space's
        // key-up (Avalonia Button.OnKeyUp), so the key-up of a Space we took is swallowed too.
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Handled || Shell is not { } shell) return;
            var typing = FocusManager?.GetFocusedElement() is TextBox;
            // X11 has no Key for the browser keys, only their PhysicalKey.
            var key = e is { Key: Key.None, PhysicalKey: PhysicalKey.BrowserBack } ? Key.BrowserBack
                : e is { Key: Key.None, PhysicalKey: PhysicalKey.BrowserForward } ? Key.BrowserForward
                : e.Key;
            if (e.Key == Key.Space) _spaceTaken = false;
            // Ctrl/⌘+Space on a focused track row adds or removes it from the pick.
            if (e.Key == Key.Space && e.KeyModifiers == ShellViewModel.PickModifier && !typing
                && FocusManager?.GetFocusedElement() is Button { DataContext: TrackRowViewModel row } focused && focused.Classes.Contains("tr")
                && shell.PickClick(row, focused.FindAncestorOfType<ItemsControl>()?.ItemsSource, ShellViewModel.PickModifier))
            {
                e.Handled = true;
                _spaceTaken = true;
                return;
            }
            // Ctrl + and Ctrl − zoom, also while typing: no text field uses them.
            if (shell.HandleZoomKey(e.Key, e.KeySymbol, e.KeyModifiers))
            {
                e.Handled = true;
                return;
            }
            if (!shell.HandleKey(key, e.KeyModifiers, typing, MenuHost.IsOpen)) return;
            e.Handled = true;
            _spaceTaken = e.Key == Key.Space;
        }, RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, (_, e) =>
        {
            if (e.Key != Key.Space || !_spaceTaken) return;
            _spaceTaken = false;
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        // A toast stays while hovered or while its button has keyboard focus.
        // Its open menu holds it too: focus moving into the menu (another popup) leaves the banner, so it
        // doesn't close the banner and its menu 4 s later.
        void Held() => Shell?.HoverToast(ToastPill.IsPointerOver || KeyboardInToast() || _bannerMenu is { IsOpen: true });
        ToastPill.PointerEntered += (_, _) => Shell?.HoverToast(true);
        ToastPill.PointerExited += (_, _) => Held();
        ToastPill.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsKeyboardFocusWithinProperty) Held();
        };
        // The empty search field: a click opens the Search page (Recent searches); Down goes on to its first row.
        // Tab only focuses the field.
        Search.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (IsSideButton(e)) return;
            if (Shell is { SearchText.Length: 0 } shell) shell.OpenSearch();
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        Search.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Down || e.KeyModifiers != KeyModifiers.None || Shell is not { SearchText.Length: 0 } shell) return;
            if (shell.OpenSearch() is null) return;
            SearchView.FocusFirstRow(this);
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        Scroller.ScrollChanged += (_, _) =>
        {
            UpdateTopBar();
            if (Shell?.CurrentPage is { KeepsPlace: true } page && !_placing) page.ScrollY = Scroller.Offset.Y;
        };
        // Card grids take as many columns as the content width holds.
        ContentArea.PropertyChanged += (_, e) =>
        {
            if (e.Property == BoundsProperty && Shell is { } shell && ContentArea.Bounds.Width > 0) shell.ContentWidth = ContentArea.Bounds.Width;
        };
        // Under 1024 wide (the app's own units, so any display scaling, divided by the zoom) the tablet layout: rail,
        // overlaid Up next.
        PropertyChanged += (_, e) =>
        {
            if (e.Property == ClientSizeProperty) UpdateLayoutMode();
            if (e.Property == ClientSizeProperty && _growTo is { } to && ClientSize.Width >= to.Width && ClientSize.Height >= to.Height)
            {
                _growTo = null;
                if (WindowState == WindowState.Normal) KeepOnScreen(FrameSize ?? ClientSize);
            }
            if (e.Property == ClientSizeProperty || e.Property == WindowStateProperty) PlaceChanged();
            if (e.Property == WindowStateProperty || e.Property == ClientSizeProperty && WindowState != WindowState.Normal) UpdateMaxZoom();
            if (e.Property == WindowStateProperty && _closeAfterFullScreen && WindowState != WindowState.FullScreen)
            {
                _closeAfterFullScreen = false;
                Avalonia.Threading.Dispatcher.UIThread.Post(HideWindow);
            }
        };
        AttachEdges();
        PositionChanged += (_, _) =>
        {
            PlaceChanged();
            UpdateMaxZoom();
        };
        ScalingChanged += (_, _) => UpdateMaxZoom();
        Opened += (_, _) => UpdateMaxZoom();
        Zoom.Shared.PropertyChanged += OnZoom;
        Opened += (_, _) => PlaceChanged();
        _placeSettled.Tick += (_, _) => NotePlace();
        Activated += (_, _) => Services.MacApp.RememberMenuBar();
        Deactivated += (_, _) => KeepMenuBar();
        // A low rail drops its names, and a lower one scrolls as one (web: @container rail).
        Rail.PropertyChanged += (_, e) =>
        {
            if (e.Property != BoundsProperty) return;
            Rail.Classes.Set("low", Rail.Bounds.Height < 660);
            Rail.Classes.Set("lowest", Rail.Bounds.Height < 560);
        };
        // The rail's Search item: the Search page with its own field focused.
        RailSearch.Click += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() => FocusSearchField(), Avalonia.Threading.DispatcherPriority.Loaded);
        WindowDrag.Attach(RailLogo);
        WindowDrag.Attach(DragArea);
        WindowDrag.Attach(TopBar);
        WindowDrag.Attach(Brand);
        MinimizeButton.Click += (_, _) => WindowState = WindowState.Minimized;
        MaximizeButton.Click += (_, _) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        CloseButton.Click += (_, _) => Close();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is not ShellViewModel shell) return;
            UpdateMaxZoom();
            Zoom.Shared.Set(shell.ShownZoom);
            ApplyZoom();
            OpenWhereItWas(shell.Prefs.Window);
            UpdateLayoutMode();
            // The library on this computer: its folders come from the system's folder picker.
            shell.PickFolders = () => FolderPicker.PickSeveral(StorageProvider);
            shell.PickFolder = () => FolderPicker.Pick(StorageProvider, new Avalonia.Platform.Storage.FolderPickerOpenOptions { Title = "Choose folder" });
            shell.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ShellViewModel.Modal)) QuickSearchFocus(shell.Modal);
                if (e.PropertyName == nameof(ShellViewModel.CurrentPage)) ShowPlace(shell.CurrentPage);
                if (e.PropertyName == nameof(ShellViewModel.Tablet)) ApplyLayoutMode(shell.Tablet);
                if (e.PropertyName == nameof(ShellViewModel.NowPlayingOpen)) ApplyBars();
                if (e.PropertyName == nameof(ShellViewModel.ShownZoom)) Zoom.Shared.Set(shell.ShownZoom);
                // The banner's menu goes with the banner.
                if (e.PropertyName == nameof(ShellViewModel.Toast) && shell.Toast is not { OpensMenu: true }) _bannerMenu?.Hide();
            };
            shell.PlayOn.MenuRequested += ShowBannerMenu;
            shell.PlayOn.MenuClosing += () => _bannerMenu?.Hide();
            // A pick from the banner's menu closes both, once the pick has run.
            shell.PlayOn.RowPicked += () =>
            {
                if (_bannerMenu is not { IsOpen: true }) return;
                _bannerMenu.Hide();
                shell.Toast = null;
            };
        };
    }

    private ShellViewModel? Shell => DataContext as ShellViewModel;

    private void UpdateLayoutMode()
    {
        if (Shell is not { } shell || ClientSize.Width <= 0) return;
        var tablet = LayoutWidth < ShellViewModel.TabletBelow;
        shell.Tablet = tablet;
        ApplyLayoutMode(tablet);
    }

    /// <summary>The rail or the sidebar. Typing in one search field: the other one takes over, with the caret where it was.</summary>
    private void ShowRail(ShellViewModel shell, bool rail)
    {
        if (rail == shell.RailShown) return;
        var typing = FocusManager?.GetFocusedElement() is TextBox box && (box == Search || box == PageSearchBox()) ? box : null;
        var caret = typing?.CaretIndex ?? 0;
        shell.RailShown = rail;
        if (typing is not null) Avalonia.Threading.Dispatcher.UIThread.Post(() => FocusSearchField(caret), Avalonia.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>The Search page's own field (with the rail), when the Search page is open.</summary>
    private TextBox? PageSearchBox() =>
        this.GetVisualDescendants().OfType<SearchView>().FirstOrDefault()?.FindControl<TextBox>("PageSearchBox");

    /// <summary>The Up next panel beside the content, or over it with the panel shadow.</summary>
    private void ApplyLayoutMode(bool tablet)
    {
        Avalonia.Controls.Grid.SetColumn(UpNextHost, tablet ? 1 : 2);
        Avalonia.Controls.Grid.SetColumnSpan(UpNextHost, tablet ? 2 : 1);
        if (tablet) UpNextHost[!Border.BoxShadowProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("PanelShadow");
        else UpNextHost.ClearValue(Border.BoxShadowProperty);
        ApplyBars();
    }

    // MARK: The edges of the sidebar and Up next

    /// <summary>The width of a bar while its edge is dragged; the preferences get it at the end.</summary>
    private double? _draggedSidebar, _draggedUpNext;

    /// <summary>While the sidebar is dragged: Up next's width when the drag began, which it holds until the end.</summary>
    private double? _heldUpNext;

    private void AttachEdges()
    {
        SidebarEdge.Room = () => Room(shown => shown.Sidebar);
        UpNextEdge.Room = () => Room(shown => shown.UpNext);
        SidebarEdge.Moved += width =>
        {
            if (_draggedSidebar is null && Shell is { NowPlayingOpen: true } shell) _heldUpNext = ShownBars(shell).UpNext;
            _draggedSidebar = width;
            ApplyBars();
        };
        UpNextEdge.Moved += width =>
        {
            _draggedUpNext = width;
            ApplyBars();
        };
        SidebarEdge.Chosen += width =>
        {
            _draggedSidebar = null;
            _heldUpNext = null;
            if (width is { } chosen && Shell is { } shell) shell.SidebarWidth = chosen;
            ApplyBars();
        };
        UpNextEdge.Chosen += width =>
        {
            _draggedUpNext = null;
            if (width is { } chosen && Shell is { } shell) shell.UpNextWidth = chosen;
            ApplyBars();
        };
    }

    /// <summary>The window's width in the app's own units.</summary>
    private double LayoutWidth => ClientSize.Width / Zoom.Shared.Value;

    private Services.ShownBars ShownBars(ShellViewModel shell) => Services.BarWidths.Show(
        LayoutWidth, _draggedSidebar ?? shell.SidebarWidth, _heldUpNext ?? _draggedUpNext ?? shell.UpNextWidth, shell.NowPlayingOpen);

    /// <summary>What an edge starts from: its bar's width, and the most it can take before the content gets under its minimum.</summary>
    private BarRoom Room(Func<Services.ShownBars, double> bar)
    {
        if (Shell is not { } shell) return new BarRoom(0, 0);
        var shown = ShownBars(shell);
        var content = LayoutWidth - shown.Sidebar - shown.UpNext;
        return new BarRoom(bar(shown), bar(shown) + content - Services.BarWidths.ContentMin);
    }

    /// <summary>
    /// The rail's width as drawn. macOS keeps 88 real pixels of room for the traffic lights, which end at 70.
    /// </summary>
    internal static double RailWidth =>
        Chrome.Mac ? Math.Max(Services.BarWidths.Sidebar.Narrow!.Value, 88 / Zoom.Shared.Value) : Services.BarWidths.Sidebar.Narrow!.Value;

    /// <summary>The widths of the sidebar and Up next. In the tablet layout: the rail and 360, with no edges.</summary>
    private void ApplyBars()
    {
        if (Shell is not { } shell || ClientSize.Width <= 0) return;
        var narrow = Services.BarWidths.Sidebar.Narrow!.Value;
        var shown = shell.Tablet ? new Services.ShownBars(narrow, Services.BarWidths.UpNext.Normal) : ShownBars(shell);
        var rail = shown.Sidebar == narrow;
        ShowRail(shell, rail);
        Frame.ColumnDefinitions[0].Width = new GridLength(rail ? RailWidth : shown.Sidebar);
        UpNextHost.Width = shown.UpNext;
        SidebarEdge.IsVisible = !shell.Tablet;
        UpNextEdge.IsVisible = shell.NowPlayingOpen && LayoutWidth >= Services.BarWidths.UpNextMovesFrom;
    }

    /// <summary>The press that light-dismisses a menu, which a ContextMenu passes on to the control under it.</summary>
    private PointerPressedEventArgs? _dismissPress;

    private static bool IsSideButton(PointerPressedEventArgs e) =>
        e.GetCurrentPoint(null).Properties.PointerUpdateKind is PointerUpdateKind.XButton1Pressed or PointerUpdateKind.XButton2Pressed;

    /// <summary>
    /// The mouse's back and forward buttons, ahead of every control: the press goes one step through history and does
    /// nothing else. With a menu or popover open, it only closes it.
    /// </summary>
    private void OnSideButton(object? sender, PointerPressedEventArgs e)
    {
        if (!IsSideButton(e)) return;
        // The passed-on dismiss press (Popup.PassThroughEvent raises the same args again at the control under it).
        if (ReferenceEquals(e, _dismissPress))
        {
            _dismissPress = null;
            e.Handled = true;
            return;
        }
        // Outside an open menu: Avalonia's light dismiss closes it.
        if (e.Source is LightDismissOverlayLayer)
        {
            _dismissPress = e;
            return;
        }
        e.Handled = true;
        if (e.Source is Visual v && v.FindAncestorOfType<OverlayPopupHost>(includeSelf: true) is { } host)
        {
            ClosePopup(host);
            return;
        }
        Shell?.SideButton(back: e.GetCurrentPoint(null).Properties.PointerUpdateKind == PointerUpdateKind.XButton1Pressed);
    }

    /// <summary>A press inside a menu: close the outermost menu or popup that holds it (a submenu sits under its menu).</summary>
    private static void ClosePopup(OverlayPopupHost host)
    {
        // A menu's host sits under its Popup, whose logical parent is the menu's anchor. A submenu's Popup sits under
        // its item, so under the menu: close that menu.
        ContextMenu? menu = null;
        Popup? popup = null;
        for (ILogical? l = host; l is not null; l = l.LogicalParent)
        {
            if (l is ContextMenu m) menu = m;
            else if (l is Popup p) popup = p;
        }
        if (menu is not null) menu.Close();
        else if (popup is not null) popup.IsOpen = false;
    }

    private Flyout? _bannerMenu;
    private bool _bannerMenuByKeyboard;

    /// <summary>Keyboard focus is in the toast: a focused control there showing its focus ring (:focus-visible).</summary>
    private bool KeyboardInToast() =>
        ToastPill.IsKeyboardFocusWithin && FocusManager?.GetFocusedElement() is Control c && c.Classes.Contains(":focus-visible");

    /// <summary>
    /// The "can't play audio" banner's Play on… pill opens the device menu right-aligned with the pill, its bottom 8px
    /// above the banner. The banner stays while it's open; picking a device closes both.
    /// </summary>
    private void ShowBannerMenu()
    {
        if (Shell is not { } shell) return;
        if (_bannerMenu is null)
        {
            var menu = new PlayOnMenu { DataContext = shell.PlayOn };
            _bannerMenu = new Flyout { Placement = PlacementMode.TopEdgeAlignedRight, Content = menu };
            _bannerMenu.FlyoutPresenterClasses.Add("coral");
            // Closed by the mouse, focus comes back to the pill without a ring: that doesn't hold it (else the
            // banner stayed for good); a keyboard user's focus does.
            // A menu used from the keyboard (Escape, the arrows) gives focus back to the pill with its ring, so the
            // banner holds while the user is still on it (after Escape it timed out).
            menu.AddHandler(KeyDownEvent, (_, _) => _bannerMenuByKeyboard = true, RoutingStrategies.Tunnel, handledEventsToo: true);
            _bannerMenu.Closed += (_, _) =>
            {
                if (_bannerMenuByKeyboard && shell.Toast is { OpensMenu: true })
                {
                    // Focus back on the focused pill is ignored (no ring): let go first.
                    if (BannerPill.IsFocused) FocusManager?.ClearFocus();
                    BannerPill.Focus(NavigationMethod.Tab);
                }
                shell.HoverToast(ToastPill.IsPointerOver || KeyboardInToast());
            };
        }
        // The pill sits inside the banner: lift the menu by the gap between the banner's top and the pill's.
        var lift = BannerPill.TranslatePoint(default, ToastPill) is { } p ? p.Y : 0;
        ((Control)_bannerMenu.Content!).Margin = new Thickness(24, 40, 0, 8 + lift);
        shell.HoverToast(true);
        _bannerMenuByKeyboard = false;
        _bannerMenu.ShowAt(BannerPill);
    }

    /// <summary>The top bar's sort menu: the app menu at 220px with a checkmark column, right edges aligned.</summary>
    /// <param name="chip">The page's own sort chip (Tracks), else the top bar's button.</param>
    public void ShowSortMenu(Control? chip = null)
    {
        if (Shell?.CurrentPage is not { } page || (chip is null && !page.HasSort)) return;
        var entries = page.SortChoices.Select(c => new MenuEntry(c.Label, null, () => c.PickCommand.Execute(null)) { Checked = c.IsSelected }).ToList();
        // A separator, then the Downloaded only checkbox row.
        if (page.HasDownloadedOnly)
        {
            entries.Add(MenuEntry.Separator);
            entries.Add(new MenuEntry("Downloaded only", null, () => page.DownloadedOnly = !page.DownloadedOnly) { Checked = page.DownloadedOnly });
        }
        MenuHost.Show(chip ?? SortButton, entries, atPointer: false, width: 220);
    }

    /// <summary>Right-click (or Shift+F10 / the Menu key): the nearest row, card, cell or menu source decides the menu.</summary>
    /// <summary>The pointer of the last press (see the Holding handler).</summary>
    private IPointer? _pressing;

    /// <summary>Up from the first recent search: back to the search field (the sidebar's, or the Search page's with the rail).</summary>
    public void FocusSearchField(int? caret = null)
    {
        var field = Shell is { RailShown: true } ? PageSearchBox() : Search;
        if (field is null) return;
        field.Focus(NavigationMethod.Directional);
        if (caret is { } at) field.CaretIndex = Math.Min(at, field.Text?.Length ?? 0);
    }

    private void OnContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (e.Handled || Shell is not { } shell) return;
        for (var v = e.Source as Visual; v is not null; v = v.GetVisualParent())
        {
            if (v is not Control c || !IsMenuSource(c)) continue;
            if (shell.MenuFor(c.Tag ?? c.DataContext) is { } menu)
            {
                // Right-click opens at the pointer; the Menu key or Shift+F10 under the row. A row stays lit while open.
                var atPointer = e.TryGetPosition(c, out _);
                MenuHost.Show(c, menu, atPointer, underStart: !atPointer);
                e.Handled = true;
            }
            return;
        }
    }

    /// <summary>A plain press on one of several picked rows: the pick stays until the button is up, as it may be dragged (<see cref="FileDrag"/>).</summary>
    private bool _clearsPick;

    /// <summary>The press became a drag: the picked rows go along, and stay picked.</summary>
    internal void KeepPick() => _clearsPick = false;

    /// <summary>A left press on a track row: with Ctrl/⌘ or Shift it picks and the row doesn't press (no play); a plain one clears the pick.</summary>
    private void OnRowPressed(object? sender, PointerPressedEventArgs e)
    {
        _clearsPick = false; // any press: a drag took the release that would have done it
        if (Shell is not { } shell || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if ((e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is not { DataContext: TrackRowViewModel row } button
            || !button.Classes.Contains("tr")) return;
        _clearsPick = e.KeyModifiers == KeyModifiers.None && row.Picked && shell.PickedRows.Count > 1;
        if (_clearsPick) return;
        if (!shell.PickClick(row, button.FindAncestorOfType<ItemsControl>()?.ItemsSource, e.KeyModifiers)) return;
        button.Focus(NavigationMethod.Pointer);
        e.Handled = true;
    }

    private static bool IsMenuSource(Control c) =>
        c.Classes.Contains("menuSource") || c is Button && (c.Classes.Contains("tr") || c.Classes.Contains("card") || c.Classes.Contains("cell") || c.Classes.Contains("lr"));

    /// <summary>The Offline popover's Settings: the popover closes as Settings opens.</summary>
    private void OnOfflineSettings(object? sender, RoutedEventArgs e) => OfflinePill.Flyout?.Hide();

    /// <summary>Every ··· button (class "more") opens its menu under itself, right edges aligned.</summary>
    private void OnMoreClicked(object? sender, RoutedEventArgs e)
    {
        if (e.Source is not Button { Classes: var classes } button || !classes.Contains("more") || Shell is not { } shell) return;
        if (shell.MenuFor(button.Tag ?? button.DataContext) is { } menu)
        {
            // A row stays lit (and keeps its ···) while its menu is open.
            var row = button.FindAncestorOfType<Button>() is { } r && IsMenuSource(r) ? r : null;
            MenuHost.Show(button, menu, atPointer: false, owner: row);
        }
        e.Handled = true;
    }

    /// <summary>
    /// On a 1366×768 Windows screen the 1440×900 default was larger than the work area, so the caption buttons were off
    /// screen. Shrink to the work area of the screen the window opens on (never under the minimum), and centre it there.
    /// </summary>
    private void FitToScreen()
    {
        if ((Screens.ScreenFromWindow(this) ?? Screens.Primary) is not { } screen) return;
        var area = screen.WorkingArea;
        var scale = screen.Scaling;
        var width = Math.Max(MinWidth, Math.Min(Width, area.Width / scale));
        var height = Math.Max(MinHeight, Math.Min(Height, area.Height / scale));
        if (width == Width && height == Height) return;
        Width = width;
        Height = height;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Position = new PixelPoint(area.X + Math.Max(0, (area.Width - (int)Math.Round(width * scale)) / 2),
            area.Y + Math.Max(0, (area.Height - (int)Math.Round(height * scale)) / 2));
    }

    private void ConfigureChrome()
    {
        if (Chrome.Mac)
        {
            ExtendClientAreaToDecorationsHint = true;
            ExtendClientAreaChromeHints = ExtendClientAreaChromeHints.PreferSystemChrome;
            ExtendClientAreaTitleBarHeightHint = 52;
            TransparencyLevelHint = [WindowTransparencyLevel.AcrylicBlur, WindowTransparencyLevel.None];
            Services.MacApp.UseSidebarBlur(this);
            SidebarPanel.Margin = new Thickness(12, 52, 12, 16);
            RailPanel.Margin = new Thickness(8, 52, 8, 16);
        }
        else if (Chrome.Windows)
        {
            ExtendClientAreaToDecorationsHint = true;
            ExtendClientAreaChromeHints = ExtendClientAreaChromeHints.NoChrome;
            ExtendClientAreaTitleBarHeightHint = -1;
            TransparencyLevelHint = [WindowTransparencyLevel.Mica, WindowTransparencyLevel.None];
            SidebarPanel.Margin = new Thickness(12, 44, 12, 16);
            RailPanel.Margin = new Thickness(8, 44, 8, 16);
            // Windows makes a maximized window larger than the screen: this much of each edge is outside it
            this[!PaddingProperty] = this[!OffScreenMarginProperty];
            CaptionButtons.IsVisible = true;
            // Windows 11 opens its snap layouts over the button the system takes for the maximise button.
            Win32Properties.SetNonClientHitTestResult(MaximizeButton, Win32Properties.Win32HitTestValue.MaxButton);
            // Styles.axaml keeps the scroll bars out of the resize border and the taller top bar.
            Classes.Add("win");
            // The top bar moves below the 32px caption strip, its back/forward row centred at y=60
            // (with the Up next header). The strip above is part of the bar: page background, draggable.
            TopBar.Height = 92;
            TopBar.Padding = new Thickness(24, 28, 32, 0);
            PageColumn.Margin = new Thickness(0, 92, 0, 0);
        }
        else
        {
            SidebarPanel.Margin = new Thickness(12, 24, 12, 16);
            RailPanel.Margin = new Thickness(8, 24, 8, 16);
        }
        Background = Avalonia.Media.Brushes.Transparent;
        ActualThemeVariantChanged += (_, _) => UpdateSidebar();
        PropertyChanged += (_, e) =>
        {
            if (e.Property == ActualTransparencyLevelProperty) UpdateSidebar();
        };
        UpdateSidebar();
    }

    /// <summary>The sidebar's tint over the native blur, or the solid sidebar when there is no blur.</summary>
    private void UpdateSidebar()
    {
        var level = ActualTransparencyLevel;
        var key = level == WindowTransparencyLevel.AcrylicBlur ? "SidebarMac"
            : level == WindowTransparencyLevel.Mica ? "SidebarWindows"
            : "SidebarSolid";
        Sidebar[!Border.BackgroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension(key);
        Rail[!Border.BackgroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension(key);
        // No blur: the window itself must be opaque.
        if (key == "SidebarSolid") this[!BackgroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("Ground");
    }

    private bool _solidTopBar;

    /// <summary>A bar the page keeps under the top bar (the artist page's small bar): the top bar turns solid above it,
    /// so no track shows through between the two.</summary>
    internal void SolidTopBar(bool solid)
    {
        if (_solidTopBar == solid) return;
        _solidTopBar = solid;
        UpdateTopBar();
    }

    private bool _placing;
    private int _placeGen;

    /// <summary>A new page starts at the top. A page that keeps its place (Albums, Search, the artist page) goes back
    /// to where it was before the first frame paints.</summary>
    private void ShowPlace(PageViewModel? page)
    {
        var y = page is { KeepsPlace: true } ? page.ScrollY : 0;
        var gen = ++_placeGen;
        _placing = true;
        if (y <= 0) { Scroller.Offset = default; _placing = false; return; }
        Dispatcher.UIThread.Post(() =>
        {
            if (gen != _placeGen) return;
            try
            {
                if (Shell?.CurrentPage == page)
                {
                    Scroller.UpdateLayout();
                    Scroller.Offset = new Vector(0, y);
                }
            }
            finally
            {
                if (gen == _placeGen) _placing = false;
            }
        }, DispatcherPriority.BeforeRender);
    }

    /// <summary>The top bar is transparent at rest and frosted with a hairline once content scrolls under it.</summary>
    private void UpdateTopBar()
    {
        var scrolled = Scroller.Offset.Y > 2;
        if (_solidTopBar) TopBar[!Border.BackgroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("Ground");
        else if (scrolled) TopBar[!Border.BackgroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("Glass");
        else TopBar.Background = Avalonia.Media.Brushes.Transparent;
        TopBar.BorderThickness = new Thickness(0, 0, 0, scrolled ? 1 : 0);
    }

    private object? _lastModal;
    private Control? _quickReturn;

    /// <summary>
    /// Quick search remembers what had focus when it opens, and gives it back when it closes (when that is still
    /// in the window).
    /// </summary>
    private void QuickSearchFocus(object? modal)
    {
        var last = _lastModal;
        _lastModal = modal;
        if (modal is QuickSearchViewModel && last is not QuickSearchViewModel)
            _quickReturn = FocusManager?.GetFocusedElement() as Control;
        else if (last is QuickSearchViewModel && modal is not QuickSearchViewModel)
        {
            var back = _quickReturn;
            _quickReturn = null;
            if (back is null) return;
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (back.IsAttachedToVisualTree() && back.IsEffectivelyVisible && back.Focusable) back.Focus();
            }, Avalonia.Threading.DispatcherPriority.Loaded);
        }
    }

    /// <summary>The player bar's "Open mini player": hides this window and shows the 320×460 mini player.</summary>
    public void OpenMiniPlayer()
    {
        if (DataContext is not ShellViewModel shell || shell.Player.Current is null) return;
        if (_mini is null)
        {
            _mini = new MiniPlayerWindow(this) { DataContext = shell.NowPlaying };
            _mini.Activated += (_, _) => Services.MacApp.RememberMenuBar();
            _mini.Deactivated += (_, _) => KeepMenuBar();
            if (NativeMenu.GetMenu(this) is { } bar) NativeMenu.SetMenu(_mini, bar);
        }
        _mini.Show();
        Hide();
    }

    /// <summary>The mini player's expand circle: back to the full window.</summary>
    public void CloseMiniPlayer()
    {
        _mini?.Hide();
        Show();
        Activate();
    }

    public bool ShowsMiniPlayer => _mini is { IsVisible: true };

    // MARK: The menu bar's window commands (MacMenu)

    public void ToggleMiniPlayer()
    {
        if (ShowsMiniPlayer) CloseMiniPlayer();
        else OpenMiniPlayer();
    }

    /// <summary>The full window, from closed, minimised or the mini player.</summary>
    public void ShowAgain()
    {
        if (ShowsMiniPlayer)
        {
            CloseMiniPlayer();
            return;
        }
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        Activate();
    }

    /// <summary>⌘W: as the red button of the window that shows.</summary>
    public void CloseShown()
    {
        if (ShowsMiniPlayer) CloseMiniPlayer();
        else CloseToDock();
    }

    public void MinimizeShown()
    {
        Window shown = ShowsMiniPlayer ? _mini! : this;
        shown.WindowState = WindowState.Minimized;
    }

    /// <summary>⌘F: the search field, with its text selected so typing replaces it.</summary>
    public void Find()
    {
        if (Shell is not { } shell) return;
        if (shell.RailShown) shell.OpenSearch();
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            FocusSearchField();
            (FocusManager?.GetFocusedElement() as TextBox)?.SelectAll();
        }, Avalonia.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>
    /// Play/Pause in the menu bar. From its Space shortcut only the key's release reaches the window, and a focused
    /// button would click on it.
    /// </summary>
    public void PlayPauseFromMenu()
    {
        _spaceTaken = true;
        Shell?.Player.Toggle();
    }

    // MARK: Closing on macOS

    private bool _closeAfterFullScreen;

    /// <summary>
    /// macOS: closing the window keeps Coral and its music running. The Dock icon or Window › Coral brings the window
    /// back, and Quit Coral, an update's restart or a shutdown really closes it.
    /// </summary>
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        // A CD that stops halfway is lost
        if (DataContext is ShellViewModel { Modal: BurnCd { Stays: true } } && e.CloseReason != WindowCloseReason.OSShutdown)
        {
            e.Cancel = true;
            return;
        }
        if (e.Cancel) return;
        if (Chrome.Mac && e is { IsProgrammatic: false, CloseReason: WindowCloseReason.WindowClosing })
        {
            e.Cancel = true;
            CloseToDock();
            return;
        }
        // Caught here: the error net keeps the app running, and then no window could be closed.
        Services.Guard.Attempt(SavePlace, "saving the window's place");
    }

    private void CloseToDock()
    {
        if (WindowState == WindowState.FullScreen)
        {
            // Hidden in full screen, macOS keeps its empty space on the screen: leave it first.
            _closeAfterFullScreen = true;
            Services.MacApp.ToggleFullScreen(this);
            return;
        }
        HideWindow();
    }

    private void HideWindow()
    {
        SavePlace();
        Hide();
        KeepMenuBar();
    }

    /// <summary>After Avalonia has taken the window's menus out of the bar, which it does as the window lets go.</summary>
    private static void KeepMenuBar() => Avalonia.Threading.Dispatcher.UIThread.Post(Services.MacApp.KeepMenuBar);

    // MARK: Zoom

    private void OnZoom(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Zoom.Value)) ApplyZoom();
    }

    /// <summary>
    /// The layout never goes under 768×640: the window's minimum is that times the zoom, and a smaller window grows,
    /// staying on its screen. macOS keeps 52 real pixels of room for the traffic lights.
    /// </summary>
    private void ApplyZoom()
    {
        var z = Zoom.Shared.Value;
        MinWidth = ShellViewModel.SmallestLayout.Width * z;
        MinHeight = ShellViewModel.SmallestLayout.Height * z;
        if (Chrome.Mac)
        {
            SidebarPanel.Margin = new Thickness(12, 52 / z, 12, 16);
            RailPanel.Margin = new Thickness(8, 52 / z, 8, 16);
        }
        UpdateLayoutMode();
        if (!IsVisible || WindowState != WindowState.Normal) return;
        var width = Math.Max(ClientSize.Width, MinWidth);
        var height = Math.Max(ClientSize.Height, MinHeight);
        if (width == ClientSize.Width && height == ClientSize.Height) return;
        // The native window takes the new size later, during layout: the new frame is the new size plus the old margins.
        var margins = FrameSize is { } old ? old - ClientSize : default;
        _growTo = new Size(width, height);
        Width = width;
        Height = height;
        KeepOnScreen(new Size(width + margins.Width, height + margins.Height));
    }

    /// <summary>
    /// The size a zoom is growing the window to: once the native window has it, its real frame is checked again
    /// (ApplyZoom). Cleared then, or when the place settles.
    /// </summary>
    private Size? _growTo;

    /// <summary>Moves the window so a frame of <paramref name="frame"/> (the app's units) is inside its screen's work area.</summary>
    private void KeepOnScreen(Size frame)
    {
        if ((Screens.ScreenFromWindow(this) ?? Screens.Primary) is not { } screen) return;
        var area = screen.WorkingArea;
        var pixels = PixelSize.FromSize(frame, screen.Scaling);
        Position = new PixelPoint(Math.Max(area.X, Math.Min(Position.X, area.Right - pixels.Width)),
            Math.Max(area.Y, Math.Min(Position.Y, area.Bottom - pixels.Height)));
    }

    /// <summary>
    /// The largest zoom whose 768×640 layout fits the work area (without the taskbar, Dock or menu bar) of the screen
    /// the window is on, less the window's own frame. A maximised or full screen window keeps its size: the zoom has to
    /// fit in it.
    /// </summary>
    private void UpdateMaxZoom()
    {
        if (Shell is not { } shell) return;
        if (IsVisible && WindowState is WindowState.Maximized or WindowState.FullScreen && ClientSize.Width > 0)
        {
            shell.MaxZoom = ShellViewModel.LargestZoom(ClientSize);
            return;
        }
        if ((Screens.ScreenFromWindow(this) ?? Screens.Primary) is not { } screen) return;
        var area = screen.WorkingArea.ToRect(screen.Scaling).Size;
        var frame = FrameSize is { } f && IsVisible ? f - ClientSize : default;
        shell.MaxZoom = ShellViewModel.LargestZoom(new Size(Math.Max(0, area.Width - frame.Width), Math.Max(0, area.Height - frame.Height)));
    }

    // MARK: Size and position

    /// <summary>Reads the place once a move, a resize or a zoom has settled: during one, the size and the state don't match.</summary>
    private readonly Avalonia.Threading.DispatcherTimer _placeSettled = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private Services.WindowPlace? _place;

    private void PlaceChanged()
    {
        if (!IsVisible) return;
        _placeSettled.Stop();
        _placeSettled.Start();
    }

    private void NotePlace()
    {
        _placeSettled.Stop();
        _growTo = null;
        if (!IsVisible || ClientSize.Width <= 0) return;
        switch (WindowState)
        {
            case WindowState.Normal when !FillsScreen():
                _place = new Services.WindowPlace(Position.X, Position.Y, ClientSize.Width, ClientSize.Height);
                break;
            // The size to go back to stays the last normal one.
            case WindowState.Maximized when _place is not null:
                _place = _place with { Maximized = true };
                break;
        }
    }

    /// <summary>macOS, entering or leaving full screen: the window has the screen's size before its state says so.</summary>
    private bool FillsScreen() => Chrome.Mac && Screens.ScreenFromWindow(this) is { } screen && ClientSize.Height * screen.Scaling >= screen.Bounds.Height;

    private void SavePlace()
    {
        if (_placeSettled.IsEnabled) NotePlace();
        if (Shell is not { } shell || _place is not { } place || place == shell.Prefs.Window) return;
        shell.SavePrefs(shell.Prefs with { Window = place });
    }

    private void OpenWhereItWas(Services.WindowPlace? saved)
    {
        if (saved is not { Width: > 0, Height: > 0 } || IsVisible) return;
        var screens = Screens.All.OrderByDescending(s => s.IsPrimary).Select(s => new Services.WindowPlace.Screen(s.WorkingArea, s.Scaling)).ToList();
        _place = saved.Fit(screens, new Size(MinWidth, MinHeight));
        WindowStartupLocation = WindowStartupLocation.Manual;
        Width = _place.Width;
        Height = _place.Height;
        Position = new PixelPoint(_place.X, _place.Y);
        if (_place.Maximized) WindowState = WindowState.Maximized;
    }

    protected override void OnClosed(EventArgs e)
    {
        Zoom.Shared.PropertyChanged -= OnZoom;
        // A main window opened after this one (tests) starts from its own shell's zoom; anything before it sees 100 %.
        Zoom.Shared.Set(1);
        _placeSettled.Stop();
        _mini?.Close();
        base.OnClosed(e);
    }
}
