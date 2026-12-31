using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Services;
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
            if (e.OldValue is CoverDialog oldCover) oldCover.PropertyChanged -= OnCoverStep;
            if (e.NewValue is CoverDialog cover) cover.PropertyChanged += OnCoverStep;
        };
        // Anywhere in the window while the cover is open
        PictureInput.TakeDrops(this, () => Cover is { CanPick: true }, over => { if (Cover is { } c) c.Over = over; }, file => Cover?.Take(file).Forget());
    }

    public static readonly StyledProperty<double> ListHeightProperty = AvaloniaProperty.Register<ModalLayer, double>(nameof(ListHeight), 360);

    /// <summary>Files to download: how tall its list may grow before it scrolls, so the dialog fits the window.</summary>
    public double ListHeight { get => GetValue(ListHeightProperty); set => SetValue(ListHeightProperty, value); }

    public static readonly StyledProperty<double> QuickWidthProperty = AvaloniaProperty.Register<ModalLayer, double>(nameof(QuickWidth), 640);
    public static readonly StyledProperty<double> QuickListHeightProperty = AvaloniaProperty.Register<ModalLayer, double>(nameof(QuickListHeight), 560);

    /// <summary>Quick search: 640 wide, at most the window less 64.</summary>
    public double QuickWidth { get => GetValue(QuickWidthProperty); set => SetValue(QuickWidthProperty, value); }

    /// <summary>Quick search's list: at most 560, and 24 clear of the window's bottom under the 120 top and the 57 field row.</summary>
    public double QuickListHeight { get => GetValue(QuickListHeightProperty); set => SetValue(QuickListHeightProperty, value); }

    public static readonly StyledProperty<double> TracklistHeightProperty = AvaloniaProperty.Register<ModalLayer, double>(nameof(TracklistHeight), 760);

    /// <summary>A tracklist's dialogs: 760 tall, at most the window less 64.</summary>
    public double TracklistHeight { get => GetValue(TracklistHeightProperty); set => SetValue(TracklistHeightProperty, value); }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        var height = e.NewSize.Height;
        QuickWidth = Math.Min(640, e.NewSize.Width - 64);
        QuickListHeight = Math.Clamp(height - 120 - 57 - 24, 104, 560);
        TracklistHeight = Math.Min(760, height - 64);
        Classes.Set("short", height < 768);
        // Top, title, lead, buttons and padding take about 260 plus the top margin (120, or 24 in a short window).
        ListHeight = Math.Max(120, height - (height < 768 ? 24 : 120) - 24 - 260);
    }

    private void OnOfferStep(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GpuOfferDialog.View)) Dispatcher.UIThread.Post(FocusFirst, DispatcherPriority.Loaded);
    }

    /// <summary>
    /// The focused button went or was greyed: without a focus, no key gets here. With a change the focus goes to Save
    /// cover, so Enter saves it.
    /// </summary>
    private void OnCoverStep(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(CoverDialog.HasChange) or nameof(CoverDialog.Busy) or nameof(CoverDialog.SaveToChoices)) Dispatcher.UIThread.Post(() =>
        {
            if (Cover is { HasChange: true }) Dialog.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Name == "SaveButton")?.Focus();
            else FocusFirst();
        }, DispatcherPriority.Loaded);
    }

    private ShellViewModel? Shell => DataContext as ShellViewModel;
    private CoverDialog? Cover => Shell?.Modal as CoverDialog;

    private void FocusFirst()
    {
        var controls = Dialog.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible).ToList();
        if (Shell?.Modal is not (ConvertDialog or BurnCdDialog) && controls.OfType<TextBox>().FirstOrDefault() is { } field)
        {
            field.Focus();
            // Rename: the caret after the name; elsewhere the name is selected to type over.
            if (Shell?.Modal is RenameDeviceDialog or MakeOneArtistDialog) field.CaretIndex = field.Text?.Length ?? 0;
            else field.SelectAll();
        }
        // The audio engine dialog starts on Continue, Convert on its button; the others on Cancel.
        else (controls.OfType<Button>().FirstOrDefault(b => b.Classes.Contains("continue") || b.Classes.Contains("cancel")) ?? controls.OfType<Button>().FirstOrDefault())?.Focus();
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (Shell?.Modal is not { } modal) return;
        if (modal is CoverDialog open && TopLevel.GetTopLevel(this) is { PlatformSettings: { } system } window && system.HotkeyConfiguration.Paste.Any(k => k.Matches(e)))
        {
            PictureInput.PasteInto(open, window);
            e.Handled = true;
            return;
        }
        // An open menu takes its own Esc first
        if (e.Key == Key.Escape && !MenuHost.IsOpen)
        {
            Shell.CloseModalCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            switch (modal)
            {
                case PlaylistNameDialog d when d.ConfirmCommand.CanExecute(null): d.ConfirmCommand.Execute(null); break;
                case PickTuneDialog d when d.UseNameCommand.CanExecute(null): d.UseNameCommand.Execute(null); break;
                case ConfirmDialog d: d.ConfirmCommand.Execute(null); break;
                case RemoveFolderDialog d when d.ConfirmCommand.CanExecute(null): d.ConfirmCommand.Execute(null); break;
                case RenameDeviceDialog d: d.SaveCommand.Execute(null); break;
                case AudioEngineDialog: Shell.CloseModalCommand.Execute(null); break;
                case MergeArtistsDialog d: d.ConfirmCommand.Execute(null); break;
                case MakeOneArtistDialog d when d.ConfirmCommand.CanExecute(null): d.ConfirmCommand.Execute(null); break;
                case MergeWizardDialog d when d.NextCommand.CanExecute(null): d.NextCommand.Execute(null); break;
                case MergeWizardDialog d when d.MergeCommand.CanExecute(null): d.MergeCommand.Execute(null); break;
                case GpuFilesDialog d when d.DownloadCommand.CanExecute(null): d.DownloadCommand.Execute(null); break;
                case MusicFolderDialog d when d.SaveCommand.CanExecute(null): d.SaveCommand.Execute(null); break;
                case GpuOfferDialog d: d.Confirm(); break;
                case TagEditorDialog d when d.ConfirmCommand.CanExecute(null): d.ConfirmCommand.Execute(null); break;
                case TagEditorDialog d when d.RenameCommand.CanExecute(null): d.RenameCommand.Execute(null); break;
                case CoverDialog d when d.SaveCommand.CanExecute(null): d.SaveCommand.Execute(null); break;
                case ConvertDialog d when d.ConvertCommand.CanExecute(null): d.ConvertCommand.Execute(null); break;
                case FilesExistDialog d: d.SkipCommand.Execute(null); break;
                case NotSavedDialog: Shell.CloseModalCommand.Execute(null); break;
            }
            e.Handled = true;
        }
    }
}
