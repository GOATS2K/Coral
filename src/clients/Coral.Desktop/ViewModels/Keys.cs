using Avalonia.Input;

namespace Coral.Desktop.ViewModels;

public sealed partial class ShellViewModel
{
    /// <summary>
    /// App-wide playback keys. Space toggles play/pause unless a text box has focus or a dialog is up (there it presses
    /// the focused button), so it never re-activates the last focused row (Enter does that). The media keys work
    /// while the window has focus; the OS routes them here too when no system media session takes them.
    /// </summary>
    public bool HandleKey(Key key, KeyModifiers modifiers, bool textBoxFocused)
    {
        if (modifiers != KeyModifiers.None) return false;
        switch (key)
        {
            case Key.Space when !textBoxFocused && Modal is null:
            case Key.MediaPlayPause:
                Player.Toggle();
                return true;
            case Key.MediaNextTrack:
                Player.Next();
                return true;
            case Key.MediaPreviousTrack:
                Player.Previous();
                return true;
            case Key.MediaStop:
                Player.SetPaused(true);
                return true;
            default:
                return false;
        }
    }
}
