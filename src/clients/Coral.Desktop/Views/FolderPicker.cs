using Avalonia.Platform.Storage;

namespace Coral.Desktop.Views;

/// <summary>The system's window to choose one folder.</summary>
internal static class FolderPicker
{
    /// <summary>
    /// The chosen folder's path, or null when the user cancelled. Also null when the window fails: Linux's GTK window
    /// lets the user pick a mistyped folder that doesn't exist, and Avalonia then throws.
    /// </summary>
    public static async Task<string?> Pick(IStorageProvider storage, FolderPickerOpenOptions? options = null)
    {
        try
        {
            var picked = await storage.OpenFolderPickerAsync(options ?? new FolderPickerOpenOptions { Title = "Choose folder", AllowMultiple = false });
            return picked is [var folder] ? folder.TryGetLocalPath() : null;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[Coral] choose folder: {e.Message}");
            return null;
        }
    }
}

/// <summary>The system's window to choose one picture (the tag editor's cover).</summary>
internal static class PicturePicker
{
    /// <summary>The chosen file's path, or null when the user cancelled or the window failed.</summary>
    public static async Task<string?> Pick(IStorageProvider storage)
    {
        try
        {
            var picked = await storage.OpenFilePickerAsync(new FilePickerOpenOptions { AllowMultiple = false, FileTypeFilter = [FilePickerFileTypes.ImageAll] });
            return picked is [var file] ? file.TryGetLocalPath() : null;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[Coral] choose picture: {e.Message}");
            return null;
        }
    }
}
