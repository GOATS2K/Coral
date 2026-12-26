using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

/// <summary>The playing mix's tracklist. Its header switches to Up next.</summary>
public partial class MixPanel : UserControl
{
    public MixPanel()
    {
        AvaloniaXamlLoader.Load(this);
        if (Chrome.Windows) this.FindControl<StackPanel>("Column")!.Margin = new Thickness(12, 40, 12, 24);
        this.FindControl<Button>("CloseButton")!.Click += (_, _) =>
        {
            if (TopLevel.GetTopLevel(this)?.DataContext is ShellViewModel shell) shell.NowPlayingOpen = false;
        };
    }
}
