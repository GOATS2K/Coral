namespace Coral.Desktop.Services;

/// <summary>How a <see cref="MoveJob"/> ended.</summary>
/// <param name="Problem">Why the file is still in its old place; null when it moved, or when the worker stopped it.</param>
/// <param name="Leftover">A file to delete later: the old one while it is in use, or the .part.</param>
internal sealed record MoveResult(string? Problem = null, string? Leftover = null);

/// <summary>
/// Moves one file to the folder in use. It gets its name there only once it is complete and on the drive, and the old one is
/// deleted only after that. So a drive that is full or goes away costs nothing.
/// </summary>
internal static class DownloadMove
{
    public static async Task<MoveResult> Run(MoveJob job, DownloadFiles files, CancellationToken stop)
    {
        if (job.SameDrive)
        {
            try { files.Move(job.From, job.To); }
            catch (Exception e) { return new MoveResult(e.Message); }
            return new MoveResult();
        }
        var part = DownloadList.PartOf(job.To);
        try
        {
            await files.Copy(job.From, part, stop);
            files.Move(part, job.To);
        }
        catch (Exception e)
        {
            var left = files.Remove(part) is null ? null : part;
            return new MoveResult(e is OperationCanceledException ? null : e.Message, left);
        }
        return new MoveResult(Leftover: files.Remove(job.From) is null ? null : job.From);
    }
}
