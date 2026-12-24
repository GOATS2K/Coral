using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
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
            if (button.Name == "Copy") _ = Copy(top, dialog);
            else if (button.Name == "SaveFile") _ = Save(top, dialog);
        }, RoutingStrategies.Bubble);
    }

    private static async Task Copy(TopLevel top, TracklistTextDialog dialog)
    {
        if (top.Clipboard is not { } clipboard) return;
        await clipboard.SetTextAsync(dialog.Text);
        dialog.Copied = true;
    }

    private static async Task Save(TopLevel top, TracklistTextDialog dialog)
    {
        try
        {
            var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { SuggestedFileName = dialog.FileName, DefaultExtension = "txt" });
            if (file is null) return;
            await using var writer = new StreamWriter(await file.OpenWriteAsync());
            await writer.WriteAsync(dialog.Text.ReplaceLineEndings());
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[Coral] save the tracklist as text: {e.Message}");
        }
    }
}
