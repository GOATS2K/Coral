using Coral.Database;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services.Indexer;

/// <summary>A row's new search text.</summary>
public record SearchTextChange(Guid Id, string Text);

/// <summary>
/// Writes the search text of many tracks or albums. The triggers of the SearchRows migration keep the search tables up
/// to date.
/// </summary>
public static class SearchIndex
{
    /// <summary>Writes each change, all of them or none: one transaction, or the caller's.</summary>
    public static async Task Write(CoralDbContext context, IReadOnlyList<SearchTextChange> changes,
        Func<SearchTextChange, Task> write, CancellationToken cancellationToken)
    {
        if (changes.Count == 0)
            return;
        await using var transaction = context.Database.CurrentTransaction == null
            ? await context.Database.BeginTransactionAsync(cancellationToken)
            : null;
        foreach (var change in changes)
            await write(change);
        if (transaction != null) await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// Empties the search tables and fills them again from the search texts, in one transaction. Matches with the same
    /// score are then in the order they were added to the library.
    /// </summary>
    public static async Task Refill(CoralDbContext context, CancellationToken cancellationToken = default)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await context.Database.ExecuteSqlRawAsync("""
            DELETE FROM TrackSearch;
            DELETE FROM TrackSearchRows;
            INSERT INTO TrackSearch (id, search_text) SELECT Id, SearchText FROM Tracks;
            INSERT INTO TrackSearchRows (SearchRow, Id) SELECT rowid, id FROM TrackSearch;

            DELETE FROM AlbumSearch;
            DELETE FROM AlbumSearchRows;
            INSERT INTO AlbumSearch (id, search_text) SELECT Id, SearchText FROM Albums;
            INSERT INTO AlbumSearchRows (SearchRow, Id) SELECT rowid, id FROM AlbumSearch;

            DELETE FROM ArtistSearch;
            DELETE FROM ArtistSearchRows;
            INSERT INTO ArtistSearch (id, search_text) SELECT Id, SearchText FROM Artists;
            INSERT INTO ArtistSearchRows (SearchRow, Id) SELECT rowid, id FROM ArtistSearch;
            """, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
