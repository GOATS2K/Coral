namespace Coral.Services.Indexer;

/// <summary>
/// Finds new, renamed and removed files in a music folder the system can't watch, by the write time of every folder in
/// it: that changes when a file or folder in it comes, goes or gets another name. It opens only the folders that
/// changed, so asking often is cheap. A file changed in place leaves its folder's time as it was: the hourly scan
/// finds that.
/// </summary>
/// <param name="settle">A file written this recently may still be copying: its folder waits for the next call.</param>
public sealed class FolderDates(string root, TimeSpan settle)
{
    private readonly Dictionary<string, DateTime> _dates = new(StringComparer.Ordinal);
    private readonly HashSet<string> _changed = new(StringComparer.Ordinal);

    /// <summary>True when a scan would find something new since the last call. The first call only takes the dates.</summary>
    public bool Changed(CancellationToken cancellationToken)
    {
        // A drive that is away: its music stays as it is
        if (!Directory.Exists(root)) return false;

        if (_dates.Count == 0)
        {
            Add(root, cancellationToken);
            _changed.Clear();
            return false;
        }

        foreach (var (folder, date) in _dates.ToList())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var now = Directory.GetLastWriteTimeUtc(folder);
            if (now == date) continue;

            _changed.Add(folder);
            if (!Directory.Exists(folder))
            {
                _dates.Remove(folder);
                continue;
            }
            _dates[folder] = now;
            foreach (var inner in Read(folder, Directory.GetDirectories).Where(f => !_dates.ContainsKey(f)))
                Add(inner, cancellationToken);
        }
        return _changed.RemoveWhere(folder => !IsBeingWritten(folder)) > 0;
    }

    private void Add(string start, CancellationToken cancellationToken)
    {
        var folders = new Stack<string>([start]);
        while (folders.TryPop(out var folder))
        {
            cancellationToken.ThrowIfCancellationRequested();
            // The date first: what comes in while the folder is read then shows in the next call
            _dates[folder] = Directory.GetLastWriteTimeUtc(folder);
            _changed.Add(folder);
            foreach (var inner in Read(folder, Directory.GetDirectories))
                folders.Push(inner);
        }
    }

    private bool IsBeingWritten(string folder) => Read(folder, Directory.GetFiles)
        .Where(DirectoryScanner.IsAudioPath)
        .Select(file => DateTime.UtcNow - File.GetLastWriteTimeUtc(file))
        .Any(age => age >= TimeSpan.Zero && age < settle);

    /// <summary>A folder that is closed or just went away has nothing to check. The scan reports it.</summary>
    private static string[] Read(string folder, Func<string, string[]> read)
    {
        try
        {
            return read(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
