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
        this.FindControl<Button>("UpNextButton")!.Click += (_, _) => shell()?.ToggleNowPlayingCommand.Execute(null);
        this.FindControl<Button>("MiniButton")!.Click += (_, _) => (TopLevel.GetTopLevel(this) as MainWindow)?.OpenMiniPlayer();
        this.FindControl<TextBlock>("ArtistLink")!.PointerPressed += (_, _) => shell()?.OpenPlayingArtistCommand.Execute(null);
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
