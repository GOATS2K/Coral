namespace Coral.Services.Indexer;

/// <summary>A folder in a music folder can't be opened (access denied, an I/O error, a drive that went away).</summary>
public class FolderClosedException(string path, Exception reason) : IOException($"Coral can’t open {path}.", reason);

/// <summary>The files of a music folder and every folder in it, as the scan and the count before adding it list them.</summary>
public static class FolderFiles
{
    /// <summary>
    /// Folders the system keeps on a whole drive, often closed to every user. They hold no music, so a closed one is
    /// skipped: a drive could never be a music folder otherwise. Only names no user gives a folder.
    /// </summary>
    private static readonly HashSet<string> SystemFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "System Volume Information", "$Recycle.Bin", "Config.Msi",
        "lost+found",
        ".Trashes", ".Spotlight-V100", ".fseventsd", ".DocumentRevisions-V100", ".TemporaryItems",
    };

    /// <summary>
    /// Every file under the folder, or an exception: <see cref="FolderClosedException"/> when a folder can't be opened,
    /// OperationCanceledException on cancellation. A folder's files come before its folders'.
    /// </summary>
    /// <param name="rest">Called after each folder that was read. The count before adding a folder waits here.</param>
    public static IEnumerable<FileInfo> All(string root, CancellationToken cancellationToken, Action? rest = null)
    {
        var folders = new Queue<DirectoryInfo>([new DirectoryInfo(root)]);
        while (folders.TryDequeue(out var folder))
        {
            foreach (var entry in Entries(folder, cancellationToken))
            {
                if (entry is DirectoryInfo inner)
                    folders.Enqueue(inner);
                else
                    yield return (FileInfo)entry;
            }
            rest?.Invoke();
        }
    }

    private static List<FileSystemInfo> Entries(DirectoryInfo folder, CancellationToken cancellationToken)
    {
        var entries = new List<FileSystemInfo>();
        try
        {
            foreach (var entry in folder.EnumerateFileSystemInfos("*", SearchOption.TopDirectoryOnly))
            {
                cancellationToken.ThrowIfCancellationRequested();
                entries.Add(entry);
            }
        }
        catch (UnauthorizedAccessException) when (SystemFolders.Contains(folder.Name))
        {
            return [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new FolderClosedException(folder.FullName, e);
        }
        return entries;
    }
}
