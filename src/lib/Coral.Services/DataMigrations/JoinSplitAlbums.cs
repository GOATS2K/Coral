using Coral.Database;
using Coral.Services.Indexer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Coral.Services.DataMigrations;

/// <summary>
/// Joins the albums that scans before <see cref="AlbumJoins"/> split (compilations, iTunes and iPod folders), with the
/// rules a scan uses now and from the database alone: no file is read, and a folder that is offline joins too. A scan
/// afterwards finds every album as one scan of the same files makes it, and changes nothing.
/// <para>
/// Each library's tracks move in one transaction, so no album is ever half joined. Stopped between that and the tidy up
/// after it, the next start runs it again: the joins are done, and the tidy up (empty albums, credits, search text)
/// runs in full. After <see cref="DateFirstScanAlbums"/>, so a joined album keeps the oldest date of its pieces.
/// </para>
/// </summary>
public class JoinSplitAlbums : IDataMigration
{
    public string Id => "2026_12_23_02_JoinSplitAlbums";

    public string Description => "Join albums that a scan split";

    public async Task Run(IServiceProvider services, CancellationToken cancellationToken)
    {
        var context = services.GetRequiredService<CoralDbContext>();
        var indexer = services.GetRequiredService<IIndexerService>();
        var logger = services.GetRequiredService<ILogger<JoinSplitAlbums>>();

        var libraries = await context.MusicLibraries.AsNoTracking()
            .Where(l => l.LastScan != default)
            .OrderBy(l => l.CreatedAt).ThenBy(l => l.Id)
            .ToListAsync(cancellationToken);

        foreach (var library in libraries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = await indexer.JoinAlbums(library, cancellationToken);
            logger.LogInformation("Joined {Joined} and split {Split} albums in {Path}",
                result.Joined, result.SplitBack, library.LibraryPath);
        }
    }
}
