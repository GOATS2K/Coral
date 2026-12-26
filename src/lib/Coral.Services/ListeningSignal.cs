using Coral.Database;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services;

/// <summary>What one recommended play says about its track.</summary>
public enum PlayVerdict
{
    Neutral,
    /// <summary>Heard, for under <see cref="ListeningSignal.SkipSeconds"/>.</summary>
    Skipped,
    /// <summary>The play counts (<see cref="PlayCounting"/>).</summary>
    Liked,
}

/// <summary>A play started from a recommendation, with a listened time.</summary>
public sealed record SignalPlay(Guid TrackId, int ListenedSeconds, int DurationSeconds, DateTime PlayedAt);

/// <summary>
/// The listening signal for one candidate. <paramref name="Skips"/>: its skips, each faded by age, at most
/// <see cref="ListeningSignal.MaxSkipWeight"/>. <paramref name="Liked"/>: from 0 to 1, how close it is to a liked
/// track (1 is the liked track itself, freshly liked).
/// </summary>
public sealed record TrackSignal(double Skips, double Liked);

/// <summary>
/// The user's listening signal for track recommendations: plays started from a recommendation (a play with a seed
/// track or seed playlist) and a listened time. Under <see cref="SkipSeconds"/> is a skip, a play that counts is a
/// like, anything between says nothing. One signal for every list, whatever seed the play came from. A skip moves its
/// track down; a like moves tracks close to it up a little. Both fade with <see cref="HalfLifeDays"/>. The lists stay
/// the seed's: the signal only reorders the seed's own candidates, and it is small next to their distance to the
/// seed. Every constant of the signal is here.
/// </summary>
public static class ListeningSignal
{
    /// <summary>A recommended play heard for less than this is a skip, unless it counts (a very short track).</summary>
    public const int SkipSeconds = 30;

    /// <summary>A skip or like weighs half after this many days, a quarter after twice as many.</summary>
    public const double HalfLifeDays = 30;

    /// <summary>Plays older than this are not read: they would weigh under 1/64.</summary>
    public const int WindowDays = 180;

    /// <summary>A track's skips add up to at most this weight (three fresh skips).</summary>
    public const double MaxSkipWeight = 3;

    /// <summary>The most liked tracks read, the heaviest first.</summary>
    public const int MaxLikedTracks = 50;

    /// <summary>Candidates within this cosine distance of a liked track move up; the closer, the more.</summary>
    public const double LikeRadius = 0.2;

    /// <summary>Track lists (More like this, autoplay, radio): added to the cost, in cosine distance, per skip weight.</summary>
    public const double TrackSkipCost = 0.015;

    /// <summary>
    /// Track lists: taken off the cost at full closeness to a liked track. Below the same-artist penalty, so a like
    /// only reorders near neighbours.
    /// </summary>
    public const double TrackLikeBonus = 0.01;

    /// <summary>Playlist recommendations: added to the score (mood units, key mismatch 0.3) per skip weight.</summary>
    public const double PlaylistSkipCost = 0.05;

    /// <summary>Playlist recommendations: taken off the score at full closeness to a liked track.</summary>
    public const double PlaylistLikeBonus = 0.03;

    public static double TrackCost(TrackSignal? signal) =>
        signal == null ? 0 : TrackSkipCost * signal.Skips - TrackLikeBonus * signal.Liked;

    public static double PlaylistCost(TrackSignal? signal) =>
        signal == null ? 0 : PlaylistSkipCost * signal.Skips - PlaylistLikeBonus * signal.Liked;

    /// <summary>
    /// A play that counts is liked. One under <see cref="SkipSeconds"/> is skipped once it is over (started at least
    /// the track's length ago). One of 0 s says nothing: a player that can't play goes through track after track.
    /// </summary>
    public static PlayVerdict Classify(SignalPlay play, DateTime now)
    {
        if (PlayCounting.Counts(play.ListenedSeconds, play.DurationSeconds)) return PlayVerdict.Liked;
        if (play.ListenedSeconds is > 0 and < SkipSeconds && play.PlayedAt.AddSeconds(play.DurationSeconds) <= now)
            return PlayVerdict.Skipped;
        return PlayVerdict.Neutral;
    }

    /// <summary>0.5 to the power of the play's age in half-lives. A play from the future weighs 1.</summary>
    public static double Weight(DateTime playedAt, DateTime now) =>
        Math.Pow(0.5, Math.Max(0, (now - playedAt).TotalDays) / HalfLifeDays);

    /// <summary>A track's skip weights summed, at most <see cref="MaxSkipWeight"/>.</summary>
    public static Dictionary<Guid, double> Skips(IEnumerable<SignalPlay> plays, DateTime now) =>
        plays.Where(p => Classify(p, now) == PlayVerdict.Skipped)
            .GroupBy(p => p.TrackId)
            .ToDictionary(g => g.Key, g => Math.Min(MaxSkipWeight, g.Sum(p => Weight(p.PlayedAt, now))));

    /// <summary>The <see cref="MaxLikedTracks"/> heaviest liked tracks, each with its like weights summed, at most 1.</summary>
    public static Dictionary<Guid, double> Likes(IEnumerable<SignalPlay> plays, DateTime now) =>
        plays.Where(p => Classify(p, now) == PlayVerdict.Liked)
            .GroupBy(p => p.TrackId)
            .Select(g => new { g.Key, Weight = Math.Min(1, g.Sum(p => Weight(p.PlayedAt, now))) })
            .OrderByDescending(l => l.Weight)
            .Take(MaxLikedTracks)
            .ToDictionary(l => l.Key, l => l.Weight);

    /// <summary>The like weight times how far inside <see cref="LikeRadius"/> the distance is; 0 outside.</summary>
    public static double Closeness(double distance, double likeWeight) =>
        likeWeight * Math.Max(0, 1 - distance / LikeRadius);

    /// <summary>
    /// Each candidate's signal from the plays. <paramref name="embeddings"/> holds the liked tracks' and the
    /// candidates' vectors; one without a vector gets no like closeness. Candidates with no signal are left out.
    /// </summary>
    public static Dictionary<Guid, TrackSignal> Compute(IReadOnlyCollection<SignalPlay> plays, DateTime now,
        IEnumerable<Guid> candidates, IReadOnlyDictionary<Guid, float[]> embeddings)
    {
        var skips = Skips(plays, now);
        var likes = Likes(plays, now)
            .Where(l => embeddings.ContainsKey(l.Key))
            .Select(l => new { Vector = embeddings[l.Key], Weight = l.Value })
            .ToList();

        var result = new Dictionary<Guid, TrackSignal>();
        foreach (var id in candidates.Distinct())
        {
            var liked = likes.Count > 0 && embeddings.TryGetValue(id, out var vector)
                ? likes.Max(l => Closeness(PlaylistSpread.CosineDistance(l.Vector, vector), l.Weight))
                : 0;
            var skipped = skips.GetValueOrDefault(id);
            if (skipped > 0 || liked > 0)
                result[id] = new TrackSignal(skipped, liked);
        }

        return result;
    }

    /// <summary>
    /// The signed-in user's signal for these candidates: their recommended plays with a listened time from the last
    /// <see cref="WindowDays"/>, and the embeddings of the liked tracks and candidates. Empty with no user.
    /// </summary>
    public static async Task<Dictionary<Guid, TrackSignal>> Load(CoralDbContext context,
        IEmbeddingService embeddings, DateTime now, IReadOnlyCollection<Guid> candidates)
    {
        if (context.CurrentUserId is not { } userId || candidates.Count == 0)
            return new Dictionary<Guid, TrackSignal>();

        var since = now.AddDays(-WindowDays);
        var plays = await context.TrackPlays
            .Where(p => p.UserId == userId && p.PlayedAt >= since && p.ListenedSeconds != null
                        && (p.SeedTrackId != null || p.SeedPlaylistId != null))
            .Select(p => new SignalPlay(p.TrackId, p.ListenedSeconds!.Value, p.Track.DurationInSeconds, p.PlayedAt))
            .ToListAsync();
        if (plays.Count == 0)
            return new Dictionary<Guid, TrackSignal>();

        var liked = Likes(plays, now).Keys.ToList();
        var vectors = liked.Count == 0
            ? new Dictionary<Guid, float[]>()
            : await embeddings.GetEmbeddingsAsync(liked.Concat(candidates).Distinct().ToList()) ?? new Dictionary<Guid, float[]>();
        return Compute(plays, now, candidates, vectors);
    }
}
