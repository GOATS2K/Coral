using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Coral.Configuration;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

/// <summary>
/// The Mac's menu bar. macOS gives a menu's shortcut to the menu before the window sees the key, so the ones a text
/// field also uses (⌘ with an arrow, Space) leave their items while the user types.
/// </summary>
internal sealed class MacMenu
{
    /// <summary>How far ⌘↑ and ⌘↓ move the volume (0 to 100).</summary>
    private const double VolumeStep = 10;

    /// <summary>What an item depends on, read again each time a menu opens or something changes.</summary>
    /// <param name="Keyed">False takes the shortcut off the item for now.</param>
    private sealed record Entry(NativeMenuItem Item, KeyGesture? Key, Func<bool> Can, Func<bool>? Keyed, Action<NativeMenuItem>? Update);

    private readonly List<Entry> _entries = [];
    private readonly MainWindow _main;
    private readonly ShellViewModel _shell;
    private NativeMenu _playOn = null!;
    private IReadOnlyList<DeviceRow> _devices = [];

    private Player Player => _shell.Player;

    /// <summary>The bar's menus after Coral: File, Edit, View, Controls, Window.</summary>
    public NativeMenu Bar { get; } = [];

    /// <summary>
    /// The Coral menu, set before Avalonia starts its menus. Avalonia adds Services, Hide, Hide Others, Show All and
    /// Quit after these (AvaloniaNativeMenuExporter.PopulateStandardOSXMenuItems).
    /// </summary>
    public static NativeMenu AppMenu() =>
    [
        new NativeMenuItem("About Coral"),
        new NativeMenuItem("Check for Updates…"),
        new NativeMenuItemSeparator(),
        new NativeMenuItem("Settings…") { Gesture = new KeyGesture(Key.OemComma, KeyModifiers.Meta) },
    ];

    public MacMenu(MainWindow main, ShellViewModel shell, NativeMenu app)
    {
        _main = main;
        _shell = shell;
        FillAppMenu(app);
        AddFile();
        AddEdit();
        AddView();
        AddControls();
        AddWindow();
        foreach (var menu in Bar.Items.OfType<NativeMenuItem>().Select(i => i.Menu!).Append(app)) menu.NeedsUpdate += (_, _) => Refresh();
        shell.PropertyChanged += (_, _) => Refresh();
        shell.PlayOn.PropertyChanged += (_, _) => Refresh();
        shell.Player.PropertyChanged += OnPlayer;
        shell.Player.QueueChanged += (_, _) => Refresh();
        main.PropertyChanged += (_, e) =>
        {
            if (e.Property == Window.WindowStateProperty || e.Property == Visual.IsVisibleProperty) Refresh();
        };
        // Focus going into or out of a text field, also in a menu or popover (another root: its events don't reach the window).
        var got = InputElement.GotFocusEvent.AddClassHandler<InputElement>(OnFocus, handledEventsToo: true);
        var lost = InputElement.LostFocusEvent.AddClassHandler<InputElement>(OnFocus, handledEventsToo: true);
        main.Closed += (_, _) =>
        {
            got.Dispose();
            lost.Dispose();
        };
        NativeMenu.SetMenu(main, Bar);
        Refresh();
    }

    private void OnFocus(InputElement sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(sender, e.Source)) RefreshKeys();
    }

    private void OnPlayer(object? sender, PropertyChangedEventArgs e)
    {
        // Not the position, several times a second.
        if (e.PropertyName is nameof(Player.Index) or nameof(Player.Paused) or nameof(Player.Shuffle) or nameof(Player.Repeat)) Refresh();
    }

    public void Refresh()
    {
        RefreshDevices();
        foreach (var e in _entries)
        {
            e.Item.IsEnabled = e.Can();
            e.Update?.Invoke(e.Item);
        }
        RefreshKeys();
    }

    private void RefreshKeys()
    {
        foreach (var e in _entries.Where(e => e.Keyed is not null)) e.Item.Gesture = e.Keyed!() ? e.Key : null;
    }

    // MARK: What works now

    private object? Focused => _main.FocusManager?.GetFocusedElement();

    /// <summary>Typing in the main window: the arrows with ⌘ and Space belong to the text.</summary>
    private bool Typing => _main.IsVisible && Focused is TextBox;

    /// <summary>
    /// Space plays and pauses where <see cref="ShellViewModel.HandleKey"/> does it. In a dialog, a menu and the mini player
    /// it presses the focused button.
    /// </summary>
    private bool SpacePlays => Player.Current is not null && !Typing && _shell.Modal is null && !_main.ShowsMiniPlayer
        && !(_main.IsVisible && Focused is Visual v && v.FindAncestorOfType<OverlayPopupHost>(includeSelf: true) is not null);

    private bool AnyWindow => _main.IsVisible || _main.ShowsMiniPlayer;
    private bool Playing => Player.Current is not null;

    /// <summary>The library is open, with no dialog over it.</summary>
    private bool InLibrary => _shell is { IsSignedIn: true, IsSettingUp: false, ShowsWelcome: false, Modal: null };

    // MARK: Menus

    private NativeMenu AddMenu(string title)
    {
        var menu = new NativeMenu();
        Bar.Add(new NativeMenuItem(title) { Menu = menu });
        return menu;
    }

    private void Add(NativeMenu menu, string title, Func<bool> can, Action run, Key key = Key.None, KeyModifiers modifiers = KeyModifiers.Meta,
        Func<bool>? keyed = null, Action<NativeMenuItem>? update = null)
    {
        var item = new NativeMenuItem(title);
        menu.Add(item);
        Wire(item, can, run, key == Key.None ? null : new KeyGesture(key, modifiers), keyed, update);
    }

    private void Wire(NativeMenuItem item, Func<bool> can, Action run, KeyGesture? key, Func<bool>? keyed = null, Action<NativeMenuItem>? update = null)
    {
        item.Gesture = key;
        // Asked again: the state may have changed since the menu last looked.
        item.Click += (_, _) =>
        {
            if (can()) run();
        };
        _entries.Add(new Entry(item, key, can, keyed, update));
    }

    /// <summary>Does it in the main window, which comes back first if it is closed, minimised or the mini player.</summary>
    private Action InWindow(Action run) => () =>
    {
        _main.ShowAgain();
        run();
    };

    private void FillAppMenu(NativeMenu app)
    {
        // A separator is a NativeMenuItem too.
        var items = app.Items.OfType<NativeMenuItem>().Where(i => i is not NativeMenuItemSeparator).ToList();
        Wire(items[0], () => true, () => MacApp.ShowAbout(BuildInfo.Of(typeof(MacMenu).Assembly).Version), null);
        Wire(items[1], () => InLibrary && _shell.Updates.State != UpdateState.Off, InWindow(CheckForUpdates), null);
        Wire(items[2], () => InLibrary, InWindow(() => _shell.GoSettingsCommand.Execute(null)), items[2].Gesture);
        // Avalonia's own items: "Quit" without the app's name, and Hide Others on ⌥⌘Q.
        foreach (var item in items.Skip(3))
        {
            if (item.Header == "Quit") item.Header = "Quit Coral";
            if (item.Header == "Hide Others") item.Gesture = new KeyGesture(Key.H, KeyModifiers.Meta | KeyModifiers.Alt);
        }
    }

    /// <summary>Settings › Updates shows the answer. It asks only when nothing is found or on its way yet.</summary>
    private void CheckForUpdates()
    {
        _shell.GoSettingsCommand.Execute(null);
        if (_shell.Updates.State is UpdateState.Idle or UpdateState.UpToDate or UpdateState.CheckFailed) _shell.Updates.PillCommand.Execute(null);
    }

    private void AddFile()
    {
        var file = AddMenu("File");
        Add(file, "New Playlist", () => InLibrary && !_shell.Offline, InWindow(() => _shell.NewPlaylistCommand.Execute(null)), Key.N);
        Add(file, "Add Music Folder…", () => InLibrary && _shell is { IsAdmin: true, Offline: false }, InWindow(AddMusicFolder));
        Add(file, "Downloads", () => InLibrary, InWindow(() => _shell.GoDownloadsCommand.Execute(null)), update: i => i.IsVisible = _shell.HasDownloads);
        file.Add(new NativeMenuItemSeparator());
        Add(file, "Close Window", () => AnyWindow, _main.CloseShown, Key.W);
    }

    /// <summary>As Home's "Add a music folder".</summary>
    private void AddMusicFolder()
    {
        if (_shell.UsesThisComputer && _shell.PickFolder is not null) _shell.PickAndAddFolder().Forget();
        else _shell.Navigate(new MusicFoldersPageViewModel(_shell));
    }

    private void AddEdit()
    {
        var edit = AddMenu("Edit");
        AddText(edit, "Undo", Key.Z, KeyModifiers.Meta, t => t.CanUndo, t => t.Undo());
        AddText(edit, "Redo", Key.Z, KeyModifiers.Meta | KeyModifiers.Shift, t => t.CanRedo, t => t.Redo());
        edit.Add(new NativeMenuItemSeparator());
        AddText(edit, "Cut", Key.X, KeyModifiers.Meta, t => t.CanCut, t => t.Cut());
        // Also the versions in Settings, which can be selected.
        Add(edit, "Copy", () => _main.IsVisible && Focused is TextBox { CanCopy: true } or SelectableTextBlock { CanCopy: true }, () =>
        {
            if (Focused is TextBox box) box.Copy();
            else (Focused as SelectableTextBlock)?.Copy();
        }, Key.C);
        AddText(edit, "Paste", Key.V, KeyModifiers.Meta, t => t.CanPaste, t => t.Paste());
        AddText(edit, "Select All", Key.A, KeyModifiers.Meta, _ => true, t => t.SelectAll());
        edit.Add(new NativeMenuItemSeparator());
        Add(edit, "Find", () => InLibrary, InWindow(_main.Find), Key.F);
        Add(edit, "Quick Search", () => InLibrary || _shell.Modal is QuickSearchViewModel, InWindow(() => _shell.ToggleQuickSearch(MenuHost.IsOpen)), Key.K);
    }

    /// <summary>The menu takes these keys before the text field, so the item does the field's work.</summary>
    private void AddText(NativeMenu menu, string title, Key key, KeyModifiers modifiers, Func<TextBox, bool> can, Action<TextBox> run) =>
        Add(menu, title, () => _main.IsVisible && Focused is TextBox t && can(t), () => run((TextBox)Focused!), key, modifiers);

    private void AddView()
    {
        var view = AddMenu("View");
        Add(view, "Home", () => InLibrary, InWindow(() => _shell.GoHomeCommand.Execute(null)), Key.D1);
        Add(view, "Artists", () => InLibrary, InWindow(() => _shell.GoArtistsCommand.Execute(null)), Key.D2);
        Add(view, "Albums", () => InLibrary, InWindow(() => _shell.GoAlbumsCommand.Execute(null)), Key.D3);
        Add(view, "Playlists", () => InLibrary, InWindow(() => _shell.GoPlaylistsCommand.Execute(null)), Key.D4);
        view.Add(new NativeMenuItemSeparator());
        Add(view, "Up Next", () => InLibrary && Playing, InWindow(() => _shell.ToggleNowPlayingCommand.Execute(null)), Key.U,
            KeyModifiers.Meta | KeyModifiers.Alt, update: i => Check(i, _shell.NowPlayingOpen));
        view.Add(new NativeMenuItemSeparator());
        // Zoom, as Safari has it. ⌘= without Shift reaches the window, which zooms in too (ShellViewModel.ZoomKey).
        // ⌘0 is Actual Size while the main window shows, and Window › Coral (bring it back) while it doesn't.
        // Only with the main window shown: its toast says the new step (the mini player has none).
        Add(view, "Actual Size", () => _main.IsVisible, _shell.ResetZoom, Key.D0, keyed: () => _main.IsVisible);
        Add(view, "Zoom In", () => _main.IsVisible, _shell.ZoomIn, Key.OemPlus);
        Add(view, "Zoom Out", () => _main.IsVisible, _shell.ZoomOut, Key.OemMinus);
        view.Add(new NativeMenuItemSeparator());
        Add(view, "Enter Full Screen", () => _main.IsVisible, () => MacApp.ToggleFullScreen(_main), Key.F, KeyModifiers.Meta | KeyModifiers.Control,
            update: i => i.Header = _main.WindowState == WindowState.FullScreen ? "Exit Full Screen" : "Enter Full Screen");
    }

    private void AddControls()
    {
        var controls = AddMenu("Controls");
        Add(controls, "Play", () => Playing, _main.PlayPauseFromMenu, Key.Space, KeyModifiers.None, () => SpacePlays,
            i => i.Header = Playing && !Player.Paused ? "Pause" : "Play");
        Add(controls, "Next", () => Playing, Player.Next, Key.Right, keyed: () => !Typing);
        Add(controls, "Previous", () => Playing, Player.Previous, Key.Left, keyed: () => !Typing);
        Add(controls, "Go to Current Track", () => InLibrary && Playing, InWindow(() => _shell.NowPlaying.OpenAlbumCommand.Execute(null)), Key.L);
        controls.Add(new NativeMenuItemSeparator());
        Add(controls, "Increase Volume", () => HasVolume && Player.Volume < 100, () => Player.Volume = Math.Min(100, Player.Volume + VolumeStep), Key.Up,
            keyed: () => !Typing);
        Add(controls, "Decrease Volume", () => HasVolume && Player.Volume > 0, () => Player.Volume = Math.Max(0, Player.Volume - VolumeStep), Key.Down,
            keyed: () => !Typing);
        controls.Add(new NativeMenuItemSeparator());
        Add(controls, "Shuffle", () => Playing, () => Player.Shuffle = !Player.Shuffle, update: i => Check(i, Player.Shuffle));
        var repeat = new NativeMenu();
        controls.Add(new NativeMenuItem("Repeat") { Menu = repeat });
        foreach (var mode in Enum.GetValues<RepeatMode>())
            Add(repeat, mode.ToString(), () => Playing, () => Player.Repeat = mode, update: i => Check(i, Player.Repeat == mode));
        _playOn = [];
        var playOn = new NativeMenuItem("Play On") { Menu = _playOn };
        controls.Add(playOn);
        // The library on this computer has no other devices.
        _entries.Add(new Entry(playOn, null, () => true, null, i => i.IsVisible = !_shell.OnThisComputer));
    }

    private bool HasVolume => _shell.IsSignedIn && _shell.PlayOn.ShowsVolume;

    /// <summary>Play on's devices, made again only when they changed.</summary>
    private void RefreshDevices()
    {
        var rows = _shell.PlayOn.Rows;
        if (!rows.SequenceEqual(_devices)) MakeDevices(rows);
        foreach (var item in _playOn.Items.OfType<NativeMenuItem>().Zip(rows)) item.First.IsEnabled = item.Second.IsEnabled && !_shell.Offline;
    }

    private void MakeDevices(IReadOnlyList<DeviceRow> rows)
    {
        _devices = rows;
        _playOn.Items.Clear();
        foreach (var row in rows)
        {
            var item = new NativeMenuItem(row.Name);
            Check(item, row.IsActive);
            item.Click += (_, _) => _shell.PlayOn.PlayOn(row.Id).Forget();
            _playOn.Add(item);
        }
    }

    private void AddWindow()
    {
        var window = AddMenu("Window");
        Add(window, "Minimize", () => AnyWindow, _main.MinimizeShown, Key.M);
        Add(window, "Zoom", () => _main.IsVisible && _main.WindowState != WindowState.FullScreen, () => WindowDrag.Zoom(_main));
        window.Add(new NativeMenuItemSeparator());
        Add(window, "Mini Player", () => Playing, _main.ToggleMiniPlayer, Key.M, KeyModifiers.Meta | KeyModifiers.Shift,
            update: i => Check(i, _main.ShowsMiniPlayer));
        Add(window, "Coral", () => true, _main.ShowAgain, Key.D0, keyed: () => !_main.IsVisible);
        window.Add(new NativeMenuItemSeparator());
        Add(window, "Bring All to Front", () => AnyWindow, MacApp.BringAllToFront);
    }

    private static void Check(NativeMenuItem item, bool on)
    {
        item.ToggleType = NativeMenuItemToggleType.CheckBox;
        item.IsChecked = on;
    }
}
