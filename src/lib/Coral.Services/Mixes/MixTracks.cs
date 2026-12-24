using Coral.Database;
using Coral.Database.Models;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services.Mixes;

/// <summary>Library tracks with their artist in one line, as a tracklist names them.</summary>
internal static class MixTracks
{
    public static async Task<List<TuneInfo>> ReadTunesAsync(this IQueryable<Track> tracks, CancellationToken cancellationToken = default)
    {
        var rows = await tracks.AsNoTracking().Select(t => new
        {
            t.Id, t.Title,
            Artists = t.ArtistLinks.OrderBy(l => l.AppearanceOrder)
                .Select(l => new { l.ArtistWithRole.Role, l.ArtistWithRole.Artist.Name }).ToList(),
        }).ToListAsync(cancellationToken);
        return rows.Select(t =>
        {
            var main = t.Artists.Where(a => a.Role == ArtistRole.Main).ToList();
            return new TuneInfo(t.Id, string.Join(", ", (main.Count > 0 ? main : t.Artists).Select(a => a.Name)), t.Title);
        }).ToList();
    }

    public static async Task<Dictionary<Guid, TuneInfo>> TunesAsync(this CoralDbContext context, IEnumerable<Guid> ids,
        CancellationToken cancellationToken = default)
    {
        var wanted = ids.Distinct().ToList();
        return (await context.Tracks.Where(t => wanted.Contains(t.Id)).ReadTunesAsync(cancellationToken)).ToDictionary(t => t.Id);
    }

    /// <summary>Sets the line's matches, best first. Their positions can have holes: a match goes with its track.</summary>
    public static void SetMatches(this MixTune tune, IReadOnlyList<Guid> trackIds)
    {
        tune.Matches.Sort((a, b) => a.Position.CompareTo(b.Position));
        if (tune.Matches.Count > trackIds.Count) tune.Matches.RemoveRange(trackIds.Count, tune.Matches.Count - trackIds.Count);
        for (var i = 0; i < trackIds.Count; i++)
            if (i < tune.Matches.Count) tune.Matches[i].TrackId = trackIds[i];
            else tune.Matches.Add(new MixTuneMatch { Position = i == 0 ? 0 : tune.Matches[i - 1].Position + 1, TrackId = trackIds[i] });
    }

    /// <summary>Where each line ends: at the next tune's start. One played over another ("w/") ends nothing.</summary>
    public static int End(this IReadOnlyList<MixTune> tunes, int index, int duration)
    {
        for (var i = index + 1; i < tunes.Count; i++)
            if (!tunes[i].Over) return tunes[i].StartSeconds;
        return duration;
    }
}
