using Coral.Database.Models;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services.Indexer;

public static class FileReads
{
    /// <summary>
    /// Has the next scan read these files again: it reads a file whose stored write time differs from the disk's. One
    /// second off is enough, and Recently modified keeps the file's place until the scan. Files an older Coral reset to
    /// DateTime.MinValue already differ, and SQLite would make a date of theirs that .NET can't read.
    /// </summary>
    public static Task<int> ReadAgain(this IQueryable<AudioFile> files, CancellationToken cancellationToken) => files
        .Where(f => f.UpdatedAt > DateTime.MinValue)
        .ExecuteUpdateAsync(set => set.SetProperty(f => f.UpdatedAt, f => f.UpdatedAt.AddSeconds(-1)), cancellationToken);
}
