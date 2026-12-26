using Coral.Database;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services.Tagging;

/// <summary>Reads the tags changed only in Coral.</summary>
public static class TagOverrideStore
{
    /// <summary>A library's Coral-only tags by file path: key → value (null removes the tag).</summary>
    public static async Task<Dictionary<string, Dictionary<string, string?>>> ByPath(CoralDbContext context, Guid libraryId,
        CancellationToken cancellationToken)
    {
        var rows = await context.TagOverrides
            .Where(o => o.Track.AudioFile.LibraryId == libraryId && o.Key != TagKeys.Cover)
            .Select(o => new { o.Track.AudioFile.FilePath, o.Key, o.Value })
            .ToListAsync(cancellationToken);
        return rows.GroupBy(r => r.FilePath)
            .ToDictionary(g => g.Key, g => g.ToDictionary(r => r.Key, r => r.Value));
    }

    /// <summary>The Coral-only tags of some tracks: track id → key → row.</summary>
    public static async Task<Dictionary<Guid, Dictionary<string, Database.Models.TagOverride>>> ForTracks(CoralDbContext context,
        IReadOnlyCollection<Guid> trackIds, CancellationToken cancellationToken)
    {
        var rows = await context.TagOverrides.Where(o => trackIds.Contains(o.TrackId)).ToListAsync(cancellationToken);
        return rows.GroupBy(r => r.TrackId).ToDictionary(g => g.Key, g => g.ToDictionary(r => r.Key));
    }
}
