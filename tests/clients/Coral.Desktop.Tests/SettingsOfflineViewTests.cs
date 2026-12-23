using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Coral.Desktop.Tests;

/// <summary>
/// Settings while the server can't be reached (task 473): the page opens at once, what belongs to the app works, the
/// rows that need the server stay in place disabled, and they light up when the server answers again. The "Can’t
/// reach …" card's Settings button leads to the Library row.
/// </summary>
[Collection(nameof(Snapshots))]
public class SettingsOfflineViewTests
{
    /// <summary>A server on this computer (no downloads), so the shell shows the "Can’t reach …" card.</summary>
    private static ICoralApi LocalApi()
    {
        var api = Make.Api(admin: true);
        api.Base.Returns(new Uri("http://127.0.0.1:5000/"));
        api.MusicFolders(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<MusicFolderDto>>([]));
        api.SoundAnalysis(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new SoundAnalysisStatusDto
        {
            MaxConcurrentInstances = 2, AnalysedTracks = 0, Analysing = false, CpuCores = 4, FailedTracks = 0, RemainingTracks = 0, TotalTracks = 0,
        }));
        api.ArtistNames(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new ArtistNames([], [], [])));
        return api;
    }

    /// <summary>Every call Settings makes fails as a refused connection.</summary>
    private static void GoAway(ICoralApi api)
    {
        api.Me(Arg.Any<CancellationToken>()).ThrowsAsync(Gpus.Unreachable());
        api.Devices(Arg.Any<CancellationToken>()).ThrowsAsync(Gpus.Unreachable());
        api.ServerVersion(Arg.Any<CancellationToken>()).ThrowsAsync(Gpus.Unreachable());
        api.MusicFolders(Arg.Any<CancellationToken>()).ThrowsAsync(Gpus.Unreachable());
        api.SoundAnalysis(Arg.Any<CancellationToken>()).ThrowsAsync(Gpus.Unreachable());
        api.ArtistNames(Arg.Any<CancellationToken>()).ThrowsAsync(Gpus.Unreachable());
    }

    [AvaloniaFact]
    public async Task SettingsOpensWithoutTheServerAndItsRowsComeBack()
    {
        var api = LocalApi();
        var ui = await ViewShell.Create(api, name: "settings-offline");
        var shell = ui.Shell;
        // As a real sign-in leaves it (ShellViewModel.Open: the name from the session).
        shell.Username = "tester";
        Assert.True(shell.IsAdmin);
        var window = ui.Window();
        try
        {
            GoAway(api);
            var settings = new SettingsPageViewModel(shell);
            shell.Navigate(settings);
            await Pump(() => View(window) is not null && settings.Extras.IsCompleted && settings.ServerRows == ServerRowsState.Unavailable);

            Assert.True(settings.ShowContent);
            Assert.Null(settings.Error);
            Assert.True(shell.Offline);
            Assert.True(shell.ShowOfflineCard);
            Assert.Equal("Can’t reach 127.0.0.1:5000.", shell.OfflineTitle);
            Assert.Equal("127.0.0.1:5000", settings.AccountLine);

            var view = View(window)!;
            // What belongs to this app works.
            foreach (var name in new[] { "Library", "Streaming quality", "Time", "Key notation" })
                Assert.True(Row(view, name).IsEffectivelyEnabled, name);
            Assert.True(view.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Sign out").IsEffectivelyEnabled);
            Assert.True(view.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Dark").IsEffectivelyEnabled);
            // The rows that need the server stay in place, disabled at .4.
            foreach (var name in new[] { "tester", "Sessions", "Music folders", "Sound analysis", "Manage artists" })
            {
                var row = Row(view, name);
                Assert.True(row.IsEffectivelyVisible, name);
                Assert.False(row.IsEffectivelyEnabled, name);
                Assert.Equal(0.4, row.Opacity, 2);
            }
            await Save(window, "settings-offline.png");

            // The server answers again: Try again on the card, and the rows load and light up by themselves.
            var back = LocalApi();
            // Read them first: a substitute's call inside another's Returns takes its argument matchers.
            var (me, devices, version, folders, analysis, names) =
                (back.Me(), back.Devices(), back.ServerVersion(), back.MusicFolders(), back.SoundAnalysis(), back.ArtistNames());
            api.Me(Arg.Any<CancellationToken>()).Returns(me);
            api.Devices(Arg.Any<CancellationToken>()).Returns(devices);
            api.ServerVersion(Arg.Any<CancellationToken>()).Returns(version);
            api.MusicFolders(Arg.Any<CancellationToken>()).Returns(folders);
            api.SoundAnalysis(Arg.Any<CancellationToken>()).Returns(analysis);
            api.ArtistNames(Arg.Any<CancellationToken>()).Returns(names);
            await shell.RetryOfflineCommand.ExecuteAsync(null);
            await Pump(() => settings.ServerRows == ServerRowsState.Loaded && settings.Extras.IsCompleted);
            Assert.False(shell.Offline);
            Assert.Equal("127.0.0.1:5000 · Admin", settings.AccountLine);
            Assert.Equal("2 at once", settings.Analysis);
            foreach (var name in new[] { "tester", "Sessions", "Music folders", "Sound analysis", "Manage artists" })
                Assert.True(Row(view, name).IsEffectivelyEnabled, name);
            await Save(window, "settings-back.png");
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task SettingsShowsAtOnceWhileTheServerHangs()
    {
        var api = LocalApi();
        var ui = await ViewShell.Create(api, name: "settings-hangs");
        var never = new TaskCompletionSource<UserDto>();
        api.Me(Arg.Any<CancellationToken>()).Returns(never.Task);
        var settings = new SettingsPageViewModel(ui.Shell);
        var load = settings.EnsureLoaded();
        Assert.True(load.IsCompleted);
        await load;
        Assert.True(settings.ShowContent);
        Assert.Equal(ServerRowsState.Loading, settings.ServerRows);
        Assert.False(settings.Extras.IsCompleted);
        Assert.Equal(["This computer", "A Coral server"], settings.LibraryMenu().Select(m => m.Label));
        never.SetException(Gpus.Unreachable());
        await settings.Extras;
        Assert.Equal(ServerRowsState.Unavailable, settings.ServerRows);
    }

    /// <summary>A server that refuses every connection, or one that takes it and never answers.</summary>
    private sealed class DeadServer(bool hangs) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (hangs) await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new HttpRequestException("Connection refused");
        }
    }

    /// <summary>
    /// The real API client on a saved server that refuses or hangs: the gear opens Settings, and its rows are drawn
    /// within a second, whatever the server does.
    /// </summary>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SettingsShowsItsRowsWithinASecond(bool hangs)
    {
        var folder = TestTemp.Dir($"settings-dead-{hangs}").FullName;
        new Services.PreferencesStore(folder).Save(new Services.Preferences(Server: "127.0.0.1:5000", Library: Services.LibraryChoice.Server));
        new Services.SessionStore(folder).Save(new Services.StoredSession("127.0.0.1:5000", "jp", Guid.NewGuid(), "access", "refresh"));
        ShellViewModel? shell = null;
        var player = new Coral.Desktop.Playback.Player(new FakeEngine(), () => shell?.Api) { Autoplay = false };
        shell = new ShellViewModel(player, new Services.SessionStore(folder), new Theme.Lighting(Application.Current!), new Services.PreferencesStore(folder))
        {
            ApiHandler = new DeadServer(hangs),
        };
        Services.DownloadStore.Current = shell.Downloads;
        await shell.Start();
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 900 };
        window.Show();
        try
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            shell.GoSettingsCommand.Execute(null);
            await Pump(() => View(window) is { } v && Row(v, "Library") is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true, Bounds.Height: > 0 }
                && Row(v, "Sessions").IsEffectivelyVisible, TimeSpan.FromSeconds(5));
            var shown = clock.Elapsed;
            Assert.True(shown < TimeSpan.FromSeconds(1), $"Settings drew its rows after {shown.TotalMilliseconds:0} ms");
            var settings = Assert.IsType<SettingsPageViewModel>(shell.CurrentPage);
            Assert.True(settings.ShowContent);
            Assert.Equal(["This computer", "A Coral server"], settings.LibraryMenu().Select(m => m.Label));
            // Refused: the rows that need the server grey out at once. Hanging: they wait, still in place.
            if (!hangs)
            {
                await Pump(() => settings.ServerRows == ServerRowsState.Unavailable, TimeSpan.FromSeconds(1));
                Assert.False(Row(View(window)!, "Sessions").IsEffectivelyEnabled);
            }
            else Assert.Equal(ServerRowsState.Loading, settings.ServerRows);
            await Save(window, $"settings-dead-{(hangs ? "hangs" : "refuses")}.png");
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task TheCardsSettingsButtonOpensSettingsAtLibrary()
    {
        var api = LocalApi();
        var ui = await ViewShell.Create(api, name: "card-settings");
        var shell = ui.Shell;
        var window = ui.Window();
        try
        {
            GoAway(api);
            shell.GoOffline();
            await Pump(() => Card(window) is { IsEffectivelyVisible: true });
            var card = Card(window)!;
            var buttons = card.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible).ToList();
            var settingsButton = buttons.Single(b => b.Content as string == "Settings");
            var tryAgain = buttons.Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Try again");
            // Left of Try again, 12 apart.
            Assert.Equal(tryAgain.Bounds.Left - 12, settingsButton.Bounds.Right, 1);
            await Save(window, "card-settings.png");

            // A click with the mouse.
            var at = settingsButton.TranslatePoint(new Avalonia.Point(settingsButton.Bounds.Width / 2, settingsButton.Bounds.Height / 2), window)!.Value;
            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
            await Pump(() => View(window) is { } v && v.LibraryButton.IsFocused);
            Assert.IsType<SettingsPageViewModel>(shell.CurrentPage);
            Assert.True(View(window)!.LibraryButton.IsFocused);
            await Save(window, "card-settings-opened.png");
        }
        finally
        {
            window.Close();
        }
    }

    private static SettingsView? View(Window window) => window.GetVisualDescendants().OfType<SettingsView>().FirstOrDefault();

    private static Border? Card(Window window) =>
        window.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Classes.Contains("offline"));

    private static Button Row(SettingsView view, string name) =>
        view.GetVisualDescendants().OfType<Button>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == name);

    private static async Task Save(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("CORAL_VIEW_OUT") is not { Length: > 0 } dir) return;
        await Pump(() => false, TimeSpan.FromMilliseconds(400));
        window.CaptureRenderedFrame()?.Save(Path.Combine(dir, name));
    }

    private static async Task Pump(Func<bool> until, TimeSpan? max = null)
    {
        var end = DateTime.UtcNow + (max ?? TimeSpan.FromSeconds(10));
        while (DateTime.UtcNow < end)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            if (until()) return;
            await Task.Delay(20);
        }
    }
}
