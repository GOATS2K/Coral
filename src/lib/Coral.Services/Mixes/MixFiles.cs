using Coral.Database;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services.Mixes;

/// <summary>
/// Keeps each tracklist with its file. A moved file is a new track to Coral, so after a scan a tracklist without a track
/// looks for the file's new one, and a line without a track for its tune's.
/// </summary>
public class MixFiles(CoralDbContext context, IMixEvents events)
{
    private sealed record MixFile(Guid TrackId, decimal Size, int Duration, string Path)
    {
        public string Name { get; } = System.IO.Path.GetFileName(Path);
    }

    public async Task FollowAsync(CancellationToken cancellationToken = default)
    {
        var lists = await context.MixTracklists.AsNoTracking().ToListAsync(cancellationToken);
        if (lists.Count == 0) return;
        var files = (await context.Tracks.Where(t => t.DurationInSeconds >= MixService.MinDurationSeconds)
                .Select(t => new { t.Id, t.AudioFile.FileSizeInBytes, t.DurationInSeconds, t.AudioFile.FilePath }).ToListAsync(cancellationToken))
            .Select(t => new MixFile(t.Id, t.FileSizeInBytes, t.DurationInSeconds, t.FilePath)).ToDictionary(f => f.TrackId);

        // A tag or cover edit keeps the track and changes the size
        foreach (var list in lists)
            if (list.TrackId is { } id && files.Remove(id, out var file) &&
                (list.FileSizeInBytes != file.Size || list.DurationInSeconds != file.Duration || list.FileName != file.Name))
                await Set(list.Id, file, cancellationToken);

        foreach (var list in lists.Where(l => l.TrackId == null))
        {
            var length = files.Values.Where(f => f.Duration == list.DurationInSeconds).ToList();
            var same = length.Where(f => f.Size == list.FileSizeInBytes).ToList();
            if (same.Count > 1) same = same.Where(f => f.Name == list.FileName).ToList();
            // Its tags were edited and it was moved between two scans
            if (same.Count == 0) same = length.Where(f => f.Name == list.FileName).ToList();
            if (same.Count != 1) continue;
            files.Remove(same[0].TrackId);
            await Set(list.Id, same[0], cancellationToken);
            await events.Changed(same[0].TrackId);
        }
        await FindTunesAsync(cancellationToken);
    }

    private Task Set(Guid id, MixFile file, CancellationToken cancellationToken) => context.MixTracklists.Where(m => m.Id == id)
        .ExecuteUpdateAsync(set => set.SetProperty(m => m.TrackId, file.TrackId).SetProperty(m => m.FileSizeInBytes, file.Size)
            .SetProperty(m => m.DurationInSeconds, file.Duration).SetProperty(m => m.FileName, file.Name), cancellationToken);

    /// <summary>A line known by name only gets the library's track of the same artist and title.</summary>
    private async Task FindTunesAsync(CancellationToken cancellationToken)
    {
        var lines = await context.MixTunes.AsNoTracking().Where(t => t.TrackId == null && t.Title != null && t.Artist != null)
            .Select(t => new { t.Id, t.Artist, t.Title, t.MixTracklistId, Mix = t.MixTracklist.TrackId }).ToListAsync(cancellationToken);
        if (lines.Count == 0) return;
        var titles = lines.Select(l => l.Title!).Distinct().ToList();
        var tracks = await context.Tracks.Where(t => titles.Contains(t.Title)).OrderBy(t => t.CreatedAt).ReadTunesAsync(cancellationToken);
        foreach (var mix in lines.GroupBy(l => new { l.MixTracklistId, l.Mix }))
        {
            var found = 0;
            foreach (var line in mix)
            {
                var track = tracks.FirstOrDefault(t => t.Title == line.Title && string.Equals(t.Artist, line.Artist, StringComparison.OrdinalIgnoreCase));
                if (track == null) continue;
                found += await context.MixTunes.Where(t => t.Id == line.Id && t.TrackId == null)
                    .ExecuteUpdateAsync(set => set.SetProperty(t => t.TrackId, track.Id), cancellationToken);
            }
            if (found == 0) continue;
            await context.MixTracklists.Where(m => m.Id == mix.Key.MixTracklistId)
                .ExecuteUpdateAsync(set => set.SetProperty(m => m.Revision, m => m.Revision + 1), cancellationToken);
            if (mix.Key.Mix is { } trackId) await events.Changed(trackId);
        }
    }
}
