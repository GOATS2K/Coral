using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

/// <summary>A tracklist's dialogs. Copy and Save as .txt need the window, so they are here.</summary>
public partial class TracklistDialogs : UserControl
{
    public TracklistDialogs()
    {
        AvaloniaXamlLoader.Load(this);
        AddHandler(Button.ClickEvent, (_, e) =>
        {
            if (DataContext is not TracklistTextDialog { IsExport: true } dialog || e.Source is not Button button || TopLevel.GetTopLevel(this) is not { } top) return;
            if (button.Name == "Copy") dialog.Guarded(() => Copy(top, dialog), "copy the tracklist").Forget();
            else if (button.Name == "SaveFile") dialog.Guarded(() => Save(top, dialog), "save the tracklist as text").Forget();
        }, RoutingStrategies.Bubble);
    }

    /// <summary>The window's clipboard; a test puts in one that is locked.</summary>
    internal Func<TopLevel, IClipboard?> ClipboardOf { get; set; } = top => top.Clipboard;

    private async Task Copy(TopLevel top, TracklistTextDialog dialog)
    {
        if (ClipboardOf(top) is not { } clipboard) return;
        await clipboard.SetTextAsync(dialog.Text);
        dialog.Copied = true;
    }

    private static async Task Save(TopLevel top, TracklistTextDialog dialog)
    {
        var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { SuggestedFileName = dialog.FileName, DefaultExtension = "txt" });
        if (file is null) return;
        await using var writer = new StreamWriter(await file.OpenWriteAsync());
        await writer.WriteAsync(dialog.Text.ReplaceLineEndings());
    }
}
