using System.Text.Json;
using Coral.Database;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services.Indexer;

/// <summary>A row's new search text.</summary>
public record SearchTextChange(Guid Id, string Text);

/// <summary>
/// Writes the search text of many tracks or albums. The triggers of AddFts5Search keep the search tables up to date, but
/// for each changed row they read the whole search table (its id has no index): about 30 ms a track in a big library.
/// So for many rows the trigger is left out and the search table changes once, in one transaction that puts the
/// trigger back.
/// </summary>
public static class SearchIndex
{
    /// <summary>With no more rows than this, the trigger is as fast.</summary>
    private const int Few = 10;

    private const string TracksTrigger = """
        CREATE TRIGGER Tracks_fts_au AFTER UPDATE OF SearchText ON Tracks BEGIN
            DELETE FROM TrackSearch WHERE id = old.Id;
            INSERT INTO TrackSearch(id, search_text) VALUES (new.Id, new.SearchText);
        END;
        """;

    private const string AlbumsTrigger = """
        CREATE TRIGGER Albums_fts_au AFTER UPDATE OF SearchText ON Albums BEGIN
            DELETE FROM AlbumSearch WHERE id = old.Id;
            INSERT INTO AlbumSearch(id, search_text) VALUES (new.Id, new.SearchText);
        END;
        """;

    public static Task UpdateTracks(CoralDbContext context, IReadOnlyList<SearchTextChange> changes, CancellationToken cancellationToken) =>
        Update(context, changes, change => context.Tracks.Where(t => t.Id == change.Id)
                .ExecuteUpdateAsync(set => set.SetProperty(t => t.SearchText, change.Text), cancellationToken),
            "DROP TRIGGER IF EXISTS Tracks_fts_au;",
            "DELETE FROM TrackSearch WHERE id IN (SELECT value FROM json_each({0}));",
            "INSERT INTO TrackSearch(id, search_text) SELECT Id, SearchText FROM Tracks WHERE Id IN (SELECT value FROM json_each({0}));",
            TracksTrigger, cancellationToken);

    public static Task UpdateAlbums(CoralDbContext context, IReadOnlyList<SearchTextChange> changes, CancellationToken cancellationToken) =>
        Update(context, changes, change => context.Albums.Where(a => a.Id == change.Id)
                .ExecuteUpdateAsync(set => set.SetProperty(a => a.SearchText, change.Text), cancellationToken),
            "DROP TRIGGER IF EXISTS Albums_fts_au;",
            "DELETE FROM AlbumSearch WHERE id IN (SELECT value FROM json_each({0}));",
            "INSERT INTO AlbumSearch(id, search_text) SELECT Id, SearchText FROM Albums WHERE Id IN (SELECT value FROM json_each({0}));",
            AlbumsTrigger, cancellationToken);

    private static async Task Update(CoralDbContext context, IReadOnlyList<SearchTextChange> changes, Func<SearchTextChange, Task<int>> write,
        string dropTrigger, string deleteRows, string insertRows, string createTrigger, CancellationToken cancellationToken)
    {
        if (changes.Count <= Few)
        {
            foreach (var change in changes)
                await write(change);
            return;
        }

        await using var transaction = context.Database.CurrentTransaction == null
            ? await context.Database.BeginTransactionAsync(cancellationToken)
            : null;
        await context.Database.ExecuteSqlRawAsync(dropTrigger, cancellationToken);
        foreach (var change in changes)
            await write(change);
        // EF stores ids in capitals
        var ids = JsonSerializer.Serialize(changes.Select(c => c.Id.ToString().ToUpperInvariant()));
        await context.Database.ExecuteSqlRawAsync(deleteRows, [ids], cancellationToken);
        await context.Database.ExecuteSqlRawAsync(insertRows, [ids], cancellationToken);
        await context.Database.ExecuteSqlRawAsync(createTrigger, cancellationToken);
        if (transaction != null) await transaction.CommitAsync(cancellationToken);
    }
}
