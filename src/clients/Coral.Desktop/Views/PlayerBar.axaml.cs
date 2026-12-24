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
                if (Shell() is not { } s) return;
                s.PlayOn.MenuClosing += flyout.Hide;
                s.PlayOn.RowPicked += flyout.Hide;
            };
        }
        this.FindControl<Controls.Bar>("SeekBar")!.NameAt = at => Shell()?.NowPlaying.TuneAt(at);
        this.FindControl<Button>("UpNextButton")!.Click += (_, _) => Shell()?.ToggleNowPlayingCommand.Execute(null);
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
            if (Shell() is not { } s || s.MenuFor(s.NowPlaying) is not { } menu) return;
            // Right-aligned to the ···, kept 8px from the window edge; 8px above the bar.
            var bar = this.FindControl<Border>("Bar")!;
            var more = this.FindControl<Button>("MoreButton")!;
            var right = more.TranslatePoint(new Point(more.Bounds.Width, 0), bar)?.X ?? bar.Padding.Left + 300;
            MenuHost.Show(bar, menu, atPointer: false, width: 300, owner: more, above: new Vector(Math.Max(8, right - 300), 8));
        };
        this.FindControl<Button>("MuteButton")!.Click += (_, _) => ToggleMute();
        SizeChanged += (_, _) => Fit();
        DataContextChanged += (_, _) =>
        {
            if (Shell() is not { } s) return;
            Fit();
            s.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ShellViewModel.Tablet)) Fit();
            };
        };

        void ToggleMute()
        {
            if (Shell()?.Player is not { } p) return;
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

    /// <summary>
    /// Room for everything down to the smallest window (768): the volume slider always shows. Under 848 the buttons
    /// move closer together.
    /// </summary>
    private void Fit()
    {
        var tablet = Shell()?.Tablet ?? false;
        var tight = tablet && Bounds.Width < 848;
        var groups = this.FindControl<Controls.CentredRow>("Groups")!;
        groups.Side = tight ? 252 : tablet ? 268 : 300;
        groups.Middle = tablet ? 360 : 520;
        this.FindControl<StackPanel>("Tools")!.Spacing = tight ? 0 : 4;
        this.FindControl<StackPanel>("Buttons")!.Spacing = tight ? 12 : 24;
    }

    private ShellViewModel? Shell() => DataContext as ShellViewModel;
}
