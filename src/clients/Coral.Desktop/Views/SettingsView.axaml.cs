using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

public partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();
        AttachedToVisualTree += (_, _) => ShowOpenedPart();
        // Settings opened again while it is open: the same view gets the new page.
        DataContextChanged += (_, _) => { if (this.IsAttachedToVisualTree()) ShowOpenedPart(); };
    }

    private void ShowOpenedPart()
    {
        // Opened from the "Can’t reach …" card: the focus ring on Library, the row that switches the library.
        if (DataContext is SettingsPageViewModel { FocusLibrary: true })
            Dispatcher.UIThread.Post(() => LibraryButton.Focus(NavigationMethod.Tab));
        // Opened from the update bubble: About at the top, 16 under the top bar (64, or 92 on Windows).
        if (DataContext is SettingsPageViewModel { ShowAbout: true } page)
            Dispatcher.UIThread.Post(() => ScrollToAbout(page).Forget(), DispatcherPriority.Loaded);
    }

    private async Task ScrollToAbout(SettingsPageViewModel page)
    {
        if (this.FindAncestorOfType<ScrollViewer>() is not { } scroller) return;
        Scroll();
        var at = scroller.Offset;
        // Rows above About (Last.fm) can appear once the server has answered. A user who scrolled meanwhile stays there.
        await page.Extras;
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Loaded);
        if (scroller.Offset == at) Scroll();

        void Scroll()
        {
            if (AboutGroup.TranslatePoint(default, scroller) is { } place)
                scroller.Offset = scroller.Offset.WithY(scroller.Offset.Y + place.Y - 108);
        }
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
