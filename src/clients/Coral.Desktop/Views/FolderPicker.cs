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
