using System.Runtime.CompilerServices;
using Coral.Database;
using Coral.Database.Models;
using Coral.Services.Helpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Coral.Services.Indexer;

public interface IDirectoryScanner
{
    Task<int> CountFiles(MusicLibrary library, bool incremental = false, CancellationToken cancellationToken = default);

    /// <summary>
    /// The files a scan reads (audio, new or changed), listed once. <paramref name="found"/> counts them while the
    /// folder is listed. A folder that can't be reached gives none; one that can't be read throws, as does cancelling.
    /// </summary>
    Task<List<FileInfo>> ListFiles(MusicLibrary library, bool incremental, ListingCount? found = null,
        CancellationToken cancellationToken = default);

    IAsyncEnumerable<DirectoryGroup> ScanLibrary(MusicLibrary library, bool incremental = false, CancellationToken cancellationToken = default);
}

/// <summary>Files found so far while a folder is listed. The listing thread adds; any thread reads.</summary>
public sealed class ListingCount
{
    private int _count;
    public int Value => Volatile.Read(ref _count);
    internal void Add() => Interlocked.Increment(ref _count);
}

public record DirectoryGroup(
    string DirectoryPath,
    List<FileInfo> Files
);

public class DirectoryScanner : IDirectoryScanner
{
    private readonly CoralDbContext _context;
    private readonly ILogger<DirectoryScanner> _logger;

    /// <summary>
    /// The file types Coral adds to a library, in any case (".WMA" too). ATL must read a type's tags and FFmpeg its
    /// audio, so check both before adding one.
    /// </summary>
    private static readonly HashSet<string> AudioFileFormats = new(StringComparer.OrdinalIgnoreCase)
    {
        ".flac", ".mp3", ".mp2", ".wav", ".m4a", ".ogg", ".alac", ".aif", ".opus", ".aiff",
        ".wv", ".ape", ".wma", ".dsf", ".dff",
    };

    public DirectoryScanner(
        CoralDbContext context,
        ILogger<DirectoryScanner> logger)
    {
        _context = context;
        _logger = logger;
    }

    public async Task<int> CountFiles(MusicLibrary library, bool incremental = false, CancellationToken cancellationToken = default) =>
        (await ListFiles(library, incremental, null, cancellationToken)).Count;

    public async Task<List<FileInfo>> ListFiles(MusicLibrary library, bool incremental, ListingCount? found = null,
        CancellationToken cancellationToken = default)
    {
        var contentDirectory = new DirectoryInfo(library.LibraryPath);
        if (!contentDirectory.Exists)
        {
            _logger.LogWarning("Library {Directory} is unreachable. Kept its tracks.", library.LibraryPath);
            return [];
        }

        if (!incremental)
        {
            // Only the files that need reading: new, or changed since they were read
            var indexed = await IndexedFiles(library, cancellationToken);
            return await ReadFolder(library, contentDirectory, f => IsAudioFile(f) && !IsIndexed(indexed, f), found,
                cancellationToken);
        }

        // Incremental mode - only new/modified files since last scan
        var lastScan = library.LastScan;
        return await ReadFolder(library, contentDirectory, f => IsAudioFile(f) &&
            (f.LastWriteTimeUtc > lastScan || f.CreationTimeUtc > lastScan), found, cancellationToken);
    }

    /// <summary>
    /// The library's files that pass <paramref name="keep"/>. A folder that can't be read (access denied, an I/O
    /// error, a drive gone halfway) logs a warning and throws: the scan stops, and it deletes no tracks. Keep
    /// SearchOption.AllDirectories: EnumerationOptions' default skips what can't be read (IgnoreInaccessible). A
    /// cancelled read throws too: half a folder is never a result.
    /// </summary>
    private async Task<List<FileInfo>> ReadFolder(MusicLibrary library, DirectoryInfo directory, Func<FileInfo, bool> keep,
        ListingCount? found, CancellationToken cancellationToken)
    {
        try
        {
            return await SlowDisk.Read(() => Kept(ListFiles(directory, "*.*", cancellationToken), keep, found).ToList(),
                cancellationToken);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("Can't read library {Directory}. No tracks deleted. {Reason}", library.LibraryPath, e.Message);
            throw;
        }
    }

    private static IEnumerable<FileInfo> Kept(IEnumerable<FileInfo> files, Func<FileInfo, bool> keep, ListingCount? found)
    {
        foreach (var file in files)
        {
            if (!keep(file)) continue;
            found?.Add();
            yield return file;
        }
    }

    /// <summary>Every file under the folder, or an exception: when a folder can't be read, or on cancellation.</summary>
    internal static IEnumerable<FileInfo> ListFiles(DirectoryInfo directory, string pattern, CancellationToken cancellationToken)
    {
        foreach (var file in directory.EnumerateFiles(pattern, SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return file;
        }
    }

    private static bool IsAudioFile(FileInfo file) => IsAudioPath(file.Name);

    public static bool IsAudioPath(string path) => AudioFileFormats.Contains(Path.GetExtension(path));

    /// <summary>
    /// The library's indexed files, and the files it skipped (no audio): path → the write time stored when it was
    /// read. A file whose write time still matches isn't read again.
    /// </summary>
    private async Task<Dictionary<string, DateTime>> IndexedFiles(MusicLibrary library, CancellationToken cancellationToken)
    {
        var files = await _context.AudioFiles
            .Where(f => f.Library.Id == library.Id)
            .Select(f => new { f.FilePath, f.UpdatedAt })
            .ToListAsync(cancellationToken);
        files.AddRange(await _context.SkippedFiles
            .Where(f => f.LibraryId == library.Id)
            .Select(f => new { f.FilePath, UpdatedAt = f.ModifiedAt })
            .ToListAsync(cancellationToken));
        // A path stored twice (cleaned up by the scan's DeleteMissingTracks) mustn't break the lookup
        var indexed = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            if (!indexed.TryGetValue(file.FilePath, out var seen) || file.UpdatedAt > seen)
                indexed[file.FilePath] = file.UpdatedAt;   // the newest copy, as the indexer updates
        }
        return indexed;
    }

    private static bool IsIndexed(Dictionary<string, DateTime> indexed, FileInfo file) =>
        indexed.TryGetValue(file.FullName, out var updatedAt) && updatedAt == file.LastWriteTimeUtc;

    public async IAsyncEnumerable<DirectoryGroup> ScanLibrary(
        MusicLibrary library,
        bool incremental = false,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Starting {Kind} scan of directory: {Directory}", incremental ? "incremental" : "full",
            library.LibraryPath);
        foreach (var group in Group(await ListFiles(library, incremental, null, cancellationToken)))
        {
            yield return group;
        }
    }

    /// <summary>Files from <see cref="ListFiles"/> by folder, as the indexer reads them.</summary>
    public static IEnumerable<DirectoryGroup> Group(IEnumerable<FileInfo> files) =>
        files.GroupBy(f => f.Directory?.FullName ?? "").Select(g => new DirectoryGroup(g.Key, g.ToList()));
}
