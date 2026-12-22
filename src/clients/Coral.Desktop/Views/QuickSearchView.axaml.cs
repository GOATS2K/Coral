using Avalonia;
using Avalonia.Controls;

namespace Coral.Desktop.Views;

/// <summary>The quick search panel (<see cref="ViewModels.QuickSearchViewModel"/>) inside the modal layer.</summary>
public partial class QuickSearchView : UserControl
{
    public static readonly StyledProperty<double> ListHeightProperty = AvaloniaProperty.Register<QuickSearchView, double>(nameof(ListHeight), 560);

    /// <summary>How tall the list may grow before it scrolls: 560, less in a short window.</summary>
    public double ListHeight { get => GetValue(ListHeightProperty); set => SetValue(ListHeightProperty, value); }

    public QuickSearchView() => InitializeComponent();
}
