using System.Threading.Channels;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.EmbeddedTests;

/// <summary>An engine that plays nothing and records what it was told to open.</summary>
internal sealed class RecordingEngine : IAudioEngine
{
    private readonly Channel<EngineEvent> _events = Channel.CreateUnbounded<EngineEvent>();
    public List<Uri> Opened { get; } = [];
    public ChannelReader<EngineEvent> Events => _events.Reader;
    public void Replace(Uri url) => Opened.Add(url);
    public void Append(Uri url) => Opened.Add(url);
    public void ClearUpcoming() { }
    public void RemoveEntry(int index) { }
    public void Stop() { }
    public void SetPause(bool paused) { }
    public void Seek(double seconds) { }
    public void SetLoopFile(bool loop) { }
    public void SetVolume(double volume) { }
    public void Dispose() { }
}

/// <summary>The app's shell as App makes it, on one app-data folder (the sessions and preferences), and a ThisComputer.</summary>
internal sealed record AppShell(ShellViewModel Shell, Player Player, RecordingEngine Engine, ThisComputer Local)
{
    /// <summary>The app-data folder every test's app shares (CORAL_DESKTOP_DATA in the real app).</summary>
    public static readonly string AppData = TestFolders.New("app");

    public static AppShell Create(Action<LocalConnection, string?>? sent = null)
    {
        var local = Library.NewLocal(sent);
        var engine = new RecordingEngine();
        ShellViewModel? shell = null;
        var player = new Player(engine, () => shell?.Api) { Autoplay = false };
        shell = new ShellViewModel(player, new SessionStore(AppData), null, new PreferencesStore(AppData), thisComputer: local)
        {
            PickFolders = () => Task.FromResult<IReadOnlyList<string>>([TestFolders.Music]),
        };
        return new AppShell(shell, player, engine, local);
    }

    /// <summary>Every file in the app's data folder that holds one of <paramref name="secrets"/>, or a JWT.</summary>
    public static List<string> FilesHolding(IEnumerable<string> secrets)
    {
        var all = secrets.Where(t => t.Length > 0).Append("eyJhbGciOi").ToList();
        return Directory.EnumerateFiles(AppData, "*", SearchOption.AllDirectories)
            .Where(f => File.ReadAllText(f) is var text && all.Any(t => text.Contains(t, StringComparison.Ordinal)))
            .ToList();
    }

    /// <summary>Waits until <paramref name="done"/> holds.</summary>
    public static async Task Until(Func<bool> done, string what, int seconds = 60)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!done())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Waited {seconds} s for {what}");
            await Task.Delay(100);
        }
    }

    /// <summary>The app closes: the play ends, the hub goes, and Program stops the built-in server.</summary>
    public async Task Close()
    {
        await Shell.PlayOn.Disconnect();
        await Local.DisposeAsync();
    }
}
