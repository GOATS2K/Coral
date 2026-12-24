using Avalonia.Platform.Storage;

namespace Coral.Desktop.Views;

/// <summary>The system's window to choose folders.</summary>
internal static class FolderPicker
{
    /// <summary>One folder's path, or null when the user cancelled.</summary>
    public static async Task<string?> Pick(IStorageProvider storage, FolderPickerOpenOptions options) =>
        await Open(storage, options) is [var folder] ? folder : null;

    /// <summary>The music folders the user chose: several where the system's window can. None when the user cancelled.</summary>
    public static Task<IReadOnlyList<string>> PickSeveral(IStorageProvider storage) =>
        Open(storage, new FolderPickerOpenOptions { Title = "Choose folders", AllowMultiple = true });

    /// <summary>
    /// Also no folder when the window fails: Linux's GTK window lets the user pick a mistyped folder that doesn't
    /// exist, and Avalonia then throws.
    /// </summary>
    private static async Task<IReadOnlyList<string>> Open(IStorageProvider storage, FolderPickerOpenOptions options)
    {
        try
        {
            return (await storage.OpenFolderPickerAsync(options)).Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[Coral] choose folders: {e.Message}");
            return [];
        }
    }
}
