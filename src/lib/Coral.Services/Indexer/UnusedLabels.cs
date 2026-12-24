using Coral.Database;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services.Indexer;

public static class UnusedLabels
{
    /// <summary>Deletes labels no album or track has (after a scan). Returns how many.</summary>
    public static Task<int> Delete(CoralDbContext context, CancellationToken cancellationToken = default) =>
        context.RecordLabels
            .Where(l => !context.Albums.Any(a => a.LabelId == l.Id) && !context.Tracks.Any(t => t.OwnLabelId == l.Id))
            .ExecuteDeleteAsync(cancellationToken);
}
