using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Playback;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;

namespace Coral.Desktop.Tests;

/// <summary>macOS: closing the window keeps Coral playing, and the menu bar has Coral's commands.</summary>
[Collection(nameof(Snapshots))]
public class MacWindowTests : IDisposable
{
    public MacWindowTests() => Chrome.ForceMac = true;

    public void Dispose()
    {
        Chrome.ForceMac = false;
        Chrome.ForceWindows = false;
    }

    /// <summary>
    /// What the red button does: the system asks Window.HandleClosing, which Avalonia keeps to itself. True: the window
    /// refused to close.
    /// </summary>
    private static bool Closing(Window window, WindowCloseReason reason = WindowCloseReason.WindowClosing)
    {
        var ask = typeof(Window).GetMethod("HandleClosing", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var refused = (bool)ask.Invoke(window, [reason])!;
        Dispatcher.UIThread.RunJobs();
        return refused;
    }

    private sealed record Setup(ViewShell Ui, MainWindow Window, MacMenu Menu, NativeMenu App)
    {
        public Player Player => Ui.Shell.Player;

        public NativeMenuItem Item(string menu, string title) =>
            Menu.Bar.Items.OfType<NativeMenuItem>().Single(m => m.Header == menu).Menu!.Items.OfType<NativeMenuItem>().Single(i => i.Header == title);

        public void Click(string menu, string title)
        {
            ((INativeMenuItemExporterEventsImplBridge)Item(menu, title)).RaiseClicked();
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static async Task<Setup> Open(bool play = true, bool admin = false)
    {
        var ui = await ViewShell.Create(Make.Api(admin));
        ui.Shell.GoHomeCommand.Execute(null);
        var window = ui.Window();
        var app = MacMenu.AppMenu();
        // As Avalonia adds them.
        app.Add(new NativeMenuItem("Hide Others") { Gesture = new KeyGesture(Key.Q, KeyModifiers.Meta | KeyModifiers.Alt) });
        app.Add(new NativeMenuItem("Quit") { Gesture = new KeyGesture(Key.Q, KeyModifiers.Meta) });
        if (play) ui.Shell.Play([Make.Track("One"), Make.Track("Two")], 0, null);
        var menu = new MacMenu(window, ui.Shell, app);
        Dispatcher.UIThread.RunJobs();
        return new Setup(ui, window, menu, app);
    }

    [AvaloniaFact]
    public async Task TheRedButtonHidesTheWindowAndKeepsPlaying()
    {
        var s = await Open();
        try
        {
            Assert.True(Closing(s.Window));
            Assert.False(s.Window.IsVisible);
            Assert.NotNull(s.Player.Current);
            Assert.True(s.Item("Window", "Coral").IsEnabled);
            Assert.False(s.Item("File", "Close Window").IsEnabled);
            s.Click("Window", "Coral");
            Assert.True(s.Window.IsVisible);
            s.Click("File", "Close Window");
            Assert.False(s.Window.IsVisible);
        }
        finally
        {
            s.Window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(WindowCloseReason.ApplicationShutdown)]
    [InlineData(WindowCloseReason.OSShutdown)]
    public async Task QuitAndShutdownReallyClose(WindowCloseReason reason)
    {
        var s = await Open();
        s.Click("Window", "Mini Player");
        Assert.True(s.Window.ShowsMiniPlayer);
        var mini = new MiniPlayerWindow(s.Window) { DataContext = s.Ui.Shell.NowPlaying };
        mini.Show();
        Assert.False(Closing(mini, reason));
        Assert.False(Closing(s.Window, reason));
    }

    [AvaloniaFact]
    public async Task OnWindowsTheRedButtonCloses()
    {
        Chrome.ForceMac = false;
        Chrome.ForceWindows = true;
        var ui = await ViewShell.Create();
        var window = ui.Window();
        var closed = false;
        window.Closed += (_, _) => closed = true;
        Assert.False(Closing(window));
        Assert.True(closed);
    }

    [AvaloniaFact]
    public async Task ClosingInFullScreenLeavesItFirst()
    {
        var s = await Open();
        try
        {
            s.Click("View", "Enter Full Screen");
            Assert.Equal(WindowState.FullScreen, s.Window.WindowState);
            Assert.True(s.Item("View", "Exit Full Screen").IsEnabled);
            Assert.True(Closing(s.Window));
            Assert.Equal(WindowState.Normal, s.Window.WindowState);
            Assert.False(s.Window.IsVisible);
        }
        finally
        {
            s.Window.Close();
        }
    }

    [AvaloniaFact]
    public async Task TheAppMenuNamesCoral()
    {
        var s = await Open();
        try
        {
            var items = s.App.Items.OfType<NativeMenuItem>().Where(i => i is not NativeMenuItemSeparator).ToList();
            Assert.Equal(["About Coral", "Check for Updates…", "Settings…", "Hide Others", "Quit Coral"], items.Select(i => i.Header));
            Assert.Equal(new KeyGesture(Key.H, KeyModifiers.Meta | KeyModifiers.Alt), items[3].Gesture);
            ((INativeMenuItemExporterEventsImplBridge)items[2]).RaiseClicked();
            Assert.IsType<SettingsPageViewModel>(s.Ui.Shell.CurrentPage);
        }
        finally
        {
            s.Window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ItemsThatCantWorkAreGrey()
    {
        var s = await Open(play: false, admin: true);
        try
        {
            string[] player = ["Play", "Next", "Previous", "Go to Current Track", "Shuffle"];
            foreach (var title in player) Assert.False(s.Item("Controls", title).IsEnabled, title);
            Assert.False(s.Item("Window", "Mini Player").IsEnabled);
            Assert.True(s.Item("File", "New Playlist").IsEnabled);
            Assert.True(s.Item("File", "Add Music Folder…").IsEnabled);

            s.Ui.Shell.Offline = true;
            Assert.False(s.Item("File", "New Playlist").IsEnabled);
            Assert.False(s.Item("File", "Add Music Folder…").IsEnabled);
            Assert.True(s.Item("View", "Albums").IsEnabled);
            s.Ui.Shell.Offline = false;

            // A dialog is over the library.
            s.Click("File", "New Playlist");
            Assert.False(s.Item("View", "Albums").IsEnabled);
            s.Ui.Shell.Modal = null;

            s.Ui.Shell.SignOut();
            foreach (var title in new[] { "Home", "Artists", "Albums", "Playlists", "Up Next" }) Assert.False(s.Item("View", title).IsEnabled, title);
            Assert.False(s.Item("Edit", "Find").IsEnabled, "Find");
            Assert.False(s.App.Items.OfType<NativeMenuItem>().Single(i => i.Header == "Settings…").IsEnabled);
            Assert.True(s.App.Items.OfType<NativeMenuItem>().Single(i => i.Header == "About Coral").IsEnabled);
        }
        finally
        {
            s.Window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ATextFieldKeepsItsKeys()
    {
        var s = await Open();
        try
        {
            string[] shared = ["Next", "Previous", "Increase Volume", "Decrease Volume", "Pause"];
            string PlayPause() => s.Player.Paused ? "Play" : "Pause";
            NativeMenuItem Shared(string title) => s.Item("Controls", title == "Pause" ? PlayPause() : title);
            foreach (var title in shared) Assert.True(Shared(title).Gesture is not null, title);

            s.Click("Edit", "Find");
            var field = Assert.IsType<TextBox>(s.Window.FocusManager!.GetFocusedElement());
            foreach (var title in shared) Assert.True(Shared(title).Gesture is null, title);
            Assert.NotNull(s.Item("Edit", "Quick Search").Gesture);

            // The Edit menu does the field's work, as it takes these keys first.
            field.Text = "calibre";
            s.Click("Edit", "Select All");
            Assert.Equal("calibre", field.SelectedText);
            Assert.True(field.CanCopy);

            s.Window.FocusManager!.ClearFocus();
            Dispatcher.UIThread.RunJobs();
            foreach (var title in shared) Assert.True(Shared(title).Gesture is not null, title);
        }
        finally
        {
            s.Window.Close();
        }
    }

    [AvaloniaFact]
    public async Task SpaceFromTheMenuDoesntAlsoClickTheFocusedButton()
    {
        var s = await Open();
        try
        {
            var home = s.Window.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && b.Focusable);
            var clicks = 0;
            home.Click += (_, _) => clicks++;
            home.Focus();
            s.Click("Controls", s.Player.Paused ? "Play" : "Pause");
            s.Window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
            Assert.Equal(0, clicks);
            // Space belongs to a dialog's button, and to a menu.
            s.Ui.Shell.Modal = new object();
            Assert.Null(s.Item("Controls", s.Player.Paused ? "Play" : "Pause").Gesture);
        }
        finally
        {
            s.Ui.Shell.Modal = null;
            s.Window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ControlsDriveThePlayer()
    {
        var s = await Open();
        try
        {
            s.Click("Controls", "Next");
            Assert.Equal("Two", s.Player.Current!.Track.Title);
            s.Click("Controls", "Previous");
            Assert.Equal("One", s.Player.Current!.Track.Title);
            s.Player.Volume = 95;
            s.Click("Controls", "Increase Volume");
            Assert.Equal(100, s.Player.Volume);
            s.Click("Controls", "Decrease Volume");
            Assert.Equal(90, s.Player.Volume);
            s.Click("Controls", "Shuffle");
            Assert.True(s.Player.Shuffle);
            Assert.True(s.Item("Controls", "Shuffle").IsChecked);
            var repeat = s.Item("Controls", "Repeat").Menu!.Items.OfType<NativeMenuItem>().ToList();
            ((INativeMenuItemExporterEventsImplBridge)repeat[2]).RaiseClicked();
            Assert.Equal(RepeatMode.One, s.Player.Repeat);
            Assert.Equal([false, false, true], repeat.Select(r => r.IsChecked));
            // Settings from a closed window opens it.
            Closing(s.Window);
            s.Click("View", "Albums");
            Assert.True(s.Window.IsVisible);
            Assert.IsType<AlbumsPageViewModel>(s.Ui.Shell.CurrentPage);
        }
        finally
        {
            s.Window.Close();
        }
    }
}
