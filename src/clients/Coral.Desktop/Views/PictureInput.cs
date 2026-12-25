using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

/// <summary>Where a new cover comes from: the system's file picker, a drop, or a paste.</summary>
internal static class PictureInput
{
    private static readonly FilePickerFileType Pictures = new("Pictures")
    {
        Patterns = FilePickerFileTypes.ImageAll.Patterns,
        AppleUniformTypeIdentifiers = FilePickerFileTypes.ImageAll.AppleUniformTypeIdentifiers,
        MimeTypes = FilePickerFileTypes.ImageAll.MimeTypes,
    };

    /// <summary>The picked file, or null when the user cancelled.</summary>
    public static async Task<Stream?> Pick(IStorageProvider storage) =>
        await First(await storage.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Choose a picture", FileTypeFilter = [Pictures] }));

    public static void PasteInto(CoverDialog cover, TopLevel window)
    {
        if (window.Clipboard is { } clipboard) cover.Take(() => Paste(clipboard)).Forget();
    }

    /// <summary>A copied file, or a copied picture as PNG; null when the clipboard has neither.</summary>
    private static async Task<Stream?> Paste(IClipboard clipboard)
    {
        if (await First(await clipboard.TryGetFilesAsync() ?? []) is { } file) return file;
        using var picture = await clipboard.TryGetBitmapAsync();
        if (picture is null) return null;
        var png = new MemoryStream();
        picture.Save(png);
        png.Position = 0;
        return png;
    }

    /// <summary>The first picture among the files, else the first file; null without any. A folder is an empty file.</summary>
    private static async Task<Stream?> First(IReadOnlyList<IStorageItem> items)
    {
        var item = items.FirstOrDefault(i => Pictures.Patterns!.Any(p => i.Name.EndsWith(p[1..], StringComparison.OrdinalIgnoreCase))) ?? items.FirstOrDefault();
        return item is IStorageFile file ? await file.OpenReadAsync() : item is null ? null : Stream.Null;
    }

    /// <summary>Files held over <paramref name="target"/> and dropped on it. (Avalonia has no drop on Linux.)</summary>
    /// <param name="canTake">Whether a picture can be dropped now.</param>
    /// <param name="over">Files are held over it, or left.</param>
    public static void TakeDrops(Interactive target, Func<bool> canTake, Action<bool> over, Action<Func<Task<Stream?>>> dropped)
    {
        DragDrop.SetAllowDrop(target, true);
        target.AddHandler(DragDrop.DragEnterEvent, Held);
        target.AddHandler(DragDrop.DragOverEvent, Held);
        target.AddHandler(DragDrop.DragLeaveEvent, (_, _) => over(false));
        target.AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            over(false);
            if (canTake() && e.DataTransfer.TryGetFiles() is { } files) dropped(() => First(files));
        });

        void Held(object? sender, DragEventArgs e)
        {
            var takes = canTake() && e.DataTransfer.Contains(DataFormat.File);
            e.DragEffects = takes ? DragDropEffects.Copy : DragDropEffects.None;
            over(takes);
        }
    }
}
