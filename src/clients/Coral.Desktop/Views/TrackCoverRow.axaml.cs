using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace Coral.Desktop.Views;

public partial class TrackCoverRow : UserControl
{
    /// <summary>Optional content before the art (the Queue page's drag handle).</summary>
    public static readonly StyledProperty<object?> LeadingProperty = AvaloniaProperty.Register<TrackCoverRow, object?>(nameof(Leading));

    public TrackCoverRow() => AvaloniaXamlLoader.Load(this);

    public object? Leading { get => GetValue(LeadingProperty); set => SetValue(LeadingProperty, value); }
}
