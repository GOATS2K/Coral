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
            case Key.BrowserBack:
                SideButton(back: true);
                return true;
            case Key.BrowserForward:
                SideButton(back: false);
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// The mouse's back and forward buttons (and the browser keys): one step through history, as the top bar's
    /// buttons. Nothing while signed out (the sign-in page), while setup shows (step 2 is signed in), or while a
    /// dialog is up.
    /// </summary>
    public void SideButton(bool back)
    {
        if (!IsSignedIn || IsSettingUp || ShowsWelcome || Modal is not null) return;
        if (back) GoBack();
        else GoForward();
    }
}
