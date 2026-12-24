using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

public partial class TracksView : UserControl
{
    public TracksView()
    {
        AvaloniaXamlLoader.Load(this);
        // A row that scrolls into view loads its page of the list.
        this.FindControl<ItemsControl>("Rows")!.ContainerPrepared += (_, e) => (DataContext as TracksPageViewModel)?.Shown(e.Index);
    }
}
