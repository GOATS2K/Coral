using System.Buffers.Text;
using System.Security.Cryptography;
using Coral.Database;
using Coral.Database.Models;
using Coral.Dto.Mapping;
using Coral.Dto.Models;
using Coral.Services.Helpers;
using Coral.Services.Indexer;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services.Sharing;

/// <param name="Link">Null: no such album, or one that can't be shared.</param>
public record CreatedLink(SharedLinkDto? Link, bool IsUnknownAlbum = false);

/// <summary>The links admins make to albums.</summary>
public class SharedLinkService(CoralDbContext context, IAlbumMappingHelper albumMapping, SharedLinkCutoff cutoff, SharedAudioSignal audio, TimeProvider time)
{
    private const int TokenBytes = 16;

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    /// <summary>The links that work now.</summary>
    private IQueryable<SharedLink> Working()
    {
        var now = Now;
        return context.SharedLinks.Where(l => l.DisabledAt == null && (l.EndsAt == null || l.EndsAt > now));
    }

    /// <summary>For a visitor: the link with this token, when it works.</summary>
    public Task<SharedLink?> Find(string token) => Working().AsNoTracking().SingleOrDefaultAsync(l => l.Token == token);

    /// <summary>The links that work now and whose album is in the library, the newest first.</summary>
    public async Task<List<SharedLinkDto>> List() =>
        await ToDtos(await Working().AsNoTracking().OrderByDescending(l => l.CreatedAt).ToListAsync());

    /// <summary>
    /// The album's link: the one it has with these settings, or a new one. None for an Unknown Album: that is one artist's
    /// files without an album name, also those that are added later, and a link to it would share them all.
    /// </summary>
    public async Task<CreatedLink> Create(CreateSharedLinkRequest request)
    {
        // A page opened before a scan can have the album's old id. From here on only the album it leads to counts
        if (await AlbumRedirects.Resolve(context, request.AlbumId) is not { } albumId)
            return new CreatedLink(null);
        if (UnknownAlbum.Is(await context.Albums.Where(a => a.Id == albumId).Select(a => a.GroupKey).SingleOrDefaultAsync()))
            return new CreatedLink(null, IsUnknownAlbum: true);
        if (await Working().Where(l => l.AlbumId == albumId).OrderByDescending(l => l.CreatedAt).FirstOrDefaultAsync() is { } old)
            return new CreatedLink(await Change(old.Id, new ChangeSharedLinkRequest(request.Downloads, request.Days)));

        // The ones that ended or were disabled: their Undo is over
        await context.SharedLinks.Where(l => l.AlbumId == albumId).ExecuteDeleteAsync();
        var link = new SharedLink
        {
            Id = Guid.NewGuid(),
            Token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(TokenBytes)),
            AlbumId = albumId,
            Downloads = request.Downloads,
            Days = request.Days,
            EndsAt = EndOf(request.Days),
            CreatedAt = Now,
            UpdatedAt = Now,
            TrackIds = await context.Tracks.Where(t => t.AlbumId == albumId).Select(t => t.Id).ToListAsync(),
        };
        context.SharedLinks.Add(link);
        await context.SaveChangesAsync();
        audio.Changed();
        return new CreatedLink((await ToDtos([link])).SingleOrDefault());
    }

    /// <summary>Null: no such link works.</summary>
    public async Task<SharedLinkDto?> Change(Guid id, ChangeSharedLinkRequest request)
    {
        if (await Working().SingleOrDefaultAsync(l => l.Id == id) is not { } link)
            return null;
        if (link.Days != request.Days)
        {
            link.Days = request.Days;
            link.EndsAt = EndOf(request.Days);
        }
        link.Downloads = request.Downloads;
        link.UpdatedAt = Now;
        await context.SaveChangesAsync();
        if (!link.Downloads)
            cutoff.StopDownloads(link.Token);
        audio.Changed();
        return (await ToDtos([link])).SingleOrDefault();
    }

    /// <summary>The link stops at once, also requests that are running. False: no such link works.</summary>
    public async Task<bool> Disable(Guid id)
    {
        if (await Working().SingleOrDefaultAsync(l => l.Id == id) is not { } link)
            return false;
        link.DisabledAt = Now;
        await context.SaveChangesAsync();
        cutoff.StopAll(link.Token);
        return true;
    }

    /// <summary>Undo of <see cref="Disable"/>: the same link works again. False: a new link took its place.</summary>
    public async Task<bool> Restore(Guid id)
    {
        var restored = await context.SharedLinks.Where(l => l.Id == id)
            .ExecuteUpdateAsync(set => set.SetProperty(l => l.DisabledAt, (DateTime?)null)) > 0;
        audio.Changed();
        return restored;
    }

    private DateTime? EndOf(int? days) => days is { } n ? Now.AddDays(n) : null;

    private async Task<List<SharedLinkDto>> ToDtos(List<SharedLink> links)
    {
        var ids = links.Select(l => l.AlbumId).ToList();
        var albums = await context.Albums.Where(a => ids.Contains(a.Id) && a.Tracks.Any()).ProjectToSimpleAlbumDto().ToDictionaryAsync(a => a.Id);
        await albumMapping.MapAlbums(albums.Values);
        return links.Where(l => albums.ContainsKey(l.AlbumId)).Select(l => new SharedLinkDto
        {
            Id = l.Id, Token = l.Token, Album = albums[l.AlbumId], Downloads = l.Downloads, Days = l.Days, EndsAt = l.EndsAt,
        }).ToList();
    }
}
