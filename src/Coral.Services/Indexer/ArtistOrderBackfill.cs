using Coral.Database;
using Coral.Database.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Coral.Services.Indexer;

public interface IArtistOrderBackfill
{
    /// <summary>Orders the credits of every track whose artist tag hasn't been read yet. Returns how many it read.</summary>
    Task<int> Run(CancellationToken cancellationToken);
}

/// <summary>
/// Libraries indexed before credits had an order have AppearanceOrder 0 on every credit and no stored tags.
/// This reads each such track's tags again and:
/// - stores its artist tag (Track.ArtistTag; "" when the file has none);
/// - numbers its credits in the order the tags give them (see <see cref="ArtistCredits.Parse"/>);
/// - numbers the credits of its album in the order they first appear on the album's tracks, and stores the
///   album artist tag of the album's first track (Album.AlbumArtistTag).
/// Credits the tags no longer mention (the file changed since the scan) go last, in their previous order.
/// Missing or unreadable files are tried again on the next run.
/// </summary>
public class ArtistOrderBackfill : IArtistOrderBackfill
{
    private const int BatchSize = 200;

    private readonly CoralDbContext _context;
    private readonly ILogger<ArtistOrderBackfill> _logger;

    public ArtistOrderBackfill(CoralDbContext context, ILogger<ArtistOrderBackfill> logger)
    {
        _context = context;
        _logger = logger;
    }

    private record TrackToRead(Guid Id, Guid AlbumId, string FilePath, int? DiscNumber, int? TrackNumber);

    private record AlbumArtistTagSource(int DiscNumber, int TrackNumber, string FilePath, string? Tag);

    public async Task<int> Run(CancellationToken cancellationToken)
    {
        var tracks = await _context.Tracks
            .Where(t => t.ArtistTag == null)
            .Select(t => new TrackToRead(t.Id, t.AlbumId, t.AudioFile.FilePath, t.DiscNumber, t.TrackNumber))
            .ToListAsync(cancellationToken);
        if (tracks.Count == 0)
        {
            return 0;
        }

        _logger.LogInformation("Reading the artist order of {Count} tracks", tracks.Count);
        var albumTags = new Dictionary<Guid, AlbumArtistTagSource>();
        var read = 0;
        foreach (var batch in tracks.Chunk(BatchSize))
        {
            read += await OrderTracks(batch, albumTags, cancellationToken);
            _logger.LogInformation("Artist order: {Done} of {Count} tracks read", read, tracks.Count);
        }

        foreach (var albumIds in albumTags.Keys.Chunk(BatchSize))
        {
            await OrderAlbums(albumIds, albumTags, cancellationToken);
        }

        return read;
    }

    private async Task<int> OrderTracks(
        TrackToRead[] batch,
        Dictionary<Guid, AlbumArtistTagSource> albumTags,
        CancellationToken cancellationToken)
    {
        var ids = batch.Select(t => t.Id).ToList();
        var entities = await _context.Tracks
            .Where(t => ids.Contains(t.Id))
            .ToDictionaryAsync(t => t.Id, cancellationToken);
        var links = (await _context.Set<TrackArtist>()
                .Include(l => l.ArtistWithRole).ThenInclude(a => a.Artist)
                .Where(l => ids.Contains(l.TracksId))
                .ToListAsync(cancellationToken))
            .ToLookup(l => l.TracksId);

        var read = 0;
        foreach (var track in batch)
        {
            var atlTrack = Read(track.FilePath);
            if (atlTrack == null || !entities.TryGetValue(track.Id, out var entity))
            {
                continue;
            }

            var credits = ArtistCredits.Parse(atlTrack.Artist, atlTrack.Title);
            var ordered = links[track.Id]
                .OrderBy(l => PositionOf(l, credits))
                .ThenBy(l => l.AppearanceOrder)
                .ThenBy(l => l.ArtistWithRole.Artist.Name, StringComparer.Ordinal)
                .ToList();
            for (var i = 0; i < ordered.Count; i++)
            {
                ordered[i].AppearanceOrder = i;
            }

            entity.ArtistTag = atlTrack.Artist ?? string.Empty;
            read++;

            // The album's tag comes from its first track
            var source = new AlbumArtistTagSource(
                track.DiscNumber ?? 0, track.TrackNumber ?? 0, track.FilePath, IndexerService.AlbumArtistTag(atlTrack));
            if (!albumTags.TryGetValue(track.AlbumId, out var current) || IsBefore(source, current))
            {
                albumTags[track.AlbumId] = source;
            }
        }

        await _context.SaveChangesAsync(cancellationToken);
        _context.ChangeTracker.Clear();
        return read;
    }

    private async Task OrderAlbums(
        Guid[] albumIds,
        Dictionary<Guid, AlbumArtistTagSource> albumTags,
        CancellationToken cancellationToken)
    {
        var albums = await _context.Albums
            .Where(a => albumIds.Contains(a.Id))
            .ToListAsync(cancellationToken);
        var albumLinks = (await _context.Set<AlbumArtist>()
                .Include(l => l.ArtistWithRole)
                .Where(l => albumIds.Contains(l.AlbumsId))
                .ToListAsync(cancellationToken))
            .ToLookup(l => l.AlbumsId);

        // Every album's track credits in album order: by disc, track number and path, then by credit order
        var trackCredits = (await _context.Set<TrackArtist>()
                .Where(l => albumIds.Contains(l.Track.AlbumId))
                .Select(l => new
                {
                    l.Track.AlbumId,
                    Disc = l.Track.DiscNumber ?? 0,
                    Number = l.Track.TrackNumber ?? 0,
                    l.Track.AudioFile.FilePath,
                    l.AppearanceOrder,
                    l.ArtistsId,
                    l.ArtistWithRole.ArtistId,
                })
                .ToListAsync(cancellationToken))
            .ToLookup(c => c.AlbumId);

        foreach (var album in albums)
        {
            var appearances = trackCredits[album.Id]
                .OrderBy(c => c.Disc)
                .ThenBy(c => c.Number)
                .ThenBy(c => c.FilePath, StringComparer.Ordinal)
                .ThenBy(c => c.AppearanceOrder)
                .ToList();

            // The same credit first; otherwise the same artist in another role (the indexer keeps one per artist)
            int FirstAppearance(AlbumArtist link)
            {
                var exact = appearances.FindIndex(c => c.ArtistsId == link.ArtistsId);
                if (exact >= 0) return exact;
                var sameArtist = appearances.FindIndex(c => c.ArtistId == link.ArtistWithRole.ArtistId);
                return sameArtist >= 0 ? sameArtist : int.MaxValue;
            }

            var ordered = albumLinks[album.Id]
                .OrderBy(FirstAppearance)
                .ThenBy(l => l.AppearanceOrder)
                .ToList();
            for (var i = 0; i < ordered.Count; i++)
            {
                ordered[i].AppearanceOrder = i;
            }

            album.AlbumArtistTag = albumTags[album.Id].Tag;
        }

        await _context.SaveChangesAsync(cancellationToken);
        _context.ChangeTracker.Clear();
    }

    /// <summary>Where the tags put this credit; credits the tags don't mention go last.</summary>
    private static int PositionOf(TrackArtist link, List<ArtistCredit> credits)
    {
        var name = link.ArtistWithRole.Artist.Name;
        var role = link.ArtistWithRole.Role;
        var exact = credits.FindIndex(c => c.Role == role && c.Name == name);
        if (exact >= 0) return exact;
        var ignoringCase = credits.FindIndex(c =>
            c.Role == role && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
        return ignoringCase >= 0 ? ignoringCase : int.MaxValue;
    }

    private static bool IsBefore(AlbumArtistTagSource a, AlbumArtistTagSource b) =>
        (a.DiscNumber, a.TrackNumber).CompareTo((b.DiscNumber, b.TrackNumber)) switch
        {
            < 0 => true,
            > 0 => false,
            _ => string.CompareOrdinal(a.FilePath, b.FilePath) < 0,
        };

    private ATL.Track? Read(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return new ATL.Track(path);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Couldn't read {Path}", path);
            return null;
        }
    }
}
