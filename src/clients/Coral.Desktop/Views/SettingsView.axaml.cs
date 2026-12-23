using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

public partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();
        // Opened from the "Can’t reach …" card: the focus ring on Library, the row that switches the library.
        AttachedToVisualTree += (_, _) =>
        {
            if (DataContext is SettingsPageViewModel { FocusLibrary: true })
                Dispatcher.UIThread.Post(() => LibraryButton.Focus(NavigationMethod.Tab));
        };
    }

    /// <summary>Streaming quality's ⌄: the app menu with a checkmark column, right edges aligned.</summary>
    public void ShowQualityMenu()
    {
        if (DataContext is SettingsPageViewModel vm) MenuHost.Show(QualityButton, vm.QualityMenu(), atPointer: false, width: 220);
    }

    /// <summary>Now playing, Time's ⌄: Remaining and Total, ticked on the current one.</summary>
    public void ShowSeekBarTimeMenu()
    {
        if (DataContext is SettingsPageViewModel vm) MenuHost.Show(SeekBarTimeButton, vm.SeekBarTimeMenu(), atPointer: false, width: 220);
    }

    private void OnSeekBarTime(object? sender, RoutedEventArgs e) => ShowSeekBarTimeMenu();

    /// <summary>Key notation's ⌄: Camelot ("8A") and Traditional ("A minor"), ticked on the current one.</summary>
    public void ShowNotationMenu()
    {
        if (DataContext is SettingsPageViewModel vm) MenuHost.Show(NotationButton, vm.NotationMenu(), atPointer: false, width: 220);
    }

    private void OnNotation(object? sender, RoutedEventArgs e) => ShowNotationMenu();

    /// <summary>Library's ⌄: This computer and A Coral server, ticked on the one in use.</summary>
    public void ShowLibraryMenu()
    {
        if (DataContext is SettingsPageViewModel vm) MenuHost.Show(LibraryButton, vm.LibraryMenu(), atPointer: false, width: 220);
    }

    private void OnLibrary(object? sender, RoutedEventArgs e) => ShowLibraryMenu();

    private void OnQuality(object? sender, RoutedEventArgs e) => ShowQualityMenu();
}
