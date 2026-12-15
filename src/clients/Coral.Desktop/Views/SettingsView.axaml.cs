using Avalonia.Controls;
using Avalonia.Interactivity;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

public partial class SettingsView : UserControl
{
    public SettingsView() => InitializeComponent();

    /// <summary>Streaming quality's ⌄: the app menu with a checkmark column, right edges aligned.</summary>
    public void ShowQualityMenu()
    {
        if (DataContext is SettingsPageViewModel vm) MenuHost.Show(QualityButton, vm.QualityMenu(), atPointer: false, width: 220);
    }

    private void OnQuality(object? sender, RoutedEventArgs e) => ShowQualityMenu();
}
