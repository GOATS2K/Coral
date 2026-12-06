using Coral.Database;
using Coral.Database.Models;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services.Indexer;

public static class UnusedGenres
{
    /// <summary>Deletes genres no track lists (after a scan). Returns how many.</summary>
    public static Task<int> Delete(CoralDbContext context, CancellationToken cancellationToken = default) =>
        context.Genres
            .Where(g => !context.Tracks.Any(t => t.GenreId == g.Id)
                        && !context.Set<TrackGenre>().Any(l => l.GenreId == g.Id))
            .ExecuteDeleteAsync(cancellationToken);
}
