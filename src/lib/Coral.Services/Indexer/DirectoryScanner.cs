using Coral.Database;
using Coral.Database.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Coral.Services.Indexer;

public interface IDirectoryScanner
{
    Task<int> CountFiles(MusicLibrary library, bool incremental = false);
    IAsyncEnumerable<DirectoryGroup> ScanLibrary(MusicLibrary library, bool incremental = false);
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

    public async Task<int> CountFiles(MusicLibrary library, bool incremental = false)
    {
        var contentDirectory = new DirectoryInfo(library.LibraryPath);
        if (!contentDirectory.Exists)
        {
            return 0;   // ScanLibrary logs it
        }

        if (!incremental)
        {
            // Match ScanLibrary logic - count only files that need processing
            var indexed = await IndexedFiles(library);
            return ReadFolder(library, contentDirectory, f => IsAudioFile(f) && !IsIndexed(indexed, f)).Count;
        }

        // Incremental mode - count only new/modified files since last scan
        return ReadFolder(library, contentDirectory, f => IsAudioFile(f) &&
            (f.LastWriteTimeUtc > library.LastScan || f.CreationTimeUtc > library.LastScan)).Count;
    }

    /// <summary>
    /// The library's files that pass <paramref name="keep"/>. A folder that can't be read (access denied, an I/O
    /// error, a drive gone halfway) logs a warning and throws: the scan stops, and it deletes no tracks. Keep
    /// SearchOption.AllDirectories: EnumerationOptions' default skips what can't be read (IgnoreInaccessible).
    /// </summary>
    private List<FileInfo> ReadFolder(MusicLibrary library, DirectoryInfo directory, Func<FileInfo, bool> keep)
    {
        try
        {
            return directory.EnumerateFiles("*.*", SearchOption.AllDirectories).Where(keep).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("Can't read library {Directory}. No tracks deleted. {Reason}", library.LibraryPath, e.Message);
            throw;
        }
    }

    private static bool IsAudioFile(FileInfo file) => IsAudioPath(file.Name);

    public static bool IsAudioPath(string path) => AudioFileFormats.Contains(Path.GetExtension(path));

    /// <summary>
    /// The library's indexed files, and the files it skipped (no audio): path → the write time stored when it was
    /// read. A file whose write time still matches isn't read again.
    /// </summary>
    private async Task<Dictionary<string, DateTime>> IndexedFiles(MusicLibrary library)
    {
        var files = await _context.AudioFiles
            .Where(f => f.Library.Id == library.Id)
            .Select(f => new { f.FilePath, f.UpdatedAt })
            .ToListAsync();
        files.AddRange(await _context.SkippedFiles
            .Where(f => f.LibraryId == library.Id)
            .Select(f => new { f.FilePath, UpdatedAt = f.ModifiedAt })
            .ToListAsync());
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
        bool incremental = false)
    {
        var contentDirectory = new DirectoryInfo(library.LibraryPath);
        if (!contentDirectory.Exists)
        {
            _logger.LogWarning("Library {Directory} is unreachable. Kept its tracks.", library.LibraryPath);
            yield break;
        }

        if (!incremental)
        {
            _logger.LogInformation("Starting full scan of directory: {Directory}", library.LibraryPath);
            var indexed = await IndexedFiles(library);

            // Group files by directory, yield each group
            var groups = ReadFolder(library, contentDirectory, f => IsAudioFile(f) && !IsIndexed(indexed, f))
                .GroupBy(f => f.Directory?.FullName ?? "");

            foreach (var group in groups)
            {
                yield return new DirectoryGroup(group.Key, group.ToList());
            }
        }
        else
        {
            _logger.LogInformation("Starting incremental scan of directory: {Directory}", library.LibraryPath);

            var groups = ReadFolder(library, contentDirectory, f => IsAudioFile(f) &&
                           (f.LastWriteTimeUtc > library.LastScan || f.CreationTimeUtc > library.LastScan))
                .GroupBy(f => f.Directory?.FullName ?? "");

            foreach (var group in groups)
            {
                yield return new DirectoryGroup(group.Key, group.ToList());
            }
        }
    }
}
