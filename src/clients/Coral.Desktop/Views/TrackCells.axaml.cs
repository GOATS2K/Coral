using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace Coral.Desktop.Views;

/// <summary>A track row's Key and BPM cells (Settings › Key and BPM).</summary>
public partial class TrackCells : UserControl
{
    public TrackCells() => AvaloniaXamlLoader.Load(this);
}
