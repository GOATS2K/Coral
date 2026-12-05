using Avalonia.Input;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Tests;

/// <summary>Windows QA: Space toggles playback (never re-activates a row) and the media keys drive the player.</summary>
public class KeyTests
{
    private readonly FakeEngine _engine = new();
    private readonly Player _player;
    private readonly ShellViewModel _shell;

    public KeyTests()
    {
        _player = new Player(_engine, () => _shell?.Api) { Autoplay = false };
        _shell = new ShellViewModel(_player, new SessionStore(Path.Combine(Path.GetTempPath(), "coral-key-tests", Guid.NewGuid().ToString("N"))), null)
        {
            Api = Make.Api(),
        };
        _player.Play([new QueueItem(Make.Track("A"), null), new QueueItem(Make.Track("B"), null)]);
        _player.Handle(new EngineEvent.FileLoaded());
        _player.Handle(new EngineEvent.Idle(false));
        _engine.Calls.Clear();
    }

    [Fact]
    public void SpaceTogglesPlaybackUnlessTypingOrADialogIsUp()
    {
        Assert.True(_shell.HandleKey(Key.Space, KeyModifiers.None, textBoxFocused: false));
        Assert.Equal(["pause"], _engine.Calls);

        Assert.False(_shell.HandleKey(Key.Space, KeyModifiers.None, textBoxFocused: true));
        _shell.Modal = new object();
        Assert.False(_shell.HandleKey(Key.Space, KeyModifiers.None, textBoxFocused: false));
        _shell.Modal = null;
        Assert.False(_shell.HandleKey(Key.Space, KeyModifiers.Shift, textBoxFocused: false));
        Assert.False(_shell.HandleKey(Key.Enter, KeyModifiers.None, textBoxFocused: false));
        Assert.Equal(["pause"], _engine.Calls);
    }

    [Fact]
    public void MediaKeysPlayPauseSkipAndGoBack()
    {
        Assert.True(_shell.HandleKey(Key.MediaPlayPause, KeyModifiers.None, textBoxFocused: true));
        Assert.True(_shell.HandleKey(Key.MediaNextTrack, KeyModifiers.None, textBoxFocused: false));
        Assert.Equal("B", _player.Current?.Track.Title);
        Assert.True(_shell.HandleKey(Key.MediaPreviousTrack, KeyModifiers.None, textBoxFocused: false));
        Assert.Equal("A", _player.Current?.Track.Title);
    }
}
