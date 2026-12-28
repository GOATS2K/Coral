using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

/// <summary>Convert's dialog. It takes the dialog layer's whole height, as the tag editor: 920 by 720, at most the window less 32.</summary>
public partial class ConvertView : UserControl
{
    private ModalLayer? _layer;

    public ConvertView() => InitializeComponent();

    private ConvertDialog? Dialog => DataContext as ConvertDialog;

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

    private void OnLayerSize(object? sender, SizeChangedEventArgs e) => Fit(e.NewSize);

    private void Fit(Size window)
    {
        if (window.Width <= 0 || window.Height <= 0) return;
        Height = window.Height;
        Root.Width = Math.Min(920, window.Width - 32);
        Root.Height = Math.Min(720, window.Height - 32);
    }

    private void OnQuality(object? sender, RoutedEventArgs e) => Show(sender, Dialog?.QualityMenu());
    private void OnLossy(object? sender, RoutedEventArgs e) => Show(sender, Dialog?.LossyMenu());
    private void OnExisting(object? sender, RoutedEventArgs e) => Show(sender, Dialog?.ExistingMenu());
    private void OnId3(object? sender, RoutedEventArgs e) => Show(sender, Dialog?.Id3Menu());
    private void OnFolder(object? sender, RoutedEventArgs e) => Show(sender, Dialog?.FolderMenu(() => { }));
    private void OnTemplates(object? sender, RoutedEventArgs e) => Show(sender, Dialog?.TemplatesMenu(), 560);

    private void OnPresetMenu(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: PresetRow row }) Show(sender, Dialog?.PresetMenu(row));
    }

    private static void Show(object? sender, IReadOnlyList<MenuEntry>? menu, double? width = null)
    {
        if (sender is Control anchor && menu is not null) MenuHost.Show(anchor, menu, atPointer: false, width: width);
    }
}
