using System.ComponentModel;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Avalonia.Threading;
using Coral.Desktop.Theme;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

public partial class NowPlayingPanel : UserControl
{
    private readonly StackPanel _trackText;
    private readonly TextBlock _title, _artist;
    private NowPlayingViewModel? _vm;
    /// <summary>The queue entry whose title and artist are on screen.</summary>
    private Guid? _shown;
    private int _change;
    /// <summary>A fade is running; it sets the text itself when it swaps.</summary>
    private bool _fading;

    public NowPlayingPanel()
    {
        AvaloniaXamlLoader.Load(this);
        var shell = () => TopLevel.GetTopLevel(this)?.DataContext as ShellViewModel;
        this.FindControl<Button>("CloseButton")!.Click += (_, _) => { if (shell() is { } s) s.NowPlayingOpen = false; };
        this.FindControl<Button>("SeeAllButton")!.Click += (_, _) => shell()?.GoQueueCommand.Execute(null);
        _trackText = this.FindControl<StackPanel>("TrackText")!;
        _title = this.FindControl<TextBlock>("TitleText")!;
        _artist = this.FindControl<TextBlock>("ArtistText")!;
        // W12 Find similar tracks: bring More like this to the top of the panel once it has laid out.
        Action scroll = () => Dispatcher.UIThread.Post(ScrollToSimilar, DispatcherPriority.Background);
        AttachedToVisualTree += (_, _) => { if (shell() is { } s) s.SimilarRequested += scroll; };
        DetachedFromVisualTree += (_, _) => { if (shell() is { } s) s.SimilarRequested -= scroll; };
        DataContextChanged += (_, _) =>
        {
            if (_vm is not null) _vm.PropertyChanged -= OnVmChanged;
            _vm = DataContext as NowPlayingViewModel;
            if (_vm is not null) _vm.PropertyChanged += OnVmChanged;
            _shown = null;
            ShowText(animate: false);
        };
    }

    private void ScrollToSimilar()
    {
        var scroller = this.FindControl<ScrollViewer>("Scroller")!;
        if (scroller.Content is not Visual content || this.FindControl<DockPanel>("MoreLikeThisHead")!.TranslatePoint(new Point(0, 0), content) is not { } at) return;
        scroller.Offset = new Vector(0, Math.Max(0, at.Y - 16));
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(NowPlayingViewModel.Title) or nameof(NowPlayingViewModel.Artist)) ShowText(animate: true);
    }

    /// <summary>
    /// iOS R78: a new track's title and artist fade out over 120 ms, swap, and fade in over 180 ms; the same entry
    /// (or reduced motion, or the panel hidden) updates at once.
    /// </summary>
    private async void ShowText(bool animate)
    {
        if (_vm is null) return;
        var entry = _vm.Entry;
        if (animate && entry == _shown && _fading) return; // e.g. Artist raised right after Title
        var change = ++_change;
        if (!animate || entry == _shown || _shown is null || entry is null || Motion.Reduced || !IsEffectivelyVisible)
        {
            _shown = entry;
            _fading = false;
            Set();
            _trackText.Opacity = 1;
            return;
        }
        _shown = entry;
        _fading = true;
        await Fade(1, 0, Motion.TextOut);
        if (change != _change) return;
        Set();
        await Fade(0, 1, Motion.TextIn);
        if (change == _change) _fading = false;

        void Set()
        {
            _title.Text = _vm.Title;
            _artist.Text = _vm.Artist;
        }
    }

    /// <summary>Sets the end value first, so it stays once the animation lets go.</summary>
    private Task Fade(double from, double to, TimeSpan duration)
    {
        _trackText.Opacity = to;
        return new Animation
        {
            Duration = duration,
            Easing = Motion.EaseOut,
            Children =
            {
                new KeyFrame { Cue = new Cue(0), Setters = { new Setter(OpacityProperty, from) } },
                new KeyFrame { Cue = new Cue(1), Setters = { new Setter(OpacityProperty, to) } },
            },
        }.RunAsync(_trackText);
    }
}
