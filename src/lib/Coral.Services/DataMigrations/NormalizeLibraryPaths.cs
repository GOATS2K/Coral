using Coral.Database;
using Coral.Services.Indexer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Coral.Services.DataMigrations;

/// <summary>
/// Stores each music folder's path in its normal spelling (<see cref="LibraryPaths.Normalize"/>). A scan stores files
/// under <see cref="Path.GetFullPath(string)"/>, so their paths only change where a Windows 8.3 short name becomes its
/// long name: they're moved with the folder, and every track keeps its id. A library whose folder another library has
/// already is left as it is: both keep their tracks, and a scan of one never deletes the other's.
/// </summary>
public class NormalizeLibraryPaths : IDataMigration
{
    public string Id => "2026_12_22_01_NormalizeLibraryPaths";

    public string Description => "Store each music folder's path in one spelling";

    public async Task Run(IServiceProvider services, CancellationToken cancellationToken)
    {
        var context = services.GetRequiredService<CoralDbContext>();
        var logger = services.GetRequiredService<ILogger<NormalizeLibraryPaths>>();

        var libraries = await context.MusicLibraries.Where(l => l.LibraryPath != "")
            .OrderBy(l => l.CreatedAt).ThenBy(l => l.Id).ToListAsync(cancellationToken);
        // Paths already normal first: they keep their folder
        var taken = libraries.Where(l => l.LibraryPath == LibraryPaths.Normalize(l.LibraryPath))
            .Select(l => l.LibraryPath).ToHashSet(LibraryPaths.Comparer);

        foreach (var library in libraries)
        {
            var old = library.LibraryPath;
            var normal = LibraryPaths.Normalize(old);
            if (old == normal)
                continue;
            if (!taken.Add(normal))
            {
                logger.LogWarning("Music folder {Path} is also added as {Other}. Kept both.", old, normal);
                continue;
            }

            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            // The files' folder as a scan spelled it: the full path of the old spelling
            var from = Path.TrimEndingDirectorySeparator(Path.GetFullPath(old)) + Path.DirectorySeparatorChar;
            var to = Path.TrimEndingDirectorySeparator(normal) + Path.DirectorySeparatorChar;
            if (from != to)
            {
                var id = library.Id;
                await context.AudioFiles
                    .Where(f => f.LibraryId == id && f.FilePath.StartsWith(from))
                    .ExecuteUpdateAsync(set => set.SetProperty(f => f.FilePath, f => to + f.FilePath.Substring(from.Length)),
                        cancellationToken);
                await context.SkippedFiles
                    .Where(f => f.LibraryId == id && f.FilePath.StartsWith(from))
                    .ExecuteUpdateAsync(set => set.SetProperty(f => f.FilePath, f => to + f.FilePath.Substring(from.Length)),
                        cancellationToken);
            }
            library.LibraryPath = normal;
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            logger.LogInformation("Music folder {Old} is now stored as {New}", old, normal);
        }
    }
}
