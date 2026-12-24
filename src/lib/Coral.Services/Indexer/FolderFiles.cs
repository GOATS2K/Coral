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
    /// OperationCanceledException on cancellation. A folder deleted while its parents were listed is skipped, as .NET's
    /// own listing does, but only while the music folder itself is there. A folder's files come before its folders'.
    /// </summary>
    public static IEnumerable<FileInfo> All(string root, CancellationToken cancellationToken) =>
        Walk(root, deepFirst: false, afterEachFolder: null, cancellationToken);

    /// <summary>
    /// The same files for the count before adding a folder. It goes into a folder before the ones beside it, so it finds
    /// the first album's files at once, and not after every artist's folder was opened.
    /// </summary>
    /// <param name="afterEachFolder">Called after each folder that was read: the count rests or stops there.</param>
    public static IEnumerable<FileInfo> AllForACount(string root, Action afterEachFolder, CancellationToken cancellationToken) =>
        Walk(root, deepFirst: true, afterEachFolder, cancellationToken);

    private static IEnumerable<FileInfo> Walk(string root, bool deepFirst, Action? afterEachFolder, CancellationToken cancellationToken)
    {
        var start = new DirectoryInfo(root);
        var folders = new LinkedList<DirectoryInfo>([start]);
        while (folders.Count > 0)
        {
            var folder = (deepFirst ? folders.Last : folders.First)!.Value;
            if (deepFirst) folders.RemoveLast();
            else folders.RemoveFirst();
            foreach (var entry in Entries(folder, start, cancellationToken))
            {
                if (entry is DirectoryInfo inner)
                    folders.AddLast(inner);
                else
                    yield return (FileInfo)entry;
            }
            afterEachFolder?.Invoke();
        }
    }

    private static List<FileSystemInfo> Entries(DirectoryInfo folder, DirectoryInfo root, CancellationToken cancellationToken)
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
        catch (DirectoryNotFoundException e) when (folder != root)
        {
            // Deleted, or its drive went away. A drive gone takes the root with it (this then throws) or leaves an empty
            // mount folder. A folder that is there again was on a drive that came back: its files weren't listed.
            if (Entries(root, root, cancellationToken).Count == 0 || Directory.Exists(folder.FullName))
                throw new FolderClosedException(root.FullName, e);
            return [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new FolderClosedException(folder.FullName, e);
        }
        return entries;
    }
}
