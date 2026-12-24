using Coral.Database;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services.Indexer;

public static class UnusedLabels
{
    /// <summary>Deletes labels no album or track has (after a scan). Returns how many.</summary>
    public static Task<int> Delete(CoralDbContext context, CancellationToken cancellationToken = default)
    {
        // As one list: Tracks has no index on the label, so asking for each label would read all tracks each time
        var ofTracks = context.Tracks.Where(t => t.OwnLabelId != null).Select(t => t.OwnLabelId!.Value).Distinct();
        return context.RecordLabels
            .Where(l => !context.Albums.Any(a => a.LabelId == l.Id) && !ofTracks.Contains(l.Id))
            .ExecuteDeleteAsync(cancellationToken);
    }
}
