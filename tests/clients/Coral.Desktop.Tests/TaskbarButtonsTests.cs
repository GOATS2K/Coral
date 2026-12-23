using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Coral.Desktop.Playback;
using Coral.Desktop.Theme;

namespace Coral.Desktop.Tests;

/// <summary>Windows: the buttons under Coral's preview in the taskbar show the Player's state and drive the Player.</summary>
[Collection(nameof(ConsoleError))]
public class TaskbarButtonsTests
{
    private sealed class FakeTaskbar : ITaskbar
    {
        public List<string> Calls { get; } = [];
        public IReadOnlyList<TaskbarButton> Shown { get; private set; } = [];
        public bool Fails { get; set; }
        public bool Disposed { get; private set; }

        public void Add(IReadOnlyList<TaskbarButton> buttons) => Set("add", buttons);
        public void Update(IReadOnlyList<TaskbarButton> buttons) => Set("update", buttons);
        public void Dispose() => Disposed = true;

        private void Set(string call, IReadOnlyList<TaskbarButton> buttons)
        {
            Calls.Add(call);
            if (Fails) throw new InvalidOperationException("no taskbar");
            Shown = buttons;
        }
    }

    private readonly FakeEngine _engine = new();
    private readonly Player _player;
    private readonly FakeTaskbar _taskbar = new();
    private readonly TaskbarButtons _buttons;

    public TaskbarButtonsTests()
    {
        _player = new Player(_engine, () => Make.Api()) { Autoplay = false };
        _buttons = new TaskbarButtons(_player, _taskbar);
    }

    private void PlayTwo()
    {
        _player.Play([new QueueItem(Make.Track("A"), null), new QueueItem(Make.Track("B"), null)]);
        _player.Handle(new EngineEvent.FileLoaded());
        _player.Handle(new EngineEvent.Idle(false));
        _player.Handle(new EngineEvent.Pause(false));
    }

    [Fact]
    public void NothingIsSentBeforeTheTaskbarButtonExists()
    {
        PlayTwo();
        Assert.Empty(_taskbar.Calls);
        _buttons.Created();
        Assert.Equal(["add"], _taskbar.Calls);
        Assert.Equal(["Previous track", "Pause", "Next track"], _taskbar.Shown.Select(b => b.Tip));
        Assert.All(_taskbar.Shown, b => Assert.True(b.Enabled));
    }

    [Fact]
    public void TheyAreGreyUntilSomethingIsLoadedThenFollowThePlayer()
    {
        _buttons.Created();
        Assert.All(_taskbar.Shown, b => Assert.False(b.Enabled));
        PlayTwo();
        Assert.All(_taskbar.Shown, b => Assert.True(b.Enabled));
        Assert.Equal(new TaskbarButton(TaskbarButtons.PlayPause, Icons.Pause, "Pause", true), _taskbar.Shown[1]);
        _player.SetPaused(true);
        _player.Handle(new EngineEvent.Pause(true));
        Assert.Equal(new TaskbarButton(TaskbarButtons.PlayPause, Icons.Play, "Play", true), _taskbar.Shown[1]);
        // Added once, then only changed.
        Assert.Equal("add", _taskbar.Calls[0]);
        Assert.DoesNotContain("add", _taskbar.Calls.Skip(1));
    }

    [Fact]
    public void NoChangeSendsNothing()
    {
        PlayTwo();
        _buttons.Created();
        _player.Next();
        _player.Handle(new EngineEvent.TimePos(5));
        Assert.Equal(["add"], _taskbar.Calls);
    }

    /// <summary>Explorer restarted, or the window came back from the mini player: a new taskbar button, so add again.</summary>
    [Fact]
    public void ANewTaskbarButtonGetsThemAgain()
    {
        _buttons.Created();
        PlayTwo();
        _taskbar.Calls.Clear();
        _buttons.Created();
        Assert.Equal(["add"], _taskbar.Calls);
        Assert.Equal("Pause", _taskbar.Shown[1].Tip);
    }

    [Fact]
    public void ClicksDriveThePlayer()
    {
        PlayTwo();
        _buttons.Created();
        _buttons.Clicked(TaskbarButtons.Next);
        Assert.Equal("B", _player.Current?.Track.Title);
        _buttons.Clicked(TaskbarButtons.Previous);
        Assert.Equal("A", _player.Current?.Track.Title);
        _player.Handle(new EngineEvent.FileLoaded());
        _player.Handle(new EngineEvent.Pause(false));
        _engine.Calls.Clear();
        _buttons.Clicked(TaskbarButtons.PlayPause);
        Assert.Equal(["pause"], _engine.Calls);
    }

    [Fact]
    public void AFailureIsLoggedOnceAndTheMusicGoesOn()
    {
        var error = Console.Error;
        var log = new StringWriter();
        Console.SetError(log);
        try
        {
            _taskbar.Fails = true;
            _buttons.Created();
            _buttons.Created();
            PlayTwo();
            Assert.False(_player.Paused);
            Assert.Single(log.ToString().Split('\n'), l => l.Contains("taskbar buttons"));
            // The next taskbar button works again.
            _taskbar.Fails = false;
            _buttons.Created();
            Assert.Equal("Pause", _taskbar.Shown[1].Tip);
        }
        finally
        {
            Console.SetError(error);
        }
    }

    [Fact]
    public void AfterDisposeItNoLongerListens()
    {
        _buttons.Created();
        _buttons.Dispose();
        PlayTwo();
        Assert.Equal(["add"], _taskbar.Calls);
        Assert.True(_taskbar.Disposed);
    }

#pragma warning disable CA1416 // Pixels only draws, on any OS
    [AvaloniaFact]
    public void ThePicturesHaveOneColourAndTheGlyphsShape()
    {
        var pixels = WindowsTaskbar.Pixels(Icons.Pause, 32, Colors.White);
        Assert.Equal(32 * 32 * 4, pixels.Length);
        Assert.Equal(0, pixels[3]); // the corner is see-through
        Assert.Equal(255, pixels[(16 * 32 + 10) * 4 + 3]); // a bar of the pause glyph
        Assert.Equal(0, pixels[(16 * 32 + 16) * 4 + 3]); // between the bars
        Assert.All(pixels.Where((_, i) => i % 4 != 3), c => Assert.Equal(255, c));
    }
#pragma warning restore CA1416
}
