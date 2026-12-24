using Coral.Database;
using Coral.Database.Models;
using Coral.Services.Indexer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Coral.Services.DataMigrations;

/// <summary>
/// Credits every track again with "feat." always meaning a guest (task 463): "[feat. X]" and "feat. X" in the title,
/// and "A feat. B" in the artist tag, which made B a main artist before. From the stored artist tag and title alone:
/// no file is read. Tracks and albums keep their ids, and albums don't split or join (grouping never uses a track's
/// credits). Album credits follow; artists left with no credit go, but never one that is someone's favourite.
/// Run again, it changes nothing.
/// </summary>
public class ReadFeaturedArtists : IDataMigration
{
    public string Id => "2026_12_24_01_ReadFeaturedArtists";

    public string Description => "Credit artists after \"feat.\" as guests";

    private record Credit(string Name, ArtistRole Role);

    public async Task Run(IServiceProvider services, CancellationToken cancellationToken)
    {
        var context = services.GetRequiredService<CoralDbContext>();
        var logger = services.GetRequiredService<ILogger<ReadFeaturedArtists>>();
        var rules = await ArtistNameRules.Load(context, cancellationToken);

        var artistsByName = (await context.Artists.Select(a => new { a.Name, a.Id }).ToListAsync(cancellationToken))
            .GroupBy(a => a.Name, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.Ordinal);
        var roles = (await context.ArtistsWithRoles.Select(r => new { r.ArtistId, r.Role, r.Id }).ToListAsync(cancellationToken))
            .GroupBy(r => new { r.ArtistId, r.Role })
            .ToDictionary(g => g.Key, g => g.First().Id);

        var changed = new List<Guid>();
        var albums = new HashSet<Guid>();
        var ids = await context.Tracks.Where(t => t.ArtistTag != null).OrderBy(t => t.Id).Select(t => t.Id).ToListAsync(cancellationToken);
        foreach (var chunk in ids.Chunk(500))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var tracks = await context.Tracks.Where(t => chunk.Contains(t.Id))
                .Select(t => new
                {
                    t.Id, t.AlbumId, t.ArtistTag, t.Title,
                    Credits = t.ArtistLinks.OrderBy(l => l.AppearanceOrder)
                        .Select(l => new { l.ArtistWithRole.Artist.Name, l.ArtistWithRole.Role }).ToList(),
                })
                .ToListAsync(cancellationToken);
            var toChange = tracks
                .Select(t => new { t.Id, t.AlbumId, Now = t.Credits.Select(c => new Credit(c.Name, c.Role)).ToList(),
                    New = ArtistCredits.Parse(t.ArtistTag, t.Title, rules).Select(c => new Credit(c.Name, c.Role)).ToList() })
                .Where(t => !t.Now.SequenceEqual(t.New))
                .ToList();
            if (toChange.Count == 0)
                continue;

            var changeIds = toChange.Select(t => t.Id).ToList();
            await context.Set<TrackArtist>().Where(l => changeIds.Contains(l.TracksId)).ExecuteDeleteAsync(cancellationToken);
            foreach (var track in toChange)
            {
                for (var i = 0; i < track.New.Count; i++)
                {
                    var credit = track.New[i];
                    if (!artistsByName.TryGetValue(credit.Name, out var artistId))
                    {
                        artistId = Guid.NewGuid();
                        context.Artists.Add(new Artist
                        {
                            Id = artistId, Name = credit.Name, SearchText = credit.Name.ToLowerInvariant(),
                            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
                        });
                        artistsByName[credit.Name] = artistId;
                    }
                    var key = new { ArtistId = artistId, credit.Role };
                    if (!roles.TryGetValue(key, out var roleId))
                    {
                        roleId = Guid.NewGuid();
                        context.ArtistsWithRoles.Add(new ArtistWithRole
                        {
                            Id = roleId, ArtistId = artistId, Role = credit.Role, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
                        });
                        roles[key] = roleId;
                    }
                    context.Set<TrackArtist>().Add(new TrackArtist { TracksId = track.Id, ArtistsId = roleId, AppearanceOrder = i });
                }
                changed.Add(track.Id);
                albums.Add(track.AlbumId);
            }
            await context.SaveChangesAsync(cancellationToken);
            context.ChangeTracker.Clear();
        }

        if (changed.Count == 0)
        {
            logger.LogInformation("Every track already credits its guests after \"feat.\"");
            return;
        }

        await AlbumCredits.Refresh(context, cancellationToken, albums);
        await context.ArtistsWithRoles.Where(r => !r.Tracks.Any() && !r.Albums.Any()).ExecuteDeleteAsync(cancellationToken);
        // An artist nobody credits any more goes, unless it is someone's favourite
        var favourites = context.FavoriteArtists.IgnoreQueryFilters().Select(f => f.ArtistId);
        var removed = await context.Artists
            .Where(a => !context.ArtistsWithRoles.Any(r => r.ArtistId == a.Id) && !favourites.Contains(a.Id))
            .ExecuteDeleteAsync(cancellationToken);
        logger.LogInformation("Credited the guests after \"feat.\" on {Tracks} tracks of {Albums} albums; {Removed} artists with no credit left went",
            changed.Count, albums.Count, removed);
    }
}
