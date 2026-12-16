using Coral.Database;
using Coral.Database.Models;
using Coral.Inference;
using Coral.Services.Helpers;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services;

/// <summary>Saves what the analysis found besides the embedding: the estimated key and the mood.</summary>
public static class TrackAnalysisStore
{
    /// <summary>Stores the mood, and the estimated key unless the track's key came from a tag.</summary>
    public static async Task SaveAsync(CoralDbContext context, Guid trackId, TrackAnalysis analysis,
        CancellationToken cancellationToken = default)
    {
        if (analysis.Key is { } key)
        {
            var camelot = MusicalKeys.FromPitchClass(key.Tonic, key.Minor);
            await context.Tracks
                .Where(t => t.Id == trackId && t.MusicalKeySource != MusicalKeySource.Tag)
                .ExecuteUpdateAsync(u => u
                    .SetProperty(t => t.MusicalKey, camelot)
                    .SetProperty(t => t.MusicalKeySource, MusicalKeySource.Estimated), cancellationToken);
        }

        if (analysis.Mood is { } mood)
        {
            await context.Tracks
                .Where(t => t.Id == trackId)
                .ExecuteUpdateAsync(u => u
                    .SetProperty(t => t.MoodAggressive, mood.Aggressive)
                    .SetProperty(t => t.MoodRelaxed, mood.Relaxed)
                    .SetProperty(t => t.MoodHappy, mood.Happy), cancellationToken);
        }
    }
}
