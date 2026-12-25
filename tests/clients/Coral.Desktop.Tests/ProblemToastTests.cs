using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Tests;

/// <summary>"Coral closed unexpectedly" and the settings toast: they stay until music plays on this computer.</summary>
[Collection(nameof(Snapshots))]
public class ProblemToastTests
{
    private static readonly Guid Me = Guid.NewGuid(), Phone = Guid.NewGuid();
    private static readonly List<QueueItem> Items = [new(Make.Track("One"), null), new(Make.Track("Two"), null)];

    public static TheoryData<bool> Both => [true, false];

    private static ToastViewModel Toast(bool closed) => closed ? Problems.ClosedToast(() => { }) : Problems.SettingsToast(() => { });

    /// <summary>The shell with the player's events read, as the app does, and the toast of the start.</summary>
    private static async Task<ViewShell> Start(ToastViewModel toast)
    {
        var ui = await ViewShell.Create(engine: new FakeEngine { LoadsFiles = true }, name: "problem-toast");
        ui.Player.Run().Forget();
        ui.Shell.ShowToast(toast);
        return ui;
    }

    private static async Task Pump(int ms = 150)
    {
        for (var end = DateTime.UtcNow.AddMilliseconds(ms); DateTime.UtcNow < end; await Task.Delay(5)) Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaTheory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task An_active_phone_leaves_it(bool closed, bool playing)
    {
        var toast = Toast(closed);
        var ui = await Start(toast);
        var hub = new FakeHub
        {
            Snapshot = FakeHubData.Snapshot([FakeHubData.Device(Me, "Desk", PlaybackDeviceKind.Desktop), FakeHubData.Device(Phone, "Phone", PlaybackDeviceKind.Phone, active: true)],
                FakeHubData.State(5, Phone, Items[0].Id, playing), FakeHubData.Queue(Items)),
        };
        await ui.Shell.PlayOn.Connect(hub, Me);
        try
        {
            await Pump();
            Assert.True(ui.Shell.PlayOn.IsElsewhere);
            Assert.Equal(playing, ui.Player.Playing); // the player shows the phone's music
            Assert.Same(toast, ui.Shell.Toast);

            hub.Events!.StateChanged(FakeHubData.State(6, Phone, Items[1].Id, playing: true));
            await Pump();
            Assert.Same(toast, ui.Shell.Toast);
        }
        finally
        {
            await ui.Shell.PlayOn.Disconnect();
        }
    }

    [AvaloniaTheory, MemberData(nameof(Both))]
    public async Task Music_here_takes_it_away_with_no_hub(bool closed)
    {
        var toast = Toast(closed);
        var ui = await Start(toast);
        await Pump();
        Assert.Same(toast, ui.Shell.Toast);

        ui.Player.Play(Items);
        await Pump();
        Assert.False(ui.Shell.PlayOn.Connected);
        Assert.True(ui.Player.Playing);
        Assert.Null(ui.Shell.Toast);
    }

    /// <summary>The system's crash record can come 10 s after the start, when music plays already.</summary>
    [AvaloniaFact]
    public async Task Shown_while_music_plays_it_goes_by_itself()
    {
        var ui = await Start(Toast(closed: true));
        ui.Player.Play(Items);
        await Pump();
        var late = Toast(closed: true);
        ui.Shell.ShowToast(late);
        await Pump();
        Assert.Same(late, ui.Shell.Toast);
        await Pump((int)ShellViewModel.Lifetime(late).TotalMilliseconds + 200);
        Assert.Null(ui.Shell.Toast);
    }

    [AvaloniaFact]
    public async Task The_hub_still_takes_its_own_banner_away()
    {
        var ui = await Start(new ToastViewModel(null, "Phone went offline", null) { Sticky = true });
        ui.Shell.DismissBanner();
        Assert.Null(ui.Shell.Toast);
    }
}
