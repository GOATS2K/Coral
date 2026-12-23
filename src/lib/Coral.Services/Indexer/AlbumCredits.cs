using Coral.Database;
using Coral.Database.Models;
using Diacritics.Extensions;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services.Indexer;

/// <summary>
/// Sets each album's credits from its tags and all of its tracks:
/// <list type="bullet">
/// <item>Main: who the album is by. Its album artist tag ("Various Artists" for a compilation without one); with no
/// album artist tag, its tracks' main artists, or "Various Artists" when there are more than
/// <see cref="MaxMainArtists"/> of them (a folder of untagged bootlegs, say).</item>
/// <item>Guest: everyone else credited on its tracks, main or featured, so a "feat." guest or a compilation's track
/// artists are not album artists. Artist pages list a compilation under "Appears on" for each of them.</item>
/// <item>Remixer: its tracks' remixers.</item>
/// </list>
/// In the order they first appear (album artists first, then by track order and each track's credit order).
/// Run after each batch of a scan (its albums) and after every scan, like <see cref="AlbumTypes"/>; writes only albums whose credits changed.
/// </summary>
public static class AlbumCredits
{
    private record Credit(Guid ArtistId, ArtistRole Role);

    /// <summary>More main artists than this, and no album artist tag: the album is by Various Artists.</summary>
    public const int MaxMainArtists = 4;

    /// <summary>Updates every album whose credits are out of date. Returns how many changed.</summary>
    /// <param name="albumIds">Only these albums (a scan's batch); null: every album.</param>
    public static async Task<int> Refresh(CoralDbContext context, CancellationToken cancellationToken = default,
        IReadOnlyCollection<Guid>? albumIds = null)
    {
        var albums = await context.Albums
            .Where(a => albumIds == null || albumIds.Contains(a.Id))
            .Select(a => new { a.Id, a.AlbumArtistTag, a.IsCompilation })
            .ToListAsync(cancellationToken);

        var trackCredits = (await context.Set<TrackArtist>()
                .Where(l => albumIds == null || albumIds.Contains(l.Track.AlbumId))
                .Select(l => new
                {
                    l.Track.AlbumId,
                    l.Track.SortIndex,
                    l.Track.Id,
                    l.AppearanceOrder,
                    l.ArtistWithRole.ArtistId,
                    l.ArtistWithRole.Role,
                })
                .ToListAsync(cancellationToken))
            .OrderBy(c => c.SortIndex).ThenBy(c => c.Id).ThenBy(c => c.AppearanceOrder)
            .ToLookup(c => c.AlbumId);

        var currentCredits = (await context.Set<AlbumArtist>()
                .Where(l => albumIds == null || albumIds.Contains(l.AlbumsId))
                .Select(l => new { l.AlbumsId, l.AppearanceOrder, l.ArtistWithRole.ArtistId, l.ArtistWithRole.Role })
                .ToListAsync(cancellationToken))
            .OrderBy(l => l.AppearanceOrder)
            .ToLookup(l => l.AlbumsId, l => new Credit(l.ArtistId, l.Role));

        var rules = await ArtistNameRules.Load(context, cancellationToken);
        // For some albums, only the artists they can credit: a batch must cost the same in a library of any size
        var names = albums.Select(a => AlbumArtistName(a.AlbumArtistTag, a.IsCompilation)).OfType<string>().Distinct()
            .SelectMany(name => ArtistCredits.Parse(name, null, rules).Select(c => c.Name))
            .Append(AlbumIdentity.VariousArtists)
            .Distinct()
            .ToList();
        var artistsByName = (await context.Artists
                .Where(a => albumIds == null || names.Contains(a.Name))
                .Select(a => new { a.Name, a.Id })
                .ToListAsync(cancellationToken))
            .DistinctBy(a => a.Name)
            .ToDictionary(a => a.Name, a => a.Id);
        var artistIds = trackCredits.SelectMany(t => t.Select(c => c.ArtistId)).Concat(artistsByName.Values).Distinct().ToList();
        // An artist can hold the same role twice (rows from concurrent bulk inserts): any of them will do
        var roles = (await context.ArtistsWithRoles
                .Where(r => albumIds == null || artistIds.Contains(r.ArtistId))
                .Select(r => new { r.ArtistId, r.Role, r.Id })
                .ToListAsync(cancellationToken))
            .DistinctBy(r => new Credit(r.ArtistId, r.Role))
            .ToDictionary(r => new Credit(r.ArtistId, r.Role), r => r.Id);

        var changed = 0;
        foreach (var album in albums)
        {
            var tracks = trackCredits[album.Id].ToList();
            if (tracks.Count == 0)
                continue;

            var main = new List<Guid>();
            var albumArtist = AlbumArtistName(album.AlbumArtistTag, album.IsCompilation);
            if (albumArtist != null)
            {
                foreach (var credit in ArtistCredits.Parse(albumArtist, null, rules).Where(c => c.Role == ArtistRole.Main))
                    main.Add(ArtistId(context, artistsByName, credit.Name));
            }
            else
            {
                main.AddRange(tracks.Where(c => c.Role == ArtistRole.Main).Select(c => c.ArtistId).Distinct());
                if (main.Count > MaxMainArtists)
                    main = [ArtistId(context, artistsByName, AlbumIdentity.VariousArtists)];
            }
            main = main.Distinct().ToList();

            var credits = main.Select(id => new Credit(id, ArtistRole.Main))
                .Concat(tracks
                    .Where(c => !main.Contains(c.ArtistId) || c.Role == ArtistRole.Remixer)
                    .Select(c => new Credit(c.ArtistId, c.Role == ArtistRole.Remixer ? ArtistRole.Remixer : ArtistRole.Guest)))
                .Distinct()
                .ToList();

            if (credits.SequenceEqual(currentCredits[album.Id]))
                continue;

            await context.Set<AlbumArtist>().Where(l => l.AlbumsId == album.Id).ExecuteDeleteAsync(cancellationToken);
            // Rows the caller still tracks are gone now: forget them
            foreach (var entry in context.ChangeTracker.Entries<AlbumArtist>().Where(e => e.Entity.AlbumsId == album.Id).ToList())
                entry.State = EntityState.Detached;
            context.Set<AlbumArtist>().AddRange(credits.Select((credit, i) => new AlbumArtist
            {
                AlbumsId = album.Id,
                ArtistsId = RoleId(context, roles, credit),
                AppearanceOrder = i,
            }));
            changed++;
        }

        await context.SaveChangesAsync(cancellationToken);
        context.ChangeTracker.Clear();
        return changed;
    }

    private static string? AlbumArtistName(string? albumArtistTag, bool isCompilation)
    {
        if (!string.IsNullOrWhiteSpace(albumArtistTag))
            return AlbumIdentity.IsVariousArtists(albumArtistTag) ? AlbumIdentity.VariousArtists : albumArtistTag.Trim();
        return isCompilation ? AlbumIdentity.VariousArtists : null;
    }

    private static Guid ArtistId(CoralDbContext context, Dictionary<string, Guid> artistsByName, string name)
    {
        if (artistsByName.TryGetValue(name, out var id))
            return id;
        var searchText = name.ToLowerInvariant();
        var normalized = searchText.RemoveDiacritics();
        var artist = new Artist
        {
            Id = Guid.NewGuid(),
            Name = name,
            SearchText = searchText == normalized ? searchText : $"{searchText} {normalized}",
            CreatedAt = DateTime.UtcNow,
        };
        context.Artists.Add(artist);
        artistsByName[name] = artist.Id;
        return artist.Id;
    }

    private static Guid RoleId(CoralDbContext context, Dictionary<Credit, Guid> roles, Credit credit)
    {
        if (roles.TryGetValue(credit, out var id))
            return id;
        var role = new ArtistWithRole
        {
            Id = Guid.NewGuid(),
            ArtistId = credit.ArtistId,
            Role = credit.Role,
            CreatedAt = DateTime.UtcNow,
        };
        context.ArtistsWithRoles.Add(role);
        roles[credit] = role.Id;
        return role.Id;
    }
}
