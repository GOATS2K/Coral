using System.Text.RegularExpressions;

namespace Coral.Desktop.Services;

/// <summary>
/// Which files are Coral's downloads, and deleting one. The download folder can hold other files too (the user picks
/// it), so only a name Coral itself gives is ever deleted: &lt;track id&gt;.&lt;container&gt;, and that with .part while
/// it downloads.
/// </summary>
internal static partial class DownloadFiles
{
    [GeneratedRegex(@"\A[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}\.[A-Za-z0-9]{1,16}(\.part)?\z")]
    private static partial Regex OwnName();

    /// <summary>
    /// Whether the container (the file's extension, which the server sends) is letters and digits only: a path in it
    /// would lead out of the download folder. Null: the server hasn't planned the track yet.
    /// </summary>
    public static bool IsContainer(string? container) =>
        container is null || container.Length is > 0 and <= 16 && container.All(char.IsAsciiLetterOrDigit);

    /// <summary>
    /// Deletes a download. A link, a folder and any other name are left alone.
    /// </summary>
    /// <returns>Null when nothing is left to do, else why to try again later (a file in use, no permission, or its folder is away).</returns>
    public static string? Delete(string path)
    {
        if (!OwnName().IsMatch(Path.GetFileName(path))) return null;
        try
        {
            if (new FileInfo(path).LinkTarget is not null || Directory.Exists(path)) return null;
            // No error when the file is gone already; DirectoryNotFoundException when its folder is.
            File.Delete(path);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return e.Message;
        }
    }
}
