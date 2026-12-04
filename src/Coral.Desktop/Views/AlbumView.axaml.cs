using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

public partial class AlbumView : UserControl
{
    public AlbumView()
    {
        AvaloniaXamlLoader.Load(this);
        this.FindControl<TextBlock>("ArtistLink")!.PointerPressed += (_, _) => (DataContext as AlbumPageViewModel)?.OpenArtistCommand.Execute(null);
    }
}
