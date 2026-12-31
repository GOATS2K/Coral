using Avalonia;
using Avalonia.Controls;

namespace Coral.Desktop.Views;

/// <summary>
/// A virtualizing list of rows that are all equally tall. Avalonia's panel first guesses 25 px for a row and draws only what
/// fits in that height; it doesn't look again when the list turns out taller. So a list of 10 to 40 rows stopped early in
/// a tall window. This one has its whole height as soon as it has a row.
/// </summary>
public sealed class EqualRows : VirtualizingStackPanel
{
    protected override Size MeasureOverride(Size availableSize)
    {
        var size = base.MeasureOverride(availableSize);
        return ContainerFromIndex(FirstRealizedIndex) is { } row ? size.WithHeight(Items.Count * row.DesiredSize.Height) : size;
    }
}
