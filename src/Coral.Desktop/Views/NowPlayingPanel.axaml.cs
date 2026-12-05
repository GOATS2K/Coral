using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

/// <summary>W13 Up next panel: the next tracks and More like this (the player bar shows the playing track).</summary>
public partial class NowPlayingPanel : UserControl
{
    public NowPlayingPanel()
    {
        AvaloniaXamlLoader.Load(this);
        if (Chrome.Windows) this.FindControl<StackPanel>("Column")!.Margin = new Thickness(12, 40, 12, 24);
        var shell = () => TopLevel.GetTopLevel(this)?.DataContext as ShellViewModel;
        this.FindControl<Button>("CloseButton")!.Click += (_, _) => { if (shell() is { } s) s.NowPlayingOpen = false; };
        this.FindControl<Button>("SeeAllButton")!.Click += (_, _) => shell()?.GoQueueCommand.Execute(null);
        // W12 Find similar tracks: bring More like this to the top of the panel once it has laid out.
        Action scroll = () => Dispatcher.UIThread.Post(ScrollToSimilar, DispatcherPriority.Background);
        AttachedToVisualTree += (_, _) => { if (shell() is { } s) s.SimilarRequested += scroll; };
        DetachedFromVisualTree += (_, _) => { if (shell() is { } s) s.SimilarRequested -= scroll; };
    }

    private void ScrollToSimilar()
    {
        var scroller = this.FindControl<ScrollViewer>("Scroller")!;
        if (scroller.Content is not Visual content || this.FindControl<DockPanel>("MoreLikeThisHead")!.TranslatePoint(new Point(0, 0), content) is not { } at) return;
        scroller.Offset = new Vector(0, Math.Max(0, at.Y - 16));
    }
}
