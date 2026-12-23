using Coral.Database;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services.Indexer;

/// <summary>
/// Sets each track's SortIndex: its 0-based position in its album. Tracks go by disc number (none counts as disc 1),
/// then track number. A track without a track number takes its file's position on that disc instead, in folder order
/// (natural, so "2" before "10"). Ties go by file path.
///
/// Run after every scan, like <see cref="AlbumTypes"/>: an album's tracks can come from several folders and scans.
/// </summary>
public static class AlbumTrackOrder
{
    private const int UpdateChunkSize = 500;

    public record TrackPosition(Guid Id, Guid AlbumId, int? DiscNumber, int? TrackNumber, string FilePath);

    private record SortIndexChange(Guid Id, int SortIndex);

    /// <summary>The album's tracks in order.</summary>
    public static List<TrackPosition> Order(IEnumerable<TrackPosition> albumTracks) =>
        albumTracks
            .GroupBy(t => t.DiscNumber is > 0 ? t.DiscNumber.Value : 1)
            .OrderBy(disc => disc.Key)
            .SelectMany(disc =>
            {
                var files = disc.OrderBy(t => t.FilePath, NaturalStringComparer.Instance).ToList();
                return files
                    .Select((track, fileIndex) => new { track, Number = track.TrackNumber is > 0 ? track.TrackNumber.Value : fileIndex + 1, fileIndex })
                    .OrderBy(t => t.Number)
                    .ThenBy(t => t.fileIndex)
                    .Select(t => t.track);
            })
            .ToList();

    /// <summary>Updates every track whose SortIndex is out of date. Returns how many changed.</summary>
    /// <param name="albumIds">Only these albums (a scan's batch); null: every album.</param>
    public static async Task<int> Refresh(CoralDbContext context, CancellationToken cancellationToken = default,
        IReadOnlyCollection<Guid>? albumIds = null)
    {
        var tracks = await context.Tracks
            .Where(t => albumIds == null || albumIds.Contains(t.AlbumId))
            .Select(t => new { Position = new TrackPosition(t.Id, t.AlbumId, t.DiscNumber, t.TrackNumber, t.AudioFile.FilePath), t.SortIndex })
            .ToListAsync(cancellationToken);
        var current = tracks.ToDictionary(t => t.Position.Id, t => t.SortIndex);

        var changes = tracks
            .Select(t => t.Position)
            .GroupBy(t => t.AlbumId)
            .SelectMany(album => Order(album).Select((track, index) => new SortIndexChange(track.Id, index)))
            .Where(c => current[c.Id] != c.SortIndex)
            .ToList();

        foreach (var byIndex in changes.GroupBy(c => c.SortIndex))
        {
            var sortIndex = byIndex.Key;
            foreach (var chunk in byIndex.Select(c => c.Id).Chunk(UpdateChunkSize))
            {
                await context.Tracks
                    .Where(t => chunk.Contains(t.Id))
                    .ExecuteUpdateAsync(set => set.SetProperty(t => t.SortIndex, sortIndex), cancellationToken);
            }
        }

        return changes.Count;
    }
}

/// <summary>Compares strings as a file browser does: runs of digits by their value, so "2" sorts before "10".</summary>
public class NaturalStringComparer : IComparer<string>
{
    public static readonly NaturalStringComparer Instance = new();

    public int Compare(string? x, string? y)
    {
        if (x == null || y == null)
            return string.Compare(x, y, StringComparison.OrdinalIgnoreCase);

        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            if (char.IsDigit(x[i]) && char.IsDigit(y[j]))
            {
                var startX = i;
                var startY = j;
                while (i < x.Length && char.IsDigit(x[i])) i++;
                while (j < y.Length && char.IsDigit(y[j])) j++;
                var digitsX = x[startX..i].TrimStart('0');
                var digitsY = y[startY..j].TrimStart('0');
                var byValue = digitsX.Length != digitsY.Length
                    ? digitsX.Length.CompareTo(digitsY.Length)
                    : string.CompareOrdinal(digitsX, digitsY);
                if (byValue != 0)
                    return byValue;
                continue;
            }

            var byChar = char.ToUpperInvariant(x[i]).CompareTo(char.ToUpperInvariant(y[j]));
            if (byChar != 0)
                return byChar;
            i++;
            j++;
        }

        var byLength = (x.Length - i).CompareTo(y.Length - j);
        return byLength != 0 ? byLength : string.CompareOrdinal(x, y);
    }
}
