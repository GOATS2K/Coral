using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace Coral.Desktop.Views;

public partial class TrackCoverRow : UserControl
{
    /// <summary>Optional content before the art (the Queue page's drag handle).</summary>
    public static readonly StyledProperty<object?> LeadingProperty = AvaloniaProperty.Register<TrackCoverRow, object?>(nameof(Leading));

    /// <summary>Optional content after the duration (the playlist page's More like this + circle).</summary>
    public static readonly StyledProperty<object?> TrailingProperty = AvaloniaProperty.Register<TrackCoverRow, object?>(nameof(Trailing));

    public TrackCoverRow() => AvaloniaXamlLoader.Load(this);

    public object? Leading { get => GetValue(LeadingProperty); set => SetValue(LeadingProperty, value); }

    public object? Trailing { get => GetValue(TrailingProperty); set => SetValue(TrailingProperty, value); }
}
