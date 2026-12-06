using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

/// <summary>
/// The dialog layer: a click on the scrim and Esc close, Enter confirms, Tab stays inside the dialog, and on open
/// focus goes to the field (all of its text selected) or to Cancel.
/// </summary>
public partial class ModalLayer : UserControl
{
    public ModalLayer()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => Shell?.CloseModalCommand.Execute(null);
        KeyboardNavigation.SetTabNavigation(Dialog, KeyboardNavigationMode.Cycle);
        Dialog.PropertyChanged += (_, e) =>
        {
            if (e.Property == ContentProperty && e.NewValue is not null) Dispatcher.UIThread.Post(FocusFirst, DispatcherPriority.Loaded);
        };
        AddHandler(KeyDownEvent, OnKey, handledEventsToo: false);
    }

    private ShellViewModel? Shell => DataContext as ShellViewModel;

    private void FocusFirst()
    {
        var controls = Dialog.GetVisualDescendants().OfType<Control>().ToList();
        if (controls.OfType<TextBox>().FirstOrDefault() is { } field)
        {
            field.Focus();
            // W8 rename: the caret after the name, as the board shows; elsewhere the name is selected to type over.
            if (Shell?.Modal is RenameDeviceDialog or MakeOneArtistDialog) field.CaretIndex = field.Text?.Length ?? 0;
            else field.SelectAll();
        }
        // W11 starts on Continue; the others on Cancel.
        else (controls.OfType<Button>().FirstOrDefault(b => b.Classes.Contains("continue") || b.Classes.Contains("cancel")) ?? controls.OfType<Button>().FirstOrDefault())?.Focus();
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (Shell?.Modal is not { } modal) return;
        if (e.Key == Key.Escape)
        {
            Shell.CloseModalCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            switch (modal)
            {
                case PlaylistNameDialog d when d.ConfirmCommand.CanExecute(null): d.ConfirmCommand.Execute(null); break;
                case ConfirmDialog d: d.ConfirmCommand.Execute(null); break;
                case RenameDeviceDialog d: d.SaveCommand.Execute(null); break;
                case AudioEngineDialog: Shell.CloseModalCommand.Execute(null); break;
                case MergeArtistsDialog d: d.ConfirmCommand.Execute(null); break;
                case MakeOneArtistDialog d when d.ConfirmCommand.CanExecute(null): d.ConfirmCommand.Execute(null); break;
                case MergeWizardDialog d when d.NextCommand.CanExecute(null): d.NextCommand.Execute(null); break;
                case MergeWizardDialog d when d.MergeCommand.CanExecute(null): d.MergeCommand.Execute(null); break;
            }
            e.Handled = true;
        }
    }
}
