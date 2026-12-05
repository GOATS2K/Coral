using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

public partial class PlayerBar : UserControl
{
    private double _unmuted = 70;

    public PlayerBar()
    {
        AvaloniaXamlLoader.Load(this);
        var shell = () => DataContext as ShellViewModel;
        // W8: picking a device closes the menu.
        var playOn = this.FindControl<Button>("PlayOnButton")!;
        if (playOn.Flyout is Flyout { Content: Control menu } flyout)
        {
            menu.AddHandler(Button.ClickEvent, (_, _) => flyout.Hide());
            DataContextChanged += (_, _) =>
            {
                if (shell() is { } s) s.PlayOn.MenuClosing += flyout.Hide;
            };
        }
        this.FindControl<Button>("UpNextButton")!.Click += (_, _) => shell()?.ToggleNowPlayingCommand.Execute(null);
        this.FindControl<Button>("MiniButton")!.Click += (_, _) => (TopLevel.GetTopLevel(this) as MainWindow)?.OpenMiniPlayer();
        // W12: ··· opens the player bar menu above the bar, left edges at the bar's padding, 8px clear of it.
        this.FindControl<Button>("MoreButton")!.Click += (_, _) =>
        {
            if (shell() is not { } s || s.MenuFor(s.NowPlaying) is not { } menu) return;
            var bar = this.FindControl<Border>("Bar")!;
            MenuHost.Show(bar, menu, atPointer: false, width: 300, owner: this.FindControl<Button>("MoreButton"), above: new Vector(bar.Padding.Left, 8));
        };
        this.FindControl<Button>("MuteButton")!.Click += (_, _) =>
        {
            if (shell()?.Player is not { } p) return;
            if (p.Volume > 0)
            {
                _unmuted = p.Volume;
                p.Volume = 0;
            }
            else
            {
                p.Volume = _unmuted;
            }
        };
    }
}
