using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.VisualTree;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

public partial class DiscographyView : UserControl
{
    public DiscographyView()
    {
        AvaloniaXamlLoader.Load(this);
        AddHandler(Button.ClickEvent, Jump);
    }

    /// <summary>A jump pill scrolls its section's header to just under the top bar.</summary>
    private void Jump(object? sender, RoutedEventArgs e)
    {
        if (e.Source is not Button { Classes: var classes } b || !classes.Contains("jump") || b.DataContext is not DiscographySection section) return;
        var list = this.FindControl<ItemsControl>("SectionList")!;
        if (list.ContainerFromItem(section) is not Control header) return;
        if (header.FindAncestorOfType<ScrollViewer>() is not { } scroller) return;
        // Header position within the viewport, plus how far it's already scrolled; 72 keeps it clear of the 64px top bar.
        if (header.TranslatePoint(new Point(0, 0), scroller) is not { } p) return;
        scroller.Offset = new Vector(scroller.Offset.X, Math.Max(0, scroller.Offset.Y + p.Y - 72));
        e.Handled = true;
    }
}
