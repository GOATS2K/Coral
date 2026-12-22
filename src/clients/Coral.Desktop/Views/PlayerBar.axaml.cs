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
        // Picking a device closes the menu.
        var playOn = this.FindControl<Button>("PlayOnButton")!;
        if (playOn.Flyout is Flyout { Content: Control menu } flyout)
        {
            // A click on the button while its menu is open reaches the button (Avalonia's Button closes its open flyout on
            // press), not the light-dismiss layer, which swallowed it and left the next click dead.
            flyout.OverlayInputPassThroughElement = playOn;
            // Closed by the pick itself, after it ran (RemoteControl.RowPicked), not on the row's Click.
            DataContextChanged += (_, _) =>
            {
                if (shell() is not { } s) return;
                s.PlayOn.MenuClosing += flyout.Hide;
                s.PlayOn.RowPicked += flyout.Hide;
            };
        }
        this.FindControl<Button>("UpNextButton")!.Click += (_, _) => shell()?.ToggleNowPlayingCommand.Execute(null);
        // The title's tooltip shows at once on keyboard focus and goes on blur or click.
        var title = this.FindControl<Button>("TitleButton")!;
        title.GotFocus += (_, e) =>
        {
            if (e.NavigationMethod == Avalonia.Input.NavigationMethod.Tab && ToolTip.GetTip(title) is not null) ToolTip.SetIsOpen(title, true);
        };
        title.LostFocus += (_, _) => ToolTip.SetIsOpen(title, false);
        title.Click += (_, _) => ToolTip.SetIsOpen(title, false);
        this.FindControl<Button>("MiniButton")!.Click += (_, _) => (TopLevel.GetTopLevel(this) as MainWindow)?.OpenMiniPlayer();
        // ··· opens the player bar menu above the bar, left edges at the bar's padding, 8px clear of it.
        this.FindControl<Button>("MoreButton")!.Click += (_, _) =>
        {
            if (shell() is not { } s || s.MenuFor(s.NowPlaying) is not { } menu) return;
            // Right-aligned to the ···, kept 8px from the window edge; 8px above the bar.
            var bar = this.FindControl<Border>("Bar")!;
            var more = this.FindControl<Button>("MoreButton")!;
            var right = more.TranslatePoint(new Point(more.Bounds.Width, 0), bar)?.X ?? bar.Padding.Left + 300;
            MenuHost.Show(bar, menu, atPointer: false, width: 300, owner: more, above: new Vector(Math.Max(8, right - 300), 8));
        };
        this.FindControl<Button>("MuteButton")!.Click += (_, _) => ToggleMute();
        this.FindControl<Button>("PanelMuteButton")!.Click += (_, _) => ToggleMute();
        // Tablet: left 240, centre 360, right 240, so Play stays in the window's centre; volume moves to its button.
        DataContextChanged += (_, _) =>
        {
            if (shell() is not { } s) return;
            ApplyTablet(s.Tablet);
            s.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ShellViewModel.Tablet)) ApplyTablet(s.Tablet);
            };
        };

        void ToggleMute()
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
        }
    }

    private void ApplyTablet(bool tablet)
    {
        var columns = this.FindControl<Avalonia.Controls.Grid>("Groups")!.ColumnDefinitions;
        columns[0].Width = new GridLength(tablet ? 240 : 300);
        columns[2].MaxWidth = tablet ? 360 : 520;
        columns[4].Width = new GridLength(tablet ? 240 : 300);
    }

    private ShellViewModel? shell() => DataContext as ShellViewModel;
}
