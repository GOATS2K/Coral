using Coral.Database;
using Coral.Services.Indexer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Coral.Services.DataMigrations;

/// <summary>
/// Gives the albums of a folder's first scan, made before a scan did this itself, the oldest date of their files
/// (<see cref="FileDates"/>). Reads only the files' dates, no audio. Coral kept no record of when a first scan ended, so
/// it is found from the albums' own dates: the albums that came in one run, seconds apart, starting when the folder was
/// added. An album that came later, or that shares tracks with another folder, keeps its date. So does every album of
/// a folder whose first scan can't be found. A date only ever moves back.
/// </summary>
public class DateFirstScanAlbums : IDataMigration
{
    private const int BatchSize = 500;

    /// <summary>The longest wait between two albums of one scan, and between adding a folder and its first album.</summary>
    private static readonly TimeSpan Gap = TimeSpan.FromMinutes(10);

    public string Id => "2026_12_23_01_DateFirstScanAlbums";

    public string Description => "Date the albums of each folder's first scan by their files";

    private record LibraryRow(Guid Id, string LibraryPath, DateTime CreatedAt, DateTime LastScan);
    private record AlbumRow(Guid Id, DateTime CreatedAt);
    private record FileRow(Guid AlbumId, string FilePath, DateTime UpdatedAt);

    public async Task Run(IServiceProvider services, CancellationToken cancellationToken)
    {
        var context = services.GetRequiredService<CoralDbContext>();
        var logger = services.GetRequiredService<ILogger<DateFirstScanAlbums>>();

        var libraries = await context.MusicLibraries.AsNoTracking()
            .Where(l => l.LastScan != default)
            .Select(l => new LibraryRow(l.Id, l.LibraryPath, l.CreatedAt, l.LastScan))
            .ToListAsync(cancellationToken);

        foreach (var library in libraries)
        {
            var albums = await context.Albums.AsNoTracking()
                .Where(a => a.Tracks.Any() && a.Tracks.All(t => t.AudioFile.LibraryId == library.Id))
                .Select(a => new AlbumRow(a.Id, a.CreatedAt))
                .ToListAsync(cancellationToken);
            var firstScan = FirstScan(albums, library.CreatedAt, library.LastScan);
            if (firstScan.Count == 0)
            {
                logger.LogInformation("Found no first scan of {Path}. Kept the dates of its {Count} albums.",
                    library.LibraryPath, albums.Count);
                continue;
            }

            var dated = 0;
            foreach (var batch in firstScan.Chunk(BatchSize))
            {
                var ids = batch.Select(a => a.Id).ToList();
                var files = await context.Tracks.AsNoTracking()
                    .Where(t => ids.Contains(t.AlbumId))
                    .Select(t => new FileRow(t.AlbumId, t.AudioFile.FilePath, t.AudioFile.UpdatedAt))
                    .ToListAsync(cancellationToken);
                var oldest = new Dictionary<Guid, DateTime>();
                foreach (var file in files)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (FileDate(file) is not { } date) continue;
                    if (!oldest.TryGetValue(file.AlbumId, out var known) || date < known) oldest[file.AlbumId] = date;
                }

                foreach (var album in batch)
                {
                    if (!oldest.TryGetValue(album.Id, out var date) || date >= album.CreatedAt) continue;
                    var id = album.Id;
                    dated += await context.Albums.Where(a => a.Id == id && a.CreatedAt > date)
                        .ExecuteUpdateAsync(set => set.SetProperty(a => a.CreatedAt, date), cancellationToken);
                }
            }

            logger.LogInformation("Dated {Dated} of {FirstScan} albums from the first scan of {Path} by their files. Kept {Kept}.",
                dated, firstScan.Count, library.LibraryPath, albums.Count - dated);
        }
    }

    /// <summary>
    /// The albums of the folder's first scan: from the first one added since the folder (within <see cref="Gap"/> of
    /// it), each next one within the gap of the one before, up to the last finished scan. Empty when the first album
    /// came too late to tell.
    /// </summary>
    private static List<AlbumRow> FirstScan(IEnumerable<AlbumRow> albums, DateTime libraryAdded, DateTime lastScan)
    {
        // A difference, never libraryAdded minus a minute: a folder with no date of its own (an old install) is year 1
        var ordered = albums.Where(a => a.CreatedAt - libraryAdded >= -TimeSpan.FromMinutes(1))
            .OrderBy(a => a.CreatedAt).ToList();
        var result = new List<AlbumRow>();
        if (ordered.Count == 0 || ordered[0].CreatedAt - libraryAdded >= Gap) return result;
        foreach (var album in ordered)
        {
            if (album.CreatedAt > lastScan) break;
            if (result.Count > 0 && album.CreatedAt - result[^1].CreatedAt >= Gap) break;
            result.Add(album);
        }
        return result;
    }

    /// <summary>The file's date on disk. A file that isn't there (a folder offline) has its modified date as stored.</summary>
    private static DateTime? FileDate(FileRow file)
    {
        var info = new FileInfo(file.FilePath);
        if (info.Exists) return FileDates.Added(info);
        var stored = DateTime.SpecifyKind(file.UpdatedAt, DateTimeKind.Utc);
        return FileDates.Added(stored, stored, DateTime.UtcNow);
    }
}
