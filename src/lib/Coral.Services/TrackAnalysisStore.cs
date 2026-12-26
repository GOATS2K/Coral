using Coral.Database;
using Coral.Database.Models;
using Coral.Inference;
using Coral.Services.Helpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Coral.Services;

/// <summary>Saves what the analysis found besides the embedding: the estimated key and BPM, the mood, valence
/// and energy.</summary>
public static class TrackAnalysisStore
{
    /// <summary>
    /// Stores the mood, valence and energy (only when the track has none), and the estimated key and BPM unless they
    /// came from a tag. The BPM is written as the reading (half, as is or double) the album's or genre's BPM tags
    /// agree with (<see cref="LibraryTempo"/>). Logs a warning
    /// when the track has no row: the scan queues a track only once it is saved, so that should not happen.
    /// </summary>
    public static async Task SaveAsync(CoralDbContext context, Guid trackId, TrackAnalysis analysis, ILogger logger,
        CancellationToken cancellationToken = default)
    {
        if (analysis.Key == null && analysis.Mood == null && analysis.Bpm == null && analysis.ValenceEnergy == null)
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

        if (analysis.Bpm is { } estimate)
        {
            var bpm = await MatchLibraryAsync(context, trackId, estimate, cancellationToken);
            updated += await context.Tracks
                .Where(t => t.Id == trackId && t.BpmSource != BpmSource.Tag)
                .ExecuteUpdateAsync(u => u
                    .SetProperty(t => t.Bpm, bpm)
                    .SetProperty(t => t.BpmSource, BpmSource.Estimated), cancellationToken);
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

        if (analysis.ValenceEnergy is { } valenceEnergy)
        {
            // Only on a track with none: the user may have imported values from another tool, and an analysis
            // (a scan or Analyse again) keeps them.
            updated += await context.Tracks
                .Where(t => t.Id == trackId && t.Valence == null && t.Energy == null)
                .ExecuteUpdateAsync(u => u
                    .SetProperty(t => t.Valence, valenceEnergy.Valence)
                    .SetProperty(t => t.Energy, valenceEnergy.Energy), cancellationToken);
        }

        // A key from a tag updates no row on purpose, so check that the track is there
        if (updated == 0 && !await context.Tracks.AnyAsync(t => t.Id == trackId, cancellationToken))
            logger.LogWarning("Track {TrackId} is not in the database. Its key, BPM, mood, valence and energy are not saved.", trackId);
    }

    /// <summary>
    /// The estimate as the album's tag BPMs read it, or else its artists', or else the genre's (<see cref="LibraryTempo.Choose"/>).
    /// </summary>
    private static async Task<double> MatchLibraryAsync(CoralDbContext context, Guid trackId, BpmEstimate estimate,
        CancellationToken cancellationToken)
    {
        var track = await context.Tracks
            .Where(t => t.Id == trackId)
            .Select(t => new { t.AlbumId, t.GenreId, Genre = t.Genre!.Name })
            .FirstOrDefaultAsync(cancellationToken);
        if (track == null) return estimate.Bpm;

        var nearTags = await TagBpms(context.Tracks.Where(t => t.AlbumId == track.AlbumId && t.Id != trackId))
            .ToListAsync(cancellationToken);
        if (nearTags.Count < LibraryTempo.MinNearTags)
        {
            var artists = context.Tracks.Where(t => t.Id == trackId).SelectMany(t => t.ArtistLinks).Select(l => l.ArtistWithRole.ArtistId);
            nearTags = await TagBpms(context.Tracks.Where(t => t.Id != trackId
                    && t.ArtistLinks.Any(l => artists.Contains(l.ArtistWithRole.ArtistId))))
                .ToListAsync(cancellationToken);
        }
        IReadOnlyCollection<double> genreTags = nearTags.Count >= LibraryTempo.MinNearTags || track.GenreId == null
            ? []
            : await TagBpms(context.Tracks.Where(t => t.GenreId == track.GenreId && t.Id != trackId))
                .ToListAsync(cancellationToken);
        if (genreTags.Count == 0) genreTags = LibraryTempo.UsualTempos(track.Genre);
        return LibraryTempo.Choose(estimate.Bpm, nearTags, genreTags, estimate.Faster);
    }

    private static IQueryable<double> TagBpms(IQueryable<Track> tracks) => tracks
        .Where(t => t.BpmSource == BpmSource.Tag && t.Bpm != null)
        .Select(t => t.Bpm!.Value);
}
