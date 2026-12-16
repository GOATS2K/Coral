using Coral.Database;
using Coral.Database.Models;
using Coral.Inference;
using Coral.Services.Helpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Coral.Services;

/// <summary>Saves what the analysis found besides the embedding: the estimated key and the mood.</summary>
public static class TrackAnalysisStore
{
    /// <summary>
    /// Stores the mood, and the estimated key unless the track's key came from a tag. Logs a warning when the track
    /// has no row: the scan queues a track only once it is saved, so that should not happen.
    /// </summary>
    public static async Task SaveAsync(CoralDbContext context, Guid trackId, TrackAnalysis analysis, ILogger logger,
        CancellationToken cancellationToken = default)
    {
        if (analysis.Key == null && analysis.Mood == null)
            return;

        var updated = 0;
        if (analysis.Key is { } key)
        {
            var camelot = MusicalKeys.FromPitchClass(key.Tonic, key.Minor);
            updated += await context.Tracks
                .Where(t => t.Id == trackId && t.MusicalKeySource != MusicalKeySource.Tag)
                .ExecuteUpdateAsync(u => u
                    .SetProperty(t => t.MusicalKey, camelot)
                    .SetProperty(t => t.MusicalKeySource, MusicalKeySource.Estimated), cancellationToken);
        }

        if (analysis.Mood is { } mood)
        {
            updated += await context.Tracks
                .Where(t => t.Id == trackId)
                .ExecuteUpdateAsync(u => u
                    .SetProperty(t => t.MoodAggressive, mood.Aggressive)
                    .SetProperty(t => t.MoodRelaxed, mood.Relaxed)
                    .SetProperty(t => t.MoodHappy, mood.Happy), cancellationToken);
        }

        // A key from a tag updates no row on purpose, so check that the track is there
        if (updated == 0 && !await context.Tracks.AnyAsync(t => t.Id == trackId, cancellationToken))
            logger.LogWarning("Track {TrackId} is not in the database. Its key and mood are not saved.", trackId);
    }
}
