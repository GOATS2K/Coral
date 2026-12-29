using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Microsoft.Extensions.Time.Testing;
using static Coral.Desktop.Tests.FakeHubData;

namespace Coral.Desktop.Tests;

/// <summary>Play on, against an in-memory hub: what this computer shows and sends.</summary>
[Collection(nameof(Snapshots))]
public class RemoteControlTests
{
    private static readonly Guid Me = Guid.NewGuid();
    private static readonly Guid Phone = Guid.NewGuid();
    private static readonly Guid Browser = Guid.NewGuid();
    private static readonly Guid Tablet = Guid.NewGuid();

    private sealed record Setup(Player Player, RemoteControl Remote, FakeHub Hub, List<Banner> Banners, IReadOnlyList<QueueItem> Items,
        FakeEngine? Engine = null);

    private static IReadOnlyList<PlaybackDeviceDto> Devices(Guid? active = null) =>
    [
        Device(Me, "satellite", PlaybackDeviceKind.Desktop, active: active == Me),
        Device(Phone, "iPhone 17 Pro", PlaybackDeviceKind.Phone, active: active == Phone, volume: false),
        Device(Browser, "Firefox on Windows", PlaybackDeviceKind.Web, active: active == Browser),
        Device(Tablet, "iPad Air", PlaybackDeviceKind.Tablet, online: false),
    ];

    /// <summary>Connected, with the iPhone playing three tracks (the second one, 30 s in).</summary>
    private static Setup PhonePlaying()
    {
        var engine = new FakeEngine { LoadsFiles = true };
        var player = new Player(engine, Make.Api) { Autoplay = false };
        _ = player.Run();
        var items = new[] { "One", "Two", "Three" }.Select(t => new QueueItem(Make.Track(t), null)).ToList();
        var hub = new FakeHub { Snapshot = Snapshot(Devices(Phone), State(5, Phone, items[1].Id, playing: true, positionMs: 30_000), Queue(items)) };
        var banners = new List<Banner>();
        var remote = new RemoteControl(player) { Notify = banners.Add };
        Run(remote.Connect(hub, Me));
        return new Setup(player, remote, hub, banners, items, engine);
    }

    /// <summary>Leaves the hub, so the seek-bar ticker stops and the headless session can end.</summary>
    private static void Done(Setup s) => Run(s.Remote.Disconnect());

    /// <summary>Runs the UI thread until the condition holds (up to 5 s).</summary>
    private static void Until(Func<bool> condition)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!condition() && clock.Elapsed < TimeSpan.FromSeconds(5)) Dispatcher.UIThread.RunJobs();
        Assert.True(condition());
    }

    private static void Run(Task task)
    {
        while (!task.IsCompleted) Dispatcher.UIThread.RunJobs();
        task.GetAwaiter().GetResult();
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void AnotherDevicePlayingIsShownAndDriven()
    {
        var s = PhonePlaying();
        try
        {
            Assert.True(s.Remote.IsElsewhere);
            Assert.Equal("iPhone 17 Pro", s.Remote.PlayingOn!.Name);
            Assert.Equal("Play on, playing on iPhone 17 Pro", s.Remote.Label);
            Assert.Equal(s.Items[1].Id, s.Player.Current!.Id);
            Assert.False(s.Player.Paused);
            Assert.InRange(s.Player.Position, 30, 31);
            // The iPhone has no volume: the bar hides it.
            Assert.False(s.Remote.ShowsVolume);

            s.Player.Next();
            s.Player.Toggle();
            s.Player.Seek(12);
            s.Player.Jump(2);
            s.Player.Shuffle = true;
            Assert.Equal(
                [PlaybackCommandKind.Next, PlaybackCommandKind.Pause, PlaybackCommandKind.Seek, PlaybackCommandKind.JumpTo, PlaybackCommandKind.SetShuffle],
                s.Hub.Commands.Select(c => c.Kind));
            Assert.Equal(12_000, s.Hub.Commands[2].PositionMs);
            Assert.Equal(s.Items[2].Id, s.Hub.Commands[3].ItemId);
            // Nothing changed here: the iPhone's next state will say what happened.
            Assert.Equal(s.Items[1].Id, s.Player.Current!.Id);
            Assert.Empty(s.Hub.States);
        }
        finally
        {
            Done(s);
        }
    }

    [AvaloniaFact]
    public void ARestartedServersQueueIsShownThoughItsNumbersStartAgain()
    {
        var s = PhonePlaying();
        try
        {
            s.Hub.Events!.QueueChanged(Queue(s.Items, revision: 7));
            s.Hub.Events.StateChanged(State(6, Phone, s.Items[1].Id, playing: true, queueRevision: 7));
            Dispatcher.UIThread.RunJobs();

            s.Hub.Events.Disconnected(null);
            var next = new QueueItem(Make.Track("Four"), null);
            s.Hub.Snapshot = Snapshot(Devices(Phone), State(1, Phone, next.Id, playing: true), Queue([next]));
            s.Hub.Events.Reconnected();
            Until(() => s.Remote.IsElsewhere);

            Assert.Equal([next.Id], s.Player.Queue.Select(i => i.Id));
            Assert.Equal(next.Id, s.Player.Current?.Id);
        }
        finally
        {
            Done(s);
        }
    }

    [AvaloniaFact]
    public void QueueEditsAddressItems()
    {
        var s = PhonePlaying();
        try
        {
            var extra = Make.Track("Four");
            s.Player.Enqueue(extra, null);
            s.Player.PlayNext(extra, null);
            s.Player.Move(2, 0);
            s.Player.Remove(s.Items[0].Id);
            var c = s.Hub.Commands;
            Assert.Equal(PlaybackCommandKind.AddToQueue, c[0].Kind);
            Assert.Equal([extra.Id], c[0].TrackIds!);
            Assert.Equal(PlaybackCommandKind.PlayNext, c[1].Kind);
            Assert.Equal(PlaybackCommandKind.Move, c[2].Kind);
            Assert.Equal(s.Items[2].Id, c[2].ItemId);
            Assert.Null(c[2].AfterItemId); // to the top
            Assert.Equal(PlaybackCommandKind.Remove, c[3].Kind);
            Assert.Equal([s.Items[0].Id], c[3].ItemIds!);
        }
        finally
        {
            Done(s);
        }
    }

    [AvaloniaFact]
    public void TheMenuListsThisComputerThenTheActiveDeviceThenOtherOnlineDevicesAndNoOfflineOnes()
    {
        var s = PhonePlaying();
        try
        {
            var rows = s.Remote.Rows;
            Assert.Equal(["This computer", "iPhone 17 Pro", "Firefox on Windows"], rows.Select(r => r.Name)); // the iPad is offline
            Assert.False(rows[0].IsActive);
            Assert.True(rows[1].ShowsCheck);
            Assert.False(s.Remote.NoOtherDevices);

            // The ones that played last come first; offline ones aren't listed.
            var now = DateTimeOffset.UtcNow;
            s.Hub.Events!.DevicesChanged(
            [
                FakeHubData.Device(Me, "satellite", PlaybackDeviceKind.Desktop),
                FakeHubData.Device(Guid.NewGuid(), "Old laptop", PlaybackDeviceKind.Desktop, lastActive: now.AddDays(-3)),
                FakeHubData.Device(Guid.NewGuid(), "Kitchen", PlaybackDeviceKind.Web, lastActive: now.AddHours(-1)),
                FakeHubData.Device(Guid.NewGuid(), "Old iPad", PlaybackDeviceKind.Tablet, online: false, lastActive: now.AddDays(-9)),
                FakeHubData.Device(Guid.NewGuid(), "New iPad", PlaybackDeviceKind.Tablet, online: false, lastActive: now.AddDays(-2)),
            ]);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(["This computer", "Kitchen", "Old laptop"], s.Remote.Rows.Select(r => r.Name));

            // Only offline devices besides this one: the menu says how to get one.
            s.Hub.Events!.DevicesChanged(
            [
                FakeHubData.Device(Me, "satellite", PlaybackDeviceKind.Desktop),
                FakeHubData.Device(Guid.NewGuid(), "Old iPad", PlaybackDeviceKind.Tablet, online: false),
            ]);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(["This computer"], s.Remote.Rows.Select(r => r.Name));
            Assert.True(s.Remote.NoOtherDevices);
        }
        finally
        {
            Done(s);
        }
    }

    [AvaloniaFact]
    public void AFailedPlayOnWithNothingLoadedIsTheTitleOnly()
    {
        var player = new Player(new FakeEngine(), Make.Api);
        var banners = new List<Banner>();
        var remote = new RemoteControl(player) { Notify = banners.Add };
        var hub = new FakeHub { Snapshot = Snapshot(Devices(), null) };
        Run(remote.Connect(hub, Me));
        try
        {
            Run(remote.PlayOn(Browser));
            hub.Events!.TransferFailed(new TransferFailedDto(Browser, TransferFailureReason.Declined));
            Dispatcher.UIThread.RunJobs();
            var b = Assert.Single(banners);
            Assert.Equal("Couldn’t play on Firefox on Windows", b.Title);
            Assert.Equal("", b.Detail);

            // Paused with a queue loaded here: the music stayed here.
            player.Play([new QueueItem(Make.Track("One"), null)]);
            player.SetPaused(true);
            Run(remote.PlayOn(Browser));
            hub.Events!.TransferFailed(new TransferFailedDto(Browser, TransferFailureReason.Declined));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("The music stayed on this computer.", banners[^1].Detail);
        }
        finally
        {
            Run(remote.Disconnect());
        }
    }

    [AvaloniaFact]
    public void AloneTheMenuSaysHowToGetAnotherDevice()
    {
        var player = new Player(new FakeEngine(), Make.Api);
        var remote = new RemoteControl(player);
        var hub = new FakeHub { Snapshot = Snapshot([Device(Me, "satellite", PlaybackDeviceKind.Desktop)], null) };
        Run(remote.Connect(hub, Me));
        Assert.True(remote.NoOtherDevices);
        Assert.Equal(["This computer"], remote.Rows.Select(r => r.Name));
    }

    [AvaloniaFact]
    public void ATabThatNeedsAClickSaysSoForCommandsAndPicks()
    {
        var s = PhonePlaying();
        try
        {
            s.Hub.Events!.Problem(new PlaybackProblemDto(Browser, null, PlaybackProblemReason.NeedsUserGesture, null));
            s.Hub.Events!.Problem(new PlaybackProblemDto(Browser, s.Items[0].Track.Id, PlaybackProblemReason.NeedsUserGesture, null));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(2, s.Banners.Count);
            Assert.All(s.Banners, b =>
            {
                Assert.Equal("Couldn’t play on Firefox on Windows", b.Title);
                Assert.Equal("Click in the Coral tab there, then try again.", b.Detail);
            });
        }
        finally
        {
            Done(s);
        }
    }

    /// <summary>
    /// Play on a queue this computer can't play shows the banner; the device picked there plays that queue
    /// (the transfer, then Play), instead of taking it over paused.
    /// </summary>
    [AvaloniaFact]
    public void ABlockedResumePlaysOnTheDevicePickedFromTheBanner()
    {
        var player = new Player(new NoAudioEngine(), Make.Api) { Autoplay = false };
        var remote = new RemoteControl(player);
        var items = new[] { "One", "Two" }.Select(t => new QueueItem(Make.Track(t), null)).ToList();
        // The phone played this queue and went offline: it stays here, paused.
        var hub = new FakeHub { Snapshot = Snapshot(Devices(Phone), State(5, Phone, items[0].Id, playing: true), Queue(items)) };
        Run(remote.Connect(hub, Me));
        try
        {
            hub.Events!.StateChanged(State(6, null, items[0].Id, playing: false));
            Dispatcher.UIThread.RunJobs();
            Assert.NotNull(player.Current);
            Assert.Null(player.Remote);
            player.Toggle();
            Assert.Null(remote.PlayingOn);
            var phone = remote.Rows.Single(r => r.Id == Browser);
            Run(remote.PickCommand.ExecuteAsync(phone));
            Assert.Equal((Browser, false), hub.Transfers.Single());
            hub.Events!.StateChanged(State(7, Browser, items[0].Id, playing: false));
            Until(() => hub.Commands.Any(c => c.Kind == PlaybackCommandKind.Play));
        }
        finally
        {
            Run(remote.Disconnect());
        }
    }

    [AvaloniaFact]
    public void WithoutAnAudioEngineNothingStartsHereAndTheBannerOffersPlayOn()
    {
        var player = new Player(new NoAudioEngine(), Make.Api);
        var banners = new List<Banner>();
        var remote = new RemoteControl(player) { Notify = banners.Add };
        var menus = 0;
        remote.MenuRequested += () => menus++;
        var hub = new FakeHub { Snapshot = Snapshot(Devices(), null) };
        Run(remote.Connect(hub, Me));
        try
        {
            Assert.False(hub.CanPlay); // other devices leave this computer out

            var tracks = new[] { "One", "Two" }.Select(t => new QueueItem(Make.Track(t), null)).ToList();
            player.Play(tracks);
            player.ShufflePlay(tracks);
            player.PlayNext(tracks);
            player.Enqueue(tracks);
            player.PlayRecommendation(Make.Track("Three"), null);
            Assert.Null(player.Current);
            Assert.Empty(player.Queue);
            Assert.Equal(5, banners.Count); // on each attempt
            var banner = banners[0];
            Assert.Equal("This computer can’t play audio", banner.Title);
            Assert.Equal(OperatingSystem.IsLinux() ? "Coral can’t find libmpv. Install it with your package manager." : "Coral can’t find libmpv. Reinstall Coral to fix it.",
                banner.Detail);
            Assert.Equal("Play on…", banner.Pill);
            Assert.False(banner.Sticky);
            banner.PillAction!();
            Assert.Equal(1, menus);

            // The menu: this computer first, not pickable, "Can’t play"; the others as usual.
            var me = remote.Rows[0];
            Assert.Equal("This computer", me.Name);
            Assert.True(me.CantPlay);
            Assert.False(me.IsEnabled);
            Assert.False(me.IsActive);
            Assert.True(remote.Rows.Skip(1).All(r => r.IsEnabled));
            Run(remote.PickCommand.ExecuteAsync(me));
            Assert.Empty(hub.Transfers);

            // Picking a device there takes over without the old queue playing, then plays what was just tried.
            player.Play(tracks, 1);
            Assert.Equal([PlaybackCommandKind.SetShuffle, PlaybackCommandKind.PlayTracks], player.Attempted!.Select(c => c.Kind));
            // From a tune of a mix: the device starts there too
            player.Play(tracks, 1, at: 2160);
            Run(remote.PickCommand.ExecuteAsync(remote.Rows.First(r => r.Id == Browser)));
            Assert.Equal([(Browser, false)], hub.Transfers);
            Assert.Empty(hub.Commands);
            hub.Events!.StateChanged(State(1, Browser, null, false));
            Until(() => hub.Commands.Count == 3);
            Assert.Equal((PlaybackCommandKind.Seek, 2_160_000), (hub.Commands[2].Kind, hub.Commands[2].PositionMs));
            Assert.Equal(PlaybackCommandKind.SetShuffle, hub.Commands[0].Kind);
            Assert.Equal(PlaybackCommandKind.PlayTracks, hub.Commands[1].Kind);
            Assert.Equal(tracks.Select(t => t.Track.Id), hub.Commands[1].TrackIds!);
            Assert.Equal(1, hub.Commands[1].StartIndex);
            hub.Commands.Clear();

            // While another device plays, the controls drive it as usual.
            hub.Events!.DevicesChanged(Devices(Phone));
            hub.Events!.StateChanged(State(2, Phone, null, true));
            Until(() => player.Remote is not null);
            Dispatcher.UIThread.RunJobs();
            player.Play(tracks);
            Assert.Contains(hub.Commands, c => c.Kind == PlaybackCommandKind.PlayTracks);
            Assert.Equal(7, banners.Count(b => b.Title == "This computer can’t play audio"));

            // Alone: no pill.
            hub.Events!.DevicesChanged([Device(Me, "satellite", PlaybackDeviceKind.Desktop)]);
            hub.Events!.StateChanged(State(3, null, null, false));
            Dispatcher.UIThread.RunJobs();
            player.Play(tracks);
            Assert.Null(banners[^1].Pill);
        }
        finally
        {
            Run(remote.Disconnect());
        }
    }

    [AvaloniaFact]
    public void PickingADeviceTransfersAndShowsARingUntilItPlays()
    {
        var s = PhonePlaying();
        try
        {
            var browserRow = s.Remote.Rows.Single(r => r.Id == Browser);
            Run(s.Remote.PickCommand.ExecuteAsync(browserRow));
            Assert.Equal([(Browser, true)], s.Hub.Transfers);
            Assert.True(s.Remote.Rows.Single(r => r.Id == Browser).IsConnecting);

            s.Hub.Events!.DevicesChanged(Devices(Browser));
            Dispatcher.UIThread.RunJobs();
            Assert.Null(s.Remote.Connecting);
        }
        finally
        {
            Done(s);
        }
    }

    [AvaloniaFact]
    public void AFailedTransferSaysWhyAndOnlyToTheDeviceThatAsked()
    {
        var s = PhonePlaying();
        try
        {
            s.Hub.Events!.TransferFailed(new TransferFailedDto(Browser, TransferFailureReason.Timeout));
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(s.Banners); // someone else's transfer

            Run(s.Remote.PlayOn(Browser));
            s.Hub.Events!.TransferFailed(new TransferFailedDto(Browser, TransferFailureReason.Timeout));
            Dispatcher.UIThread.RunJobs();
            var b = Assert.Single(s.Banners);
            Assert.Equal("Couldn’t play on Firefox on Windows", b.Title);
            Assert.Equal("It didn’t respond. Check that Coral is open there.", b.Detail);

            Run(s.Remote.PlayOn(Browser));
            s.Hub.Events!.TransferFailed(new TransferFailedDto(Browser, TransferFailureReason.NeedsUserGesture));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Click in the Coral tab there, then try again.", s.Banners[^1].Detail);

            Run(s.Remote.PlayOn(Browser));
            s.Hub.Events!.TransferFailed(new TransferFailedDto(Browser, TransferFailureReason.Declined));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("The music stayed on iPhone 17 Pro.", s.Banners[^1].Detail); // it was playing on a third device

            // "Click in the Coral tab" is for browsers: a phone that needs a gesture can't play this (one line).
            s.Hub.Events!.Problem(new PlaybackProblemDto(Phone, null, PlaybackProblemReason.NeedsUserGesture, null));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Couldn’t play this on iPhone 17 Pro", s.Banners[^1].Title);
            Assert.Equal("", s.Banners[^1].Detail);
        }
        finally
        {
            Done(s);
        }
    }

    [AvaloniaFact]
    public void TheWentOfflineBannerGoesWhenTheDeviceComesBack()
    {
        var s = PhonePlaying();
        var dismissed = 0;
        s.Remote.DismissBanner = () => dismissed++;
        try
        {
            s.Hub.Events!.StateChanged(State(6, null, s.Items[1].Id, playing: false, positionMs: 41_000));
            Dispatcher.UIThread.RunJobs();
            Assert.Single(s.Banners);
            var before = dismissed;
            s.Hub.Events!.DevicesChanged(Devices()); // the iPhone is back online
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(before + 1, dismissed);
        }
        finally
        {
            Done(s);
        }
    }

    [AvaloniaFact]
    public void AFailedTransferClosesTheMenuBeforeItsBanner()
    {
        var s = PhonePlaying();
        var order = new List<string>();
        s.Remote.MenuClosing += () => order.Add("menu closed");
        s.Remote.Notify = b => order.Add(b.Title);
        try
        {
            Run(s.Remote.PlayOn(Browser));
            s.Remote.TransferFailed(new TransferFailedDto(Browser, TransferFailureReason.Timeout));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(["menu closed", "Couldn’t play on Firefox on Windows"], order);
        }
        finally
        {
            Done(s);
        }
    }

    [AvaloniaFact]
    public void WhenThePlayingDeviceGoesOfflineThisComputerCanPickUp()
    {
        var s = PhonePlaying();
        var saved = new List<double>();
        s.Player.VolumeSet = saved.Add;
        try
        {
            s.Hub.Events!.StateChanged(State(6, null, s.Items[1].Id, playing: false, positionMs: 41_000));
            Dispatcher.UIThread.RunJobs();
            var b = Assert.Single(s.Banners);
            Assert.Equal("iPhone 17 Pro went offline", b.Title);
            Assert.Equal("Continue here from where it stopped.", b.Detail);
            Assert.Equal("Play here", b.Pill);
            Assert.True(b.Sticky);
            Assert.Null(s.Player.Remote);
            Assert.False(s.Remote.IsElsewhere);
            Assert.True(s.Player.Paused);
            Assert.Empty(saved); // gone offline isn't playing here yet: nothing saved

            b.PillAction!();
            Until(() => !s.Player.Paused);
            Assert.Equal(s.Items[1].Id, s.Player.Current!.Id);
            Assert.InRange(s.Player.Position, 41, 42); // where it stopped
            // At the volume it showed (the phone's 70), in mpv and saved.
            Assert.Equal(70, s.Player.Volume);
            Assert.Equal("volume 70", s.Engine!.Calls.Last(c => c.StartsWith("volume")));
            Assert.Equal(70, saved.Last());
        }
        finally
        {
            Done(s);
        }
    }

    /// <summary>The server and the device that played were both replaced: the server knows nothing, and the device is paused.</summary>
    [AvaloniaFact]
    public void MusicThatStoppedWithTheServerCarriesOnWhereItPlayed()
    {
        var s = PhonePlaying();
        var wait = RemoteControl.LostFor;
        RemoteControl.LostFor = TimeSpan.FromMilliseconds(1);
        try
        {
            s.Hub.Events!.Disconnected(null);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Can’t reach your Coral server", Assert.Single(s.Banners).Title);

            s.Hub.Snapshot = Snapshot(Devices(), null);
            s.Hub.Events.Reconnected();
            Until(() => s.Hub.Transfers.Count == 1);
            Assert.Equal(Phone, s.Hub.Transfers[0].Device);
            s.Hub.Events.StateChanged(State(1, Phone, null, playing: false));
            Until(() => s.Hub.Commands.Count == 3);
            Assert.Equal([PlaybackCommandKind.SetShuffle, PlaybackCommandKind.PlayTracks, PlaybackCommandKind.Seek], s.Hub.Commands.Select(c => c.Kind));
            Assert.Equal(s.Items.Select(i => i.Track.Id), s.Hub.Commands[1].TrackIds);
            Assert.Equal(1, s.Hub.Commands[1].StartIndex);
            Assert.InRange(s.Hub.Commands[2].PositionMs!.Value, 30_000, 40_000);
            Assert.DoesNotContain(s.Engine!.Calls, c => c.StartsWith("replace")); // nothing started here
        }
        finally
        {
            RemoteControl.LostFor = wait;
            Done(s);
        }
    }

    /// <summary>
    /// A click on a real Play on menu row sends the transfer. Button raises Click before running its
    /// Command, and the menu used to close on Click, which dropped the pick. Clicks "This computer" while the phone plays.
    /// </summary>
    [AvaloniaFact]
    public void ClickingAMenuRowTransfersAndClosesTheMenu()
    {
        var engine = new FakeEngine { LoadsFiles = true };
        var create = ViewShell.Create(engine: engine, name: "pick");
        Run(create);
        var (shell, player) = (create.Result.Shell, create.Result.Player);
        _ = player.Run();
        var items = new[] { "One", "Two" }.Select(t => new QueueItem(Make.Track(t), null)).ToList();
        var hub = new FakeHub { Snapshot = Snapshot(Devices(Phone), State(5, Phone, items[1].Id, playing: true, positionMs: 30_000), Queue(items)) };
        Run(shell.PlayOn.Connect(hub, Me));
        var bar = new Coral.Desktop.Views.PlayerBar { DataContext = shell };
        var window = new Avalonia.Controls.Window { Content = bar, Width = 1440, Height = 120 };
        window.Show();
        try
        {
            var button = Avalonia.Controls.ControlExtensions.FindControl<Avalonia.Controls.Button>(bar, "PlayOnButton")!;
            var flyout = (Avalonia.Controls.Flyout)button.Flyout!;
            flyout.ShowAt(button);
            Dispatcher.UIThread.RunJobs();
            // Opened by mouse, focus goes to the first enabled row; Up and Down wrap within the rows.
            var menu = (Coral.Desktop.Views.PlayOnMenu)flyout.Content!;
            var rows = menu.Rows();
            Assert.True(rows.Count >= 2);
            Until(() => rows[0].IsFocused);
            rows[0].RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Up });
            Assert.True(rows[^1].IsFocused);
            rows[^1].RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Down });
            Assert.True(rows[0].IsFocused);
            var row = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants((Avalonia.Controls.Control)flyout.Content!)
                .OfType<Avalonia.Controls.Button>()
                .Single(b => b.DataContext is DeviceRow { Id: var id } && id == Me);
            // Button.OnClick: what a pointer release or Enter runs (Click, then Command).
            typeof(Avalonia.Controls.Button).GetMethod("OnClick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(row, null);
            Until(() => hub.Transfers.Count > 0);
            Assert.Equal(Me, hub.Transfers.Single().Device);
            Assert.False(flyout.IsOpen);
        }
        finally
        {
            window.Close();
            Run(shell.PlayOn.Disconnect());
        }
    }

    [AvaloniaFact]
    public void TheVolumeIsInThePlayerBarOrInTheMenuWhenTheBarHasNoRoom()
    {
        var create = ViewShell.Create(engine: new FakeEngine { LoadsFiles = true }, name: "menu-volume");
        Run(create);
        var (shell, player) = (create.Result.Shell, create.Result.Player);
        _ = player.Run();
        var items = new[] { "One", "Two" }.Select(t => new QueueItem(Make.Track(t), null)).ToList();
        // The browser plays and has a volume: the player bar shows its slider, the menu only the devices.
        var hub = new FakeHub { Snapshot = Snapshot(Devices(Browser), State(5, Browser, items[1].Id, playing: true, positionMs: 30_000, volume: 0.4), Queue(items)) };
        Run(shell.PlayOn.Connect(hub, Me));
        var bar = new Coral.Desktop.Views.PlayerBar { DataContext = shell, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Bottom };
        var window = new Avalonia.Controls.Window { DataContext = shell, Content = bar, Width = 1440, Height = 360 };
        window.Show();
        try
        {
            Assert.True(shell.PlayOn.ShowsVolume);
            var button = Avalonia.Controls.ControlExtensions.FindControl<Avalonia.Controls.Button>(bar, "PlayOnButton")!;
            var flyout = (Avalonia.Controls.Flyout)button.Flyout!;
            flyout.ShowAt(button);
            Dispatcher.UIThread.RunJobs();
            var menu = (Coral.Desktop.Views.PlayOnMenu)flyout.Content!;
            Until(() => menu.Rows().Count == 3);
            if (Environment.GetEnvironmentVariable("CORAL_VIEW_OUT") is { Length: > 0 } dir)
            {
                Directory.CreateDirectory(dir);
                var app = Avalonia.Application.Current!;
                var theme = app.RequestedThemeVariant;
                foreach (var variant in new[] { Avalonia.Styling.ThemeVariant.Light, Avalonia.Styling.ThemeVariant.Dark })
                {
                    app.RequestedThemeVariant = variant;
                    var end = DateTime.UtcNow + TimeSpan.FromMilliseconds(400);
                    while (DateTime.UtcNow < end) Dispatcher.UIThread.RunJobs();
                    Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(window)?.Save(Path.Combine(dir, $"play-on-menu-volume-{variant}.png"));
                }
                app.RequestedThemeVariant = theme;
            }
            Assert.DoesNotContain(Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(menu).OfType<Coral.Desktop.Views.Controls.Bar>(), b => b.IsEffectivelyVisible);

            // The narrowest full layout still shows the bar's slider.
            flyout.Hide();
            window.Width = 1024;
            Dispatcher.UIThread.RunJobs();
            var volume = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(bar).OfType<Coral.Desktop.Views.Controls.Bar>().Single(b => b.Width == 96);
            Assert.True(volume.IsEffectivelyVisible);
            var left = Avalonia.VisualExtensions.TranslatePoint(volume, new Avalonia.Point(0, 0), window)!.Value.X;
            Assert.InRange(left, 700, 1024 - 48);

            // Tablet, as on web: the pill keeps the device's name, and the menu has its volume.
            shell.Tablet = true;
            window.Width = 768;
            Until(() => !volume.IsEffectivelyVisible && bar.Bounds.Width == 768);
            var name = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(button).OfType<Avalonia.Controls.TextBlock>().Single(t => t.Text == shell.PlayOn.PlayingOn!.Name);
            Assert.True(name.IsEffectivelyVisible);
            // The widest pill still leaves the last button inside the bar.
            name.Text = "A computer with a very long name";
            Dispatcher.UIThread.RunJobs();
            Assert.InRange(button.Bounds.Width, 160, 180);
            var last = Avalonia.Controls.ControlExtensions.FindControl<Avalonia.Controls.Button>(bar, "MiniButton")!;
            Assert.True(Avalonia.VisualExtensions.TranslatePoint(last, new Avalonia.Point(last.Bounds.Width, 0), window)!.Value.X <= 768 - 15);
            flyout.ShowAt(button);
            Dispatcher.UIThread.RunJobs();
            var row = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(menu).OfType<Coral.Desktop.Views.Controls.Bar>().Single(b => b.IsEffectivelyVisible);
            Assert.Equal(0.4, row.Value, 0.001);
            if (Environment.GetEnvironmentVariable("CORAL_VIEW_OUT") is { Length: > 0 } shots)
            {
                var end = DateTime.UtcNow + TimeSpan.FromMilliseconds(400);
                while (DateTime.UtcNow < end) Dispatcher.UIThread.RunJobs();
                Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(window)?.Save(Path.Combine(shots, "play-on-menu-tablet.png"));
            }
            row.Value = 0.6;
            Assert.Equal(60, shell.Player.Volume, 0.5);

            // The playing device reports its state while the slider is dragged: the drag goes on.
            row.IsDragging = true;
            hub.Events!.StateChanged(State(6, Browser, items[1].Id, playing: true, positionMs: 31_000, volume: 0.6));
            Dispatcher.UIThread.RunJobs();
            Assert.Same(row, Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(menu).OfType<Coral.Desktop.Views.Controls.Bar>().Single(b => b.IsEffectivelyVisible));
            Assert.True(Avalonia.VisualTree.VisualExtensions.IsAttachedToVisualTree(row));
            row.IsDragging = false;
        }
        finally
        {
            window.Close();
            Run(shell.PlayOn.Disconnect());
        }
    }

    [AvaloniaFact]
    public void TakeOverCarriesOnHereAndReports()
    {
        var s = PhonePlaying();
        try
        {
            var state = State(7, Phone, s.Items[1].Id, playing: true, positionMs: 50_000);
            s.Hub.Events!.TakeOver(new TakeOverDto(state, Queue(s.Items), Play: true));
            Dispatcher.UIThread.RunJobs();
            Assert.Null(s.Player.Remote);
            Assert.Equal(s.Items[1].Id, s.Player.Current!.Id);
            Assert.Equal(s.Items.Select(i => i.Id), s.Player.Queue.Select(q => q.Id));
            Assert.Equal(s.Items.Select(i => i.Id), s.Hub.Queues[^1].Select(q => q.ItemId));
            Assert.Equal(s.Items[1].Id, s.Hub.States[^1].CurrentItemId);

            // The phone gets Stop; this computer is the player: commands run here.
            s.Hub.Events!.ExecuteCommand(new PlaybackCommandDto(PlaybackCommandKind.Next));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(s.Items[2].Id, s.Player.Current!.Id);
        }
        finally
        {
            Done(s);
        }
    }

    /// <summary>
    /// Backend 0182e96d: reports carry the TakeOver's transfer id until the server makes this computer the active player,
    /// so the server can refuse a late one; a TakeOver for a transfer that already failed is dropped.
    /// </summary>
    [AvaloniaFact]
    public void ReportsCarryTheTransferUntilActiveAndAFailedTransfersTakeOverIsDropped()
    {
        var s = PhonePlaying();
        try
        {
            var late = Guid.NewGuid();
            s.Hub.Events!.TransferFailed(new TransferFailedDto(Me, TransferFailureReason.Timeout, late));
            s.Hub.Events!.TakeOver(new TakeOverDto(State(7, Phone, s.Items[1].Id, playing: true), Queue(s.Items), Play: true, late));
            Dispatcher.UIThread.RunJobs();
            Assert.NotNull(s.Player.Remote); // still showing the phone
            Assert.Empty(s.Hub.States);

            var transfer = Guid.NewGuid();
            s.Hub.Events!.TakeOver(new TakeOverDto(State(8, Phone, s.Items[1].Id, playing: true), Queue(s.Items), Play: true, transfer));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(transfer, s.Hub.States[^1].TransferId);

            s.Hub.Events!.StateChanged(State(9, Me, s.Items[1].Id, playing: true));
            Dispatcher.UIThread.RunJobs();
            s.Player.Seek(10);
            Until(() => s.Hub.States[^1].TransferId is null);
        }
        finally
        {
            Done(s);
        }
    }

    [AvaloniaFact]
    public void TrackCommandsUseTheTracksTheServerSent()
    {
        var s = PhonePlaying();
        try
        {
            s.Hub.Events!.TakeOver(new TakeOverDto(State(7, Phone, s.Items[0].Id, true), Queue(s.Items), Play: true));
            Dispatcher.UIThread.RunJobs();
            var a = Make.Track("A");
            var b = Make.Track("B");
            var missing = Guid.NewGuid();
            s.Hub.Events!.ExecuteCommand(new PlaybackCommandDto(PlaybackCommandKind.PlayTracks, TrackIds: [a.Id, missing, b.Id], StartIndex: 2, Tracks: [a, b]));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(["A", "B"], s.Player.Queue.Select(q => q.Track.Title));
            Assert.Equal("B", s.Player.Current!.Track.Title);
            var p = Assert.Single(s.Hub.Problems);
            Assert.Equal(missing, p.TrackId);
        }
        finally
        {
            Done(s);
        }
    }

    [AvaloniaFact]
    public void TrackCommandsTakeATrackThatIsThereTwice()
    {
        var s = PhonePlaying();
        try
        {
            s.Hub.Events!.TakeOver(new TakeOverDto(State(7, Phone, s.Items[0].Id, true), Queue(s.Items), Play: true));
            Dispatcher.UIThread.RunJobs();
            var a = Make.Track("A");
            var b = Make.Track("B");
            s.Hub.Events!.ExecuteCommand(new PlaybackCommandDto(PlaybackCommandKind.PlayTracks, TrackIds: [a.Id, b.Id, a.Id], StartIndex: 2, Tracks: [a, b, a]));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(["A", "B", "A"], s.Player.Queue.Select(q => q.Track.Title));
            Assert.Equal(2, s.Player.Queue.ToList().IndexOf(s.Player.Current!));
            Assert.Empty(s.Hub.Problems);
        }
        finally
        {
            Done(s);
        }
    }

    [AvaloniaFact]
    public void ProblemsFromAnotherDeviceBecomeOneBanner()
    {
        var s = PhonePlaying();
        try
        {
            s.Hub.Events!.Problem(new PlaybackProblemDto(Phone, null, PlaybackProblemReason.NotDownloaded, null));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Nothing here is downloaded on iPhone 17 Pro", s.Banners[^1].Title);
            Assert.Equal("Download it there, then try again.", s.Banners[^1].Detail);
            // Any other reason for the whole request: the title only.
            s.Hub.Events!.Problem(new PlaybackProblemDto(Phone, null, PlaybackProblemReason.UnsupportedFormat, null));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Couldn’t play this on iPhone 17 Pro", s.Banners[^1].Title);
            Assert.Equal("", s.Banners[^1].Detail);
            s.Banners.RemoveAt(1);
            // Our own problems aren't news to us.
            s.Hub.Events!.Problem(new PlaybackProblemDto(Me, null, PlaybackProblemReason.NotDownloaded, null));
            Dispatcher.UIThread.RunJobs();
            Assert.Single(s.Banners);
            // One track: named, with the skip. A second within 10 s: one banner for them all.
            var track = s.Player.Queue[0].Track;
            s.Hub.Events!.Problem(new PlaybackProblemDto(Phone, track.Id, PlaybackProblemReason.NotDownloaded, null));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal($"“{track.Title}” couldn’t play on iPhone 17 Pro", s.Banners[^1].Title);
            Assert.Equal("Skipped to the next track.", s.Banners[^1].Detail);
            s.Hub.Events!.Problem(new PlaybackProblemDto(Phone, Guid.NewGuid(), PlaybackProblemReason.NotDownloaded, null));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Some tracks couldn’t play on iPhone 17 Pro", s.Banners[^1].Title);
            Assert.Equal(3, s.Banners.Count);
        }
        finally
        {
            Done(s);
        }
    }

    [AvaloniaFact]
    public void AnotherDevicesAlbumIsThisAlbumsContextAndPauseGoesThere()
    {
        var s = PhonePlaying();
        try
        {
            var album = Guid.NewGuid();
            s.Hub.Events!.StateChanged(State(6, Phone, s.Items[1].Id, playing: true, positionMs: 31_000,
                context: new PlaybackContextDto(HubContextKind.Album, album)));
            Dispatcher.UIThread.RunJobs();
            // Track lists and the album's Play/Pause pill go by these, as when playing here.
            Assert.Equal(new PlaybackContext(PlaybackContextKind.Album, album), s.Player.Context);
            Assert.Equal(s.Items[1].Id, s.Player.Current!.Id);
            Assert.False(s.Player.Paused);
            s.Player.Toggle();
            Assert.Equal(PlaybackCommandKind.Pause, s.Hub.Commands[^1].Kind);
        }
        finally
        {
            Done(s);
        }
    }

    [AvaloniaFact]
    public void PlayingHereReportsQueueThenState()
    {
        var player = new Player(new FakeEngine { LoadsFiles = true }, Make.Api) { Autoplay = false };
        _ = player.Run();
        var remote = new RemoteControl(player);
        var hub = new FakeHub { Snapshot = Snapshot(Devices(), null) };
        Run(remote.Connect(hub, Me));
        player.Play([new QueueItem(Make.Track("One"), null), new QueueItem(Make.Track("Two"), null)]);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (hub.States.Count == 0 && clock.Elapsed < TimeSpan.FromSeconds(5)) Dispatcher.UIThread.RunJobs();
        Assert.Equal(player.Queue.Select(q => q.Id), hub.Queues[^1].Select(q => q.ItemId));
        Assert.Equal(player.Current!.Id, hub.States[^1].CurrentItemId);
    }

    /// <summary>
    /// Mirrors extrapolate from a report's time, so a report must not say playing while libmpv still opens the stream
    /// (they ran ~0.5 s ahead after a switch): it says paused, then playing at the real position once audio flows.
    /// </summary>
    [AvaloniaFact]
    public void ReportsPlayingOnlyOnceAudioFlows()
    {
        var player = new Player(new FakeEngine(), Make.Api) { Autoplay = false };
        var remote = new RemoteControl(player);
        var hub = new FakeHub { Snapshot = Snapshot(Devices(), null) };
        Run(remote.Connect(hub, Me));
        player.Play([new QueueItem(Make.Track("One"), null)]);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (hub.States.Count == 0 && clock.Elapsed < TimeSpan.FromSeconds(5)) Dispatcher.UIThread.RunJobs();
        Assert.False(hub.States[^1].IsPlaying);

        player.Handle(new EngineEvent.FileLoaded());
        player.Handle(new EngineEvent.TimePos(0.4));
        var before = hub.States.Count;
        while (hub.States.Count == before && clock.Elapsed < TimeSpan.FromSeconds(5)) Dispatcher.UIThread.RunJobs();
        Assert.True(hub.States[^1].IsPlaying);
        Assert.Equal(400, hub.States[^1].PositionMs);
    }

    /// <summary>Idle mpv reports pause=no: with nothing loaded the player is paused and never claims to play.</summary>
    [AvaloniaFact]
    public void AnIdlePlayerReportsNothingPlayingAndPlayStartsIt()
    {
        var player = new Player(new FakeEngine(), Make.Api) { Autoplay = false };
        var remote = new RemoteControl(player);
        var hub = new FakeHub { Snapshot = Snapshot(Devices(), null) };
        Run(remote.Connect(hub, Me));
        player.Handle(new EngineEvent.Idle(true));
        player.Handle(new EngineEvent.Pause(false));
        Dispatcher.UIThread.RunJobs();
        Assert.True(player.Paused);
        Assert.False(player.Playing);
        Assert.DoesNotContain(hub.States, st => st.IsPlaying);

        PlayFromHere(player, hub);
        Run(remote.Disconnect());
    }

    /// <summary>
    /// Signing in while another device plays, with idle mpv saying pause=no, claimed playback
    /// and the server wiped that device's queue. This computer reports nothing playing and no queue, and shows the phone.
    /// </summary>
    [AvaloniaFact]
    public void SigningInWhileAnotherDevicePlaysClaimsNothing()
    {
        var player = new Player(new FakeEngine(), Make.Api) { Autoplay = false };
        var remote = new RemoteControl(player);
        var items = new[] { "One", "Two" }.Select(t => new QueueItem(Make.Track(t), null)).ToList();
        var hub = new FakeHub { Snapshot = Snapshot(Devices(Phone), State(5, Phone, items[1].Id, playing: true, positionMs: 30_000), Queue(items)) };
        // mpv starts before the hub connects: idle, then pause=no.
        player.Handle(new EngineEvent.Idle(true));
        player.Handle(new EngineEvent.Pause(false));
        Run(remote.Connect(hub, Me));
        Dispatcher.UIThread.RunJobs();
        Assert.DoesNotContain(hub.States, st => st.IsPlaying);
        Assert.Empty(hub.Queues);
        Assert.Empty(hub.Transfers);
        Assert.True(remote.IsElsewhere);
        Assert.Equal(["One", "Two"], player.Queue.Select(q => q.Track.Title));
        Run(remote.Disconnect());
    }

    /// <summary>After a restart the server still has this device playing (nothing is loaded): the player corrects it and Play works.</summary>
    [AvaloniaFact]
    public void APhantomPlayingStateFromTheLastRunIsCorrectedAndPlayStartsIt()
    {
        var player = new Player(new FakeEngine(), Make.Api) { Autoplay = false };
        var remote = new RemoteControl(player);
        var hub = new FakeHub { Snapshot = Snapshot(Devices(Me), State(7, Me, null, playing: true, positionMs: 10_000)) };
        Run(remote.Connect(hub, Me));
        Until(() => hub.States.Count > 0);
        Assert.False(hub.States[^1].IsPlaying);
        Assert.Null(hub.States[^1].CurrentItemId);
        Assert.Null(player.Current);
        Assert.True(player.Paused);
        Assert.False(remote.IsElsewhere);

        PlayFromHere(player, hub);
        Run(remote.Disconnect());
    }

    /// <summary>A crash left this device playing with a queue on the server: it comes back paused at that point, the queue kept, and Play resumes there.</summary>
    [AvaloniaFact]
    public void TheLastRunsQueueIsKeptPausedAndPlayResumesIt()
    {
        var engine = new FakeEngine();
        var player = new Player(engine, Make.Api) { Autoplay = false };
        var remote = new RemoteControl(player);
        var items = new[] { "One", "Two" }.Select(t => new QueueItem(Make.Track(t), null)).ToList();
        var hub = new FakeHub { Snapshot = Snapshot(Devices(Me), State(7, Me, items[1].Id, playing: true, positionMs: 42_000), Queue(items)) };
        Run(remote.Connect(hub, Me));
        Until(() => hub.States.Count > 0);
        Assert.Equal(items.Select(i => i.Id), player.Queue.Select(q => q.Id));
        Assert.Equal(items[1].Id, player.Current!.Id);
        Assert.True(player.Paused);
        Assert.InRange(player.Position, 42, 42.5);
        Assert.False(remote.IsElsewhere);
        // Says paused, keeps the item, and doesn't replace the server's queue.
        Assert.False(hub.States[^1].IsPlaying);
        Assert.Equal(items[1].Id, hub.States[^1].CurrentItemId);
        Assert.Empty(hub.Queues);

        player.Toggle();
        Assert.Equal(items[1].Id, player.Current!.Id);
        Until(() => engine.Calls.Any(c => c.StartsWith("replace")));
        player.Handle(new EngineEvent.FileLoaded());
        Assert.Contains("seek 42", engine.Calls.Select(c => c.Split('.')[0]));
        Run(remote.Disconnect());
    }

    private static void PlayFromHere(Player player, FakeHub hub)
    {
        player.Play([new QueueItem(Make.Track("One"), null)]);
        player.Handle(new EngineEvent.FileLoaded());
        player.Handle(new EngineEvent.TimePos(0.4));
        Assert.True(player.Playing);
        Until(() => hub.States.Count > 0 && hub.States[^1].IsPlaying && hub.States[^1].CurrentItemId == player.Current!.Id);
    }

    // MARK: the playing device's volume

    /// <summary>Connected, with the browser playing at 20%, and a fake clock for the slider's hold.</summary>
    private static Setup BrowserPlaying(FakeTimeProvider time)
    {
        var engine = new FakeEngine { LoadsFiles = true };
        var player = new Player(engine, Make.Api, time) { Autoplay = false };
        _ = player.Run();
        var items = new[] { "One", "Two", "Three" }.Select(t => new QueueItem(Make.Track(t), null)).ToList();
        var hub = new FakeHub { Snapshot = Snapshot(Devices(Browser), State(5, Browser, items[1].Id, playing: true, positionMs: 30_000, volume: 0.2), Queue(items)) };
        var remote = new RemoteControl(player) { Notify = _ => { } };
        Run(remote.Connect(hub, Me));
        return new Setup(player, remote, hub, [], items, engine);
    }

    /// <summary>The browser reports its state with this volume.</summary>
    private static void Report(Setup s, long revision, double volume)
    {
        s.Hub.Events!.StateChanged(State(revision, Browser, s.Items[1].Id, playing: true, positionMs: 30_000, volume: volume));
        Dispatcher.UIThread.RunJobs();
    }

    private static void Advance(FakeTimeProvider time, int ms)
    {
        time.Advance(TimeSpan.FromMilliseconds(ms));
        Dispatcher.UIThread.RunJobs();
    }

    private static List<double?> VolumesSent(Setup s) =>
        s.Hub.Commands.Where(c => c.Kind == PlaybackCommandKind.SetVolume).Select(c => c.Volume).ToList();

    [AvaloniaFact]
    public void AReportFromBeforeADragDoesNotMoveTheSliderBack()
    {
        var time = new FakeTimeProvider();
        var s = BrowserPlaying(time);
        try
        {
            Assert.Equal(20, s.Player.Volume);
            foreach (var v in new[] { 30.0, 40, 50, 60 }) s.Player.Volume = v;
            // The first at once, the last once 150 ms have passed.
            Until(() => VolumesSent(s).Count == 1);
            Advance(time, 150);
            Until(() => VolumesSent(s).Count == 2);
            Assert.Equal([0.3, 0.6], VolumesSent(s).Select(v => Math.Round(v!.Value, 2)));

            // A report sent before the last step landed.
            Report(s, 6, 0.3);
            Assert.Equal(60, s.Player.Volume);
            Advance(time, 500);
            Assert.Equal(60, s.Player.Volume);
            // The browser took it.
            Report(s, 7, 0.6);
            Advance(time, 1000);
            Assert.Equal(60, s.Player.Volume, 3);

            // A second drag: the first one's wait ends during it and doesn't end its hold.
            s.Player.Volume = 30;
            Advance(time, 800);
            s.Player.Volume = 40;
            Advance(time, 300);
            Report(s, 8, 0.3);
            Assert.Equal(40, s.Player.Volume);
            Report(s, 9, 0.4);
            Advance(time, 1000);
            Assert.Equal(40, s.Player.Volume, 3);
        }
        finally
        {
            Done(s);
        }
    }

    [AvaloniaFact]
    public void ADragSendsAtMostOneVolumeEvery150MsAndTheLastOne()
    {
        var time = new FakeTimeProvider();
        var s = BrowserPlaying(time);
        try
        {
            // A drag: a move every 10 ms for 200 ms, from 21% to 40%.
            var sentAt = new List<int>();
            for (var i = 1; i <= 20; i++)
            {
                s.Player.Volume = 20 + i;
                var before = VolumesSent(s).Count;
                Advance(time, 10);
                if (VolumesSent(s).Count > before) sentAt.Add(i * 10);
                if (i == 1) Assert.Single(VolumesSent(s)); // the first move goes out at once
            }
            Advance(time, 150);
            var sent = VolumesSent(s).Select(v => Math.Round(v!.Value, 2)).ToList();
            Assert.Equal(0.21, sent[0]);
            Assert.Equal(0.4, sent[^1]);
            Assert.InRange(sent.Count, 2, 3);
            Assert.All(sentAt.Zip(sentAt.Skip(1)), p => Assert.True(p.Second - p.First >= 150, $"sent {p.First} and {p.Second} ms"));

            // Resting: nothing more goes out.
            Advance(time, 1000);
            Assert.Equal(sent.Count, VolumesSent(s).Count);
        }
        finally
        {
            Done(s);
        }
    }

    [AvaloniaFact]
    public void LeavingPlayOnDropsAWaitingVolume()
    {
        var time = new FakeTimeProvider();
        var s = BrowserPlaying(time);
        try
        {
            s.Player.Volume = 30;
            s.Player.Volume = 35;
            Assert.Single(VolumesSent(s));
            s.Player.Reset();
            Advance(time, 200);
            Assert.Single(VolumesSent(s));
        }
        finally
        {
            Done(s);
        }
    }

    [AvaloniaFact]
    public void WithNoAnswerTheSliderShowsThePlayersVolumeAfterOneSecond()
    {
        var time = new FakeTimeProvider();
        var s = BrowserPlaying(time);
        try
        {
            s.Player.Volume = 90;
            Until(() => VolumesSent(s).Count == 1);
            Advance(time, 999);
            Assert.Equal(90, s.Player.Volume);
            Advance(time, 1);
            Assert.Equal(20, s.Player.Volume, 3);
            Assert.Single(VolumesSent(s)); // showing the reported volume sends nothing
        }
        finally
        {
            Done(s);
        }
    }

    [AvaloniaFact]
    public void MirroringLeavesThisComputersOwnVolume()
    {
        var time = new FakeTimeProvider();
        var s = BrowserPlaying(time);
        var saved = new List<double>();
        s.Player.VolumeSet = saved.Add;
        try
        {
            Assert.Equal(20, s.Player.Volume, 3);
            s.Player.Volume = 50;
            Report(s, 6, 0.5);
            Advance(time, 1000);
            Assert.Empty(saved);
            Assert.DoesNotContain(s.Engine!.Calls, c => c is "volume 20" or "volume 50");

            // Signed out: this computer's own volume shows again.
            s.Player.Reset();
            Assert.Equal(100, s.Player.Volume);
            Assert.Empty(saved);
        }
        finally
        {
            Done(s);
        }
    }

    [AvaloniaFact]
    public void MuteShowsOnBothSides()
    {
        var time = new FakeTimeProvider();
        var s = BrowserPlaying(time);
        try
        {
            Report(s, 6, 0);
            Assert.Equal(0, s.Player.Volume);
            Report(s, 7, 0.4);
            Assert.Equal(40, s.Player.Volume, 3);
            s.Player.Volume = 0; // the mute button
            Until(() => VolumesSent(s).Count == 1);
            Assert.Equal(0, VolumesSent(s)[0]);
        }
        finally
        {
            Done(s);
        }
    }
}
