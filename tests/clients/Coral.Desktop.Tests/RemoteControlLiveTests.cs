using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;

namespace Coral.Desktop.Tests;

/// <summary>
/// W8 Play on end to end: two of this app's players, signed in as two devices of one user, drive each other through
/// a real /hubs/playback. Opt-in: set CORAL_HUB_SERVER (with CORAL_SNAPSHOT_USER and CORAL_SNAPSHOT_PASSWORD).
/// </summary>
[Collection(nameof(Snapshots))]
public class RemoteControlLiveTests
{
    private static readonly string? Server = Environment.GetEnvironmentVariable("CORAL_HUB_SERVER");

    private sealed record Device(CoralApi Api, Guid Id, Player Player, RemoteControl Remote, IPlaybackHub Hub);

    /// <summary>Reuses the same two devices on every run, so the test doesn't add devices to the user's list.</summary>
    private static async Task<Device> SignIn(string slot)
    {
        var uri = new Uri(Server!);
        var file = Path.Combine(Path.GetTempPath(), $"coral-hub-test-{slot}.txt");
        Guid? known = File.Exists(file) && Guid.TryParse(File.ReadAllText(file), out var g) ? g : null;
        var login = await CoralApi.Login(uri, Environment.GetEnvironmentVariable("CORAL_SNAPSHOT_USER")!,
            Environment.GetEnvironmentVariable("CORAL_SNAPSHOT_PASSWORD")!, known);
        File.WriteAllText(file, login.DeviceId.ToString());
        var api = new CoralApi(uri, new Tokens(login.AccessToken!, login.RefreshToken), _ => { }, () => { });
        var player = new Player(new FakeEngine { LoadsFiles = true }, () => api) { Autoplay = false };
        _ = player.Run();
        var remote = new RemoteControl(player);
        return new Device(api, login.DeviceId, player, remote, new SignalRPlaybackHub(uri, api.HubToken));
    }

    /// <summary>Runs the UI thread until the condition holds (no fixed sleeps).</summary>
    private static void Until(Func<bool> condition, string what)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.Elapsed > TimeSpan.FromSeconds(15)) throw new TimeoutException(what);
            Dispatcher.UIThread.RunJobs();
            Thread.Yield();
        }
    }

    private static void Wait(Task task, string what) => Until(() => task.IsCompleted, what);

    [AvaloniaFact]
    public async Task TwoComputersPlayOnEachOther()
    {
        if (Server is null) return;
        var a = await SignIn("a");
        var b = await SignIn("b");
        try
        {
            var album = (await a.Api.Albums(limit: 1, offset: 0)).Data[0];
            var tracks = (await a.Api.Album(album.Id)).Tracks.AlbumOrder().ToList();
            Assert.True(tracks.Count >= 3, "the test album needs 3 tracks");

            var startA = a.Remote.Connect(a.Hub, a.Id);
            var startB = b.Remote.Connect(b.Hub, b.Id);
            Until(() => a.Remote.Connected && b.Remote.Connected, "both connect");

            // A plays an album: B shows it, playing on A. (If another device is still the player from an earlier
            // run, A is its remote and the album plays there; then A takes it over with Play on.)
            a.Player.Play(tracks, _ => null, 0, new PlaybackContext(PlaybackContextKind.Album, album.Id));
            if (a.Player.Remote is not null)
            {
                Until(() => a.Player.Current?.Track.Id == tracks[0].Id, "the album plays on the earlier player");
                Wait(a.Remote.PlayOn(a.Id), "take over on A");
                Until(() => a.Player.Remote is null, "A plays");
            }
            Until(() => b.Remote.PlayingOn?.Id == a.Id && b.Player.Current?.Track.Id == tracks[0].Id && !b.Player.Paused, "B mirrors A playing");
            Assert.NotNull(b.Player.Remote);
            Assert.Equal(tracks.Count, b.Player.Queue.Count);
            Assert.Equal(a.Player.Queue.Select(q => q.Id), b.Player.Queue.Select(q => q.Id));

            // B's Next drives A.
            b.Player.Next();
            Until(() => a.Player.Index == 1 && b.Player.Index == 1 && b.Player.Queue.Count == tracks.Count, "Next from B moves A, and B follows");

            // Play on B: B carries on from A's track; A stops and becomes the remote.
            Wait(b.Remote.PlayOn(b.Id), "transfer");
            Until(() => b.Player.Remote is null && b.Player.Current?.Track.Id == tracks[1].Id && !b.Player.Paused, "B plays");
            Until(() => a.Remote.PlayingOn?.Id == b.Id && a.Player.Remote is not null, "A became the remote");
            Assert.Null(b.Remote.PlayingOn);

            // A queues a track as a remote: it lands in B's queue with its details.
            var count = b.Player.Queue.Count;
            a.Player.Enqueue(tracks[2], null);
            Until(() => b.Player.Queue.Count == count + 1, "AddToQueue reaches B");
            Assert.Equal(tracks[2].Title, b.Player.Queue[^1].Track.Title);
            Until(() => a.Player.Queue.Count == count + 1, "and A shows it");

            // A pauses B (once A shows it playing, so its Toggle means Pause).
            Until(() => !a.Player.Paused, "A shows B playing");
            a.Player.Toggle();
            Until(() => b.Player.Paused && a.Player.Paused, "Pause from A");
        }
        finally
        {
            b.Player.SetPaused(true);
            Wait(a.Remote.Disconnect(), "disconnect A");
            Wait(b.Remote.Disconnect(), "disconnect B");
        }
    }
}
