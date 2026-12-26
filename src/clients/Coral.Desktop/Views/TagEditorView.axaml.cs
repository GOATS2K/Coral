using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

/// <summary>
/// The tag editor's dialog. It takes the dialog layer's whole height so it can sit in the middle: 920 wide (1160 for
/// several files), at most the window less 32 each way, at least 640 tall when the window has room.
/// </summary>
public partial class TagEditorView : UserControl
{
    private ModalLayer? _layer;
    private TagEditorDialog? _dialog;

    public TagEditorView()
    {
        InitializeComponent();
        // Before the text box, which moves its own cursor on these keys
        TrackRows.AddHandler(KeyDownEvent, OnTrackKey, RoutingStrategies.Tunnel);
    }

    /// <summary>Ctrl+Down and Ctrl+Up (⌘ on a Mac, which keeps Ctrl+Down for itself) in the track table: the same column of the next or previous track, its text selected as Tab does.</summary>
    private void OnTrackKey(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != (OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control) || e.Key is not (Key.Down or Key.Up)) return;
        if (e.Source is not Visual source || source.FindAncestorOfType<TextBox>(includeSelf: true) is not { DataContext: TrackTagRow row } box) return;
        e.Handled = true;
        var to = TrackRows.ContainerFromIndex(TrackRows.Items.IndexOf(row) + (e.Key == Key.Down ? 1 : -1));
        var next = to?.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(b => b.GetValue(Avalonia.Controls.Grid.ColumnProperty) == box.GetValue(Avalonia.Controls.Grid.ColumnProperty));
        next?.Focus();
        next?.SelectAll();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _layer = this.FindAncestorOfType<ModalLayer>();
        if (_layer is null) return;
        _layer.SizeChanged += OnLayerSize;
        Fit(_layer.Bounds.Size);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_layer is not null) _layer.SizeChanged -= OnLayerSize;
        _layer = null;
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_dialog is not null) _dialog.PropertyChanged -= OnDialog;
        _dialog = DataContext as TagEditorDialog;
        if (_dialog is not null) _dialog.PropertyChanged += OnDialog;
        if (_layer is not null) Fit(_layer.Bounds.Size);
    }

    /// <summary>Back and Rename go, or are greyed, when pressed: without a focus no key gets here, so Tag to filename takes it.</summary>
    private void OnDialog(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TagEditorDialog.Renaming) or nameof(TagEditorDialog.Busy)) Dispatcher.UIThread.Post(() =>
        {
            if (!IsKeyboardFocusWithin) RenameButton.Focus();
        }, DispatcherPriority.Loaded);
    }

    private void OnLayerSize(object? sender, SizeChangedEventArgs e) => Fit(e.NewSize);

    private void Fit(Size window)
    {
        if (window.Width <= 0 || window.Height <= 0) return;
        Height = window.Height;
        var wide = DataContext is TagEditorDialog { Many: true } ? 1160 : 920;
        Root.Width = Math.Min(wide, window.Width - 32);
        Root.MaxHeight = window.Height - 32;
        Root.MinHeight = Math.Min(640, window.Height - 32);
    }

    /// <summary>Templates: Recent (the user's own), then Ready-made.</summary>
    private void OnTemplates(object? sender, RoutedEventArgs e)
    {
        if (sender is Control anchor && DataContext is TagEditorDialog vm)
            MenuHost.Show(anchor, vm.TemplatesMenu(), atPointer: false, width: 460);
    }

    /// <summary>Add tag: the cursor goes to the new tag's name.</summary>
    private void OnNewTag(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is TextBox box) Dispatcher.UIThread.Post(() => box.Focus(), DispatcherPriority.Loaded);
    }
}
