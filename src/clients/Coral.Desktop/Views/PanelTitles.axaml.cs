using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace Coral.Desktop.Views;

/// <summary>The title of the panel beside the player. While a mix plays it switches between the tracklist and Up next.</summary>
public partial class PanelTitles : UserControl
{
    /// <summary>The header's width that both titles need at full size, beside See all and ×.</summary>
    private const double FullSize = 300;

    public PanelTitles()
    {
        AvaloniaXamlLoader.Load(this);
        // The whole header's width, so the titles are the same size on both sides: only Up next has See all
        AttachedToVisualTree += (_, _) => ((Control)Parent!).SizeChanged += OnHeader;
        DetachedFromVisualTree += (_, _) => ((Control)Parent!).SizeChanged -= OnHeader;
    }

    private void OnHeader(object? sender, SizeChangedEventArgs e) =>
        this.FindControl<StackPanel>("Both")!.Classes.Set("narrow", e.NewSize.Width < FullSize);
}
