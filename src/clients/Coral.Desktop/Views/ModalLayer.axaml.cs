using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

/// <summary>
/// The dialog layer: a click on the scrim and Esc close, Enter confirms, Tab stays inside the dialog, and on open
/// focus goes to the field (all of its text selected) or to Cancel. The GPU offer ignores the scrim and Esc
/// (<see cref="ShellViewModel.CloseModalCommand"/> leaves it open), and its focus moves with its steps.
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
        Dialog.PropertyChanged += (_, e) =>
        {
            if (e.Property != ContentProperty) return;
            if (e.OldValue is GpuOfferDialog old) old.PropertyChanged -= OnOfferStep;
            if (e.NewValue is GpuOfferDialog now) now.PropertyChanged += OnOfferStep;
        };
    }

    public static readonly StyledProperty<double> ListHeightProperty = AvaloniaProperty.Register<ModalLayer, double>(nameof(ListHeight), 360);

    /// <summary>Files to download: how tall its list may grow before it scrolls, so the dialog fits the window.</summary>
    public double ListHeight { get => GetValue(ListHeightProperty); set => SetValue(ListHeightProperty, value); }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        var height = e.NewSize.Height;
        Classes.Set("short", height < 768);
        // Top, title, lead, buttons and padding take about 260 plus the top margin (120, or 24 in a short window).
        ListHeight = Math.Max(120, height - (height < 768 ? 24 : 120) - 24 - 260);
    }

    private void OnOfferStep(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GpuOfferDialog.View)) Dispatcher.UIThread.Post(FocusFirst, DispatcherPriority.Loaded);
    }

    private ShellViewModel? Shell => DataContext as ShellViewModel;

    private void FocusFirst()
    {
        var controls = Dialog.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible).ToList();
        if (controls.OfType<TextBox>().FirstOrDefault() is { } field)
        {
            field.Focus();
            // Rename: the caret after the name; elsewhere the name is selected to type over.
            if (Shell?.Modal is RenameDeviceDialog or MakeOneArtistDialog) field.CaretIndex = field.Text?.Length ?? 0;
            else field.SelectAll();
        }
        // The audio engine dialog starts on Continue; the others on Cancel.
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
                case GpuFilesDialog d when d.DownloadCommand.CanExecute(null): d.DownloadCommand.Execute(null); break;
                case GpuOfferDialog d: d.Confirm(); break;
            }
            e.Handled = true;
        }
    }
}
