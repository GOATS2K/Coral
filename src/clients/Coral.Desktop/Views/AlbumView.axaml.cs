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
        PictureInput.TakeDrops(this.FindControl<Button>("CoverButton")!, () => DataContext is AlbumPageViewModel { Album: not null, Shell: { IsAdmin: true, Offline: false } },
            over => this.FindControl<Border>("CoverRing")!.Classes.Set("over", over), file => (DataContext as AlbumPageViewModel)?.DropCover(file));
    }
}
