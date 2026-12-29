using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.Views;
using Coral.Desktop.Views.Controls;
using Coral.Desktop.ViewModels;
using Microsoft.Extensions.Time.Testing;

namespace Coral.Desktop.Tests;

/// <summary>
/// The player bar's volume slider changes the sound while it is dragged, and with the mouse wheel. The position bar
/// still seeks once, when the user lets go.
/// </summary>
[Collection(nameof(Snapshots))]
public class VolumeSliderTests
{
    private sealed record Ui(ViewShell Shell, MainWindow Window, FakeEngine Engine, Bar Volume, Bar Position)
    {
        /// <summary>A point on the bar, <paramref name="share"/> (0...1) of the way along it, in window coordinates.</summary>
        public Point At(Bar bar, double share) =>
            bar.TranslatePoint(new Point(bar.Bounds.Width * share, bar.Bounds.Height / 2), Window)!.Value;

        public List<string> Calls(string kind) => Engine.Calls.Where(c => c.StartsWith(kind + " ")).ToList();
    }

    private static async Task<Ui> Open(PreferencesStore? preferences = null, TimeProvider? time = null)
    {
        var engine = new FakeEngine();
        var shell = await ViewShell.Create(engine: engine, name: "volume-slider", preferences: preferences, time: time);
        var window = shell.Window();
        shell.Shell.Play([Make.Track("Need U", seconds: 200)], 0, null);
        shell.Player.Handle(new EngineEvent.Duration(200));
        Dispatcher.UIThread.RunJobs();
        var bars = window.GetVisualDescendants().OfType<PlayerBar>().Single().GetVisualDescendants().OfType<Bar>().ToList();
        var volume = bars.Single(b => b.Name == "VolumeSlider");
        var position = bars.Single(b => b.Name != "VolumeSlider");
        return new Ui(shell, window, engine, volume, position);
    }

    private static void Drag(Ui ui, Bar bar, double from, double to, Action<double>? atEachMove = null)
    {
        ui.Window.MouseMove(ui.At(bar, from));
        ui.Window.MouseDown(ui.At(bar, from), MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        atEachMove?.Invoke(from);
        for (var i = 1; i <= 4; i++)
        {
            var share = from + (to - from) * i / 4;
            ui.Window.MouseMove(ui.At(bar, share));
            Dispatcher.UIThread.RunJobs();
            atEachMove?.Invoke(share);
        }
        ui.Window.MouseUp(ui.At(bar, to), MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Advance(FakeTimeProvider time, TimeSpan by)
    {
        time.Advance(by);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public async Task TheSoundFollowsADrag()
    {
        var ui = await Open();
        try
        {
            Drag(ui, ui.Volume, 0.9, 0.2, share =>
            {
                Assert.Equal(share * 100, ui.Shell.Player.Volume, 0.5);
                Assert.Equal(share * 100, double.Parse(ui.Calls("volume")[^1].Split(' ')[1]), 0.5);
            });
            Assert.Equal(20, ui.Shell.Player.Volume, 0.5);
            // 100 at the start, then the press and four moves; the release lands where the last move did.
            Assert.Equal(6, ui.Calls("volume").Count);
        }
        finally
        {
            ui.Window.Close();
        }
    }

    [AvaloniaFact]
    public async Task TheWheelMovesTheVolume()
    {
        var ui = await Open();
        try
        {
            ui.Shell.Player.Volume = 50;
            var at = ui.At(ui.Volume, 0.5);
            ui.Window.MouseMove(at);
            ui.Window.MouseWheel(at, new Vector(0, 1));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(55, ui.Shell.Player.Volume, 3);
            ui.Window.MouseWheel(at, new Vector(0, -2));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(45, ui.Shell.Player.Volume, 3);
            for (var i = 0; i < 30; i++) ui.Window.MouseWheel(at, new Vector(0, 1));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(100, ui.Shell.Player.Volume, 3);
            for (var i = 0; i < 30; i++) ui.Window.MouseWheel(at, new Vector(0, -1));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(0, ui.Shell.Player.Volume, 3);
        }
        finally
        {
            ui.Window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ThePositionBarSeeksOnceWhenLetGo()
    {
        var ui = await Open();
        try
        {
            Drag(ui, ui.Position, 0.1, 0.6, _ => Assert.Empty(ui.Calls("seek")));
            var seek = Assert.Single(ui.Calls("seek"));
            Assert.Equal(120, double.Parse(seek.Split(' ')[1]), 1);

            ui.Window.MouseWheel(ui.At(ui.Position, 0.5), new Vector(0, 1));
            Dispatcher.UIThread.RunJobs();
            Assert.Single(ui.Calls("seek"));
        }
        finally
        {
            ui.Window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ArrowKeysStillStep()
    {
        var ui = await Open();
        try
        {
            ui.Shell.Player.Volume = 50;
            ui.Volume.Focus();
            ui.Window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(55, ui.Shell.Player.Volume, 3);

            ui.Position.Focus();
            ui.Window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
            Dispatcher.UIThread.RunJobs();
            Assert.Single(ui.Calls("seek"));
        }
        finally
        {
            ui.Window.Close();
        }
    }

    [AvaloniaFact]
    public async Task TheVolumeIsSavedOnceTheSliderRests()
    {
        var folder = Path.Combine(TestTemp.Root, "coral-volume-prefs", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var store = new PreferencesStore(folder);
        var time = new FakeTimeProvider();
        var ui = await Open(store, time);
        try
        {
            var file = Path.Combine(folder, "prefs.json");
            var step = ShellViewModel.VolumeSaveDelay / 2;
            Drag(ui, ui.Volume, 0.9, 0.3, _ =>
            {
                Advance(time, step);
                Assert.False(File.Exists(file), "saved during the drag");
            });

            Assert.Null(store.Load().Volume);
            Advance(time, ShellViewModel.VolumeSaveDelay);
            Assert.Equal(30, store.Load().Volume!.Value, 0.5);
        }
        finally
        {
            ui.Window.Close();
        }
    }
}
