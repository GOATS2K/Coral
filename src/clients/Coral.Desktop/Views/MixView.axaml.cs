using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

public partial class MixView : UserControl
{
    public MixView()
    {
        AvaloniaXamlLoader.Load(this);
        this.FindControl<TextBlock>("ArtistLink")!.PointerPressed += (_, _) => (DataContext as MixPageViewModel)?.OpenArtistCommand.Execute(null);
    }
}
