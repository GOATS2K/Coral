using System.ComponentModel;
using Avalonia.Controls;
using Coral.Desktop.Theme;

namespace Coral.Desktop.Playback;

/// <summary>One button under a window's preview in the taskbar.</summary>
public sealed record TaskbarButton(int Id, string Glyph, string Tip, bool Enabled);

/// <summary>The taskbar's side: <see cref="WindowsTaskbar"/>, or a fake in tests. Failures throw.</summary>
public interface ITaskbar : IDisposable
{
    /// <summary>Puts the buttons on the window's taskbar button. Windows allows it once per taskbar button.</summary>
    void Add(IReadOnlyList<TaskbarButton> buttons);

    /// <summary>Changes buttons that were added.</summary>
    void Update(IReadOnlyList<TaskbarButton> buttons);
}

/// <summary>
/// Windows: Previous, Play/Pause and Next under a window's preview in the taskbar. They show the player bar's state and
/// call the same Player methods, so they follow Play on too. Used on the UI thread.
/// </summary>
public sealed class TaskbarButtons : IDisposable
{
    public const int Previous = 1, PlayPause = 2, Next = 3;

    private readonly Player _player;
    private readonly ITaskbar _taskbar;
    private IReadOnlyList<TaskbarButton>? _shown;
    private bool _logged;

    public TaskbarButtons(Player player, ITaskbar taskbar)
    {
        _player = player;
        _taskbar = taskbar;
        _player.PropertyChanged += OnPlayerChanged;
        _player.QueueChanged += OnQueueChanged;
    }

    /// <summary>Adds the buttons to a window. Call it before the window first shows. Does nothing on macOS and Linux.</summary>
    public static void Attach(Window window, Player? player)
    {
        if (!OperatingSystem.IsWindows() || player is null) return;
        try
        {
            if (window.TryGetPlatformHandle() is not { HandleDescriptor: "HWND" } handle) return;
            var taskbar = new WindowsTaskbar(handle.Handle);
            var buttons = new TaskbarButtons(player, taskbar);
            WindowsTaskbar.Listen(window, buttons);
            window.Closed += (_, _) => buttons.Dispose();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[Coral] taskbar buttons unavailable: {e.GetType().Name}: {e.Message}");
        }
    }

    /// <summary>
    /// The window got a new taskbar button, with none of ours: it was shown (also again, after the mini player), or
    /// Explorer restarted.
    /// </summary>
    public void Created()
    {
        _shown = null;
        var buttons = Buttons();
        if (Try(() => _taskbar.Add(buttons))) _shown = buttons;
    }

    /// <summary>The scaling or Windows' light or dark mode changed: the same buttons with new pictures.</summary>
    public void Redraw()
    {
        if (_shown is { } shown) Try(() => _taskbar.Update(shown));
    }

    public void Clicked(int id)
    {
        if (_player.Current is null) return;
        switch (id)
        {
            case Previous: _player.Previous(); break;
            case PlayPause: _player.Toggle(); break;
            case Next: _player.Next(); break;
        }
    }

    private void OnPlayerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Player.Index) or nameof(Player.Paused)) Refresh();
    }

    private void OnQueueChanged(object? sender, EventArgs e) => Refresh();

    private void Refresh()
    {
        if (_shown is null) return; // not in the taskbar yet: Created shows the state of that moment
        var buttons = Buttons();
        if (buttons.SequenceEqual(_shown)) return;
        if (Try(() => _taskbar.Update(buttons))) _shown = buttons;
    }

    private IReadOnlyList<TaskbarButton> Buttons()
    {
        var on = _player.Current is not null;
        return
        [
            new(Previous, Icons.Previous, "Previous track", on),
            _player.Paused ? new(PlayPause, Icons.Play, "Play", on) : new(PlayPause, Icons.Pause, "Pause", on),
            new(Next, Icons.Next, "Next track", on),
        ];
    }

    /// <summary>The first failure is logged. The player goes on without the buttons.</summary>
    private bool Try(Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception e)
        {
            if (!_logged) Console.Error.WriteLine($"[Coral] taskbar buttons: {e.GetType().Name}: {e.Message}");
            _logged = true;
            return false;
        }
    }

    public void Dispose()
    {
        _player.PropertyChanged -= OnPlayerChanged;
        _player.QueueChanged -= OnQueueChanged;
        _shown = null;
        _taskbar.Dispose();
    }
}
