using System.Text.Json;
using Coral.Database;
using Coral.Database.Models;
using Coral.Services.Helpers;
using Coral.Services.Tagging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Coral.Services.Indexer;

/// <summary>
/// What belongs to a track outlives it: a drive can be unplugged, and a removed music folder can be added again. Before
/// tracks are deleted, <see cref="Remember"/> writes it down. When a scan finds the same file at the same path, the track
/// is made again with its id (<see cref="Returning"/>), and <see cref="Recall"/> gives the rest back.
/// Playlist rows need nothing: they keep the track's id.
/// </summary>
public class TrackMemory(CoralDbContext context, IArtworkService artwork, IEmbeddingService embeddings, ILogger logger)
{
    private const int ChunkSize = 500;

    private record Analysis(string? Key, MusicalKeySource? KeySource, double? Bpm, BpmSource? BpmSource,
        float? Aggressive, float? Relaxed, float? Happy, float? Valence, float? Energy);
    private record Play(Guid Id, Guid UserId, DateTime PlayedAt, Guid? DeviceId, Guid? PlaylistId, int? ListenedSeconds,
        Guid? SeedTrackId, Guid? SeedPlaylistId, DateTime CreatedAt, ScrobbleState? Scrobble);
    private record PlayOf(Guid TrackId, Play Play);
    /// <summary>One user's favourite, or their choice to hide the track, and since when.</summary>
    private record ByUser(Guid UserId, DateTime At);

    private static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json)!;

    // Lists here can be longer than the 32,766 parameters SQLite takes, one for each id: EF.Parameter sends a list as one.

    // MARK: Remember

    /// <summary>
    /// Writes down what belongs to these tracks and deletes them, in the caller's transaction. Their embeddings, and the
    /// albums and artists left without tracks, are the caller's to clear after it.
    /// </summary>
    /// <param name="fileGone">Whether only the file at this path is gone, and not its directory's music.</param>
    public async Task Remember(IReadOnlyList<Guid> trackIds, Func<string, bool> fileGone)
    {
        // Back in the library since a scan that stopped: those get everything first, so nothing is written down twice
        await Recall();
        await RecallAlbumsAndArtists();
        var albumOf = new Dictionary<Guid, Guid>();
        foreach (var ids in trackIds.Chunk(ChunkSize))
        {
            var tracks = await context.Tracks.AsNoTracking().Where(t => ids.Contains(t.Id)).Select(t => new
            {
                Track = t, t.AudioFile.FilePath, t.AudioFile.FileSizeInBytes, FileWrittenAt = t.AudioFile.UpdatedAt,
                Artists = t.ArtistLinks.Where(l => l.ArtistWithRole.Role == ArtistRole.Main).OrderBy(l => l.AppearanceOrder)
                    .Select(l => l.ArtistWithRole.Artist.Name).ToList(),
            }).ToListAsync();
            var plays = (await context.TrackPlays.AsNoTracking().Where(p => ids.Contains(p.TrackId)).ToListAsync()).ToLookup(p => p.TrackId);
            var hidden = (await context.ExcludedTracks.IgnoreQueryFilters().AsNoTracking().Where(e => ids.Contains(e.TrackId)).ToListAsync()).ToLookup(e => e.TrackId);
            var overrides = (await context.TagOverrides.AsNoTracking().Where(o => ids.Contains(o.TrackId)).ToListAsync()).ToLookup(o => o.TrackId);

            foreach (var t in tracks)
            {
                albumOf[t.Track.Id] = t.Track.AlbumId;
                // The file's own tag, also where Coral shows another one
                string? Own(string key, string? shown) => overrides[t.Track.Id].FirstOrDefault(o => o.Key == key) is not { } changed ? shown
                    : changed.FileValue == TagEditService.UnknownFileValue ? null : changed.FileValue;
                context.RememberedTracks.Add(new RememberedTrack
                {
                    Id = t.Track.Id, CreatedAt = t.Track.CreatedAt, UpdatedAt = DateTime.UtcNow,
                    FilePath = t.FilePath, FileSizeInBytes = t.FileSizeInBytes, FileWrittenAt = t.FileWrittenAt,
                    DurationInSeconds = t.Track.DurationInSeconds,
                    FileTitle = Own(TagKeys.Title, t.Track.Title), FileArtist = Own(TagKeys.Artist, t.Track.ArtistTag),
                    Title = t.Track.Title, Artist = t.Artists.Count > 0 ? string.Join(", ", t.Artists) : t.Track.ArtistTag ?? "",
                    FileGone = fileGone(t.FilePath),
                    Analysis = JsonSerializer.Serialize(new Analysis(t.Track.MusicalKey, t.Track.MusicalKeySource, t.Track.Bpm, t.Track.BpmSource,
                        t.Track.MoodAggressive, t.Track.MoodRelaxed, t.Track.MoodHappy, t.Track.Valence, t.Track.Energy)),
                    Plays = JsonSerializer.Serialize(plays[t.Track.Id].Select(p => new Play(p.Id, p.UserId, p.PlayedAt, p.DeviceId, p.PlaylistId,
                        p.ListenedSeconds, p.SeedTrackId, p.SeedPlaylistId, p.CreatedAt, p.Scrobble))),
                    HiddenBy = JsonSerializer.Serialize(hidden[t.Track.Id].Select(e => new ByUser(e.UserId, e.CreatedAt))),
                });
            }
            context.RememberedTagOverrides.AddRange(overrides.SelectMany(o => o).Select(o => new RememberedTagOverride
            {
                Id = o.Id, TrackId = o.TrackId, Key = o.Key, Value = o.Value, FileValue = o.FileValue, WritePending = o.WritePending,
                CreatedAt = o.CreatedAt, UpdatedAt = o.UpdatedAt,
            }));
            await SaveAndForget();
        }
        // After all are written down: deleting a track takes it out of the plays it was the seed of
        foreach (var ids in trackIds.Chunk(ChunkSize))
            await context.Tracks.Where(t => ids.Contains(t.Id)).ExecuteDeleteAsync();
        await RememberEmptied(albumOf.ToLookup(p => p.Value, p => p.Key));
    }

    /// <summary>
    /// The albums and artists that these tracks were the last of. An album artist who stays is written down too:
    /// <see cref="RecallAlbumsAndArtists"/> forgets those that are still here.
    /// </summary>
    private async Task RememberEmptied(ILookup<Guid, Guid> tracksOf)
    {
        var albumIds = tracksOf.Select(g => g.Key).ToList();
        var albums = await context.Albums.IgnoreQueryFilters().AsNoTracking().Where(a => EF.Parameter(albumIds).Contains(a.Id) && !a.Tracks.Any())
            .Select(a => new { Album = a, Users = a.Favorites.Select(f => new ByUser(f.UserId, f.CreatedAt)).ToList() }).ToListAsync();
        context.RememberedAlbums.AddRange(albums.Select(a => new RememberedAlbum
        {
            Id = a.Album.Id, CreatedAt = a.Album.CreatedAt, UpdatedAt = DateTime.UtcNow, Name = a.Album.Name, ReleaseYear = a.Album.ReleaseYear,
            DiscTotal = a.Album.DiscTotal, TrackTotal = a.Album.TrackTotal, GroupKey = a.Album.GroupKey,
            TrackIds = tracksOf[a.Album.Id].ToList(), FavoritedBy = JsonSerializer.Serialize(a.Users),
        }));
        var artists = await context.Artists.AsNoTracking()
            // An album with other tracks can still credit them: the caller's refresh takes that credit away and deletes them
            .Where(a => !context.ArtistsWithRoles.Any(r => r.ArtistId == a.Id && r.Tracks.Any()))
            .Select(a => new
            {
                Artist = a,
                Users = context.FavoriteArtists.IgnoreQueryFilters().Where(f => f.ArtistId == a.Id).Select(f => new ByUser(f.UserId, f.CreatedAt)).ToList(),
            }).ToListAsync();
        context.RememberedArtists.AddRange(artists.Select(a => new RememberedArtist
        {
            Id = a.Artist.Id, CreatedAt = a.Artist.CreatedAt, UpdatedAt = DateTime.UtcNow, Name = a.Artist.Name,
            FavoritedBy = JsonSerializer.Serialize(a.Users),
        }));
        await SaveAndForget();
    }

    // MARK: Files that come back

    private ILookup<string, RememberedTrack> _byPath = Array.Empty<RememberedTrack>().ToLookup(t => t.FilePath);
    private ILookup<Guid, RememberedTagOverride> _overrides = Array.Empty<RememberedTagOverride>().ToLookup(o => o.TrackId);
    private readonly Dictionary<string, RememberedTrack> _returning = new(LibraryPaths.Comparer);
    private Dictionary<string, RememberedArtist> _artists = [];

    /// <summary>Before a scan reads the folder: what is remembered of files in it that have no track now.</summary>
    public async Task Load(string folder)
    {
        _returning.Clear();
        var prefix = Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar;
        var tracks = await context.RememberedTracks.AsNoTracking()
            .Where(t => t.FilePath.StartsWith(prefix) && !context.AudioFiles.Any(f => f.FilePath == t.FilePath))
            // Without the plays: Recall reads those
            .Select(t => new RememberedTrack
            {
                Id = t.Id, CreatedAt = t.CreatedAt, UpdatedAt = t.UpdatedAt, FilePath = t.FilePath, FileSizeInBytes = t.FileSizeInBytes,
                DurationInSeconds = t.DurationInSeconds, FileTitle = t.FileTitle, FileArtist = t.FileArtist, Analysis = t.Analysis,
            }).ToListAsync();
        _byPath = tracks.ToLookup(t => t.FilePath, LibraryPaths.Comparer);
        _overrides = (tracks.Count == 0 ? [] : await context.RememberedTagOverrides.AsNoTracking().ToListAsync()).ToLookup(o => o.TrackId);
        _artists = (await context.RememberedArtists.AsNoTracking().Where(a => !context.Artists.Any(o => o.Id == a.Id)).ToListAsync())
            .GroupBy(a => a.Name).ToDictionary(g => g.Key, g => g.MaxBy(a => a.UpdatedAt)!);
    }

    /// <summary>
    /// A file was read: when it is one that is remembered, its track comes back, and these are its tags saved only in
    /// Coral. A path alone is not enough, since another file can have the name now.
    /// </summary>
    /// <param name="file">With the file's own tags.</param>
    public Dictionary<string, string?>? Match(ATL.Track file)
    {
        if (!_byPath.Contains(file.Path)) return null;
        var size = new FileInfo(file.Path).Length;
        var same = _byPath[file.Path].Where(t => t.DurationInSeconds == file.Duration)
            .OrderByDescending(t => t.FileSizeInBytes == size).ThenByDescending(t => t.UpdatedAt)
            .FirstOrDefault(t => t.FileSizeInBytes == size
                || (IsSame(t.FileTitle, file.Title) && IsSame(t.FileArtist, file.Artist)));   // another app changed other tags
        if (same == null) return null;
        _returning[file.Path] = same;
        return _overrides[same.Id].Where(o => o.Key != TagKeys.Cover).ToDictionary(o => o.Key, o => o.Value);
    }

    private static bool IsSame(string? remembered, string? tag) =>
        !string.IsNullOrWhiteSpace(remembered) && remembered == TextSanitizer.SanitizeForUtf8(tag);

    /// <summary>The track this new file is, or null. <see cref="Match"/> came first.</summary>
    public RememberedTrack? Returning(string path) => _returning.GetValueOrDefault(path);

    public RememberedArtist? ReturningArtist(string name) => _artists.GetValueOrDefault(name);

    /// <summary>The new track's key, BPM and mood as they were. A tag in the file wins.</summary>
    public static void GiveAnalysis(Track track, RememberedTrack from)
    {
        var was = Read<Analysis>(from.Analysis);
        if (track.MusicalKey == null)
        {
            track.MusicalKey = was.Key;
            track.MusicalKeySource = was.KeySource;
        }
        if (track.Bpm == null)
        {
            track.Bpm = was.Bpm;
            track.BpmSource = was.BpmSource;
        }
        track.MoodAggressive = was.Aggressive;
        track.MoodRelaxed = was.Relaxed;
        track.MoodHappy = was.Happy;
        track.Valence = was.Valence;
        track.Energy = was.Energy;
    }

    // MARK: Recall

    /// <summary>
    /// Gives every remembered track that is in the library again its plays and the rest. The memory goes in the same
    /// transaction, so nothing comes back twice, and a stop in between leaves it for the next scan.
    /// </summary>
    public async Task Recall()
    {
        var back = await context.RememberedTracks.Where(m => context.Tracks.Any(t => t.Id == m.Id)).Select(m => m.Id).ToListAsync();
        if (back.Count == 0) return;
        // Another database: first, so the analysis finds them. Again after a stop, it does nothing.
        try
        {
            await embeddings.BringBackAsync(back);
        }
        catch (Exception e)
        {
            logger.LogError(e, "Couldn't bring back the analysis of {Count} tracks. They are analysed again.", back.Count);
        }
        var users = await Ids(context.Users);
        var devices = await Ids(context.Devices);
        var playlists = await Ids(context.Playlists);
        foreach (var ids in back.Chunk(ChunkSize))
        {
            var tracks = await context.RememberedTracks.AsNoTracking().Where(m => ids.Contains(m.Id)).ToListAsync();
            var overrides = await context.RememberedTagOverrides.AsNoTracking().Where(o => ids.Contains(o.TrackId)).ToListAsync();
            var files = await context.Tracks.Where(t => ids.Contains(t.Id))
                .Select(t => new { t.Id, t.AlbumId, t.AudioFile.FileSizeInBytes, t.AudioFile.UpdatedAt }).ToDictionaryAsync(t => t.Id);
            var plays = tracks.SelectMany(t => Read<List<Play>>(t.Plays).Select(p => new PlayOf(t.Id, p))).Where(p => users.Contains(p.Play.UserId)).ToList();
            var seedIds = plays.Select(p => p.Play.SeedTrackId).OfType<Guid>().ToHashSet();
            var seeds = (await context.Tracks.Where(t => seedIds.Contains(t.Id)).Select(t => t.Id).ToListAsync()).ToHashSet();
            Guid? Still(Guid? id, HashSet<Guid> there) => id is { } i && there.Contains(i) ? id : null;

            await using var transaction = context.Database.CurrentTransaction == null ? await context.Database.BeginTransactionAsync() : null;
            context.TrackPlays.AddRange(plays.Select(p => new TrackPlay
            {
                Id = p.Play.Id, TrackId = p.TrackId, UserId = p.Play.UserId, PlayedAt = p.Play.PlayedAt, ListenedSeconds = p.Play.ListenedSeconds,
                DeviceId = Still(p.Play.DeviceId, devices), PlaylistId = Still(p.Play.PlaylistId, playlists),
                SeedTrackId = Still(p.Play.SeedTrackId, seeds), SeedPlaylistId = Still(p.Play.SeedPlaylistId, playlists), CreatedAt = p.Play.CreatedAt,
                Scrobble = p.Play.Scrobble,
            }));
            context.ExcludedTracks.AddRange(tracks.SelectMany(t => Read<List<ByUser>>(t.HiddenBy).Where(h => users.Contains(h.UserId))
                .Select(h => new ExcludedTrack { Id = Guid.NewGuid(), TrackId = t.Id, UserId = h.UserId, CreatedAt = h.At })));
            var unchanged = tracks.Where(t => files[t.Id].FileSizeInBytes == t.FileSizeInBytes && files[t.Id].UpdatedAt == t.FileWrittenAt).Select(t => t.Id).ToHashSet();
            context.TagOverrides.AddRange(overrides.Select(o => new TagOverride
            {
                Id = o.Id, TrackId = o.TrackId, Key = o.Key, Value = o.Value, FileValue = o.FileValue, CreatedAt = o.CreatedAt, UpdatedAt = o.UpdatedAt,
                // Written later only into the very same file. Else it stays in Coral.
                WritePending = o.WritePending && unchanged.Contains(o.TrackId),
            }));
            await context.RememberedTracks.Where(m => ids.Contains(m.Id)).ExecuteDeleteAsync();
            await context.RememberedTagOverrides.Where(o => ids.Contains(o.TrackId)).ExecuteDeleteAsync();
            await SaveAndForget();
            if (transaction != null) await transaction.CommitAsync();

            foreach (var albumId in overrides.Where(o => o.Key == TagKeys.Cover).Select(o => files[o.TrackId].AlbumId).Distinct())
                await CoverRows.Show(context, artwork, albumId);
        }
        logger.LogInformation("Gave {Count} tracks back what belonged to them", back.Count);
    }

    /// <summary>At a scan's end, when tracks have their albums: the added dates and favourites of albums and artists.</summary>
    public async Task RecallAlbumsAndArtists()
    {
        // A removed folder may never come back: these run at the end of every scan, so few queries whatever is remembered
        var users = await Ids(context.Users);
        var albums = await context.RememberedAlbums.AsNoTracking().ToListAsync();
        var there = (await context.Albums.Where(a => context.RememberedAlbums.Any(r => r.Id == a.Id)).Select(a => a.Id).ToListAsync()).ToHashSet();
        var trackIds = albums.Where(a => !there.Contains(a.Id)).SelectMany(a => a.TrackIds).ToList();
        var albumOf = trackIds.Count == 0 ? [] : await context.Tracks.Where(t => EF.Parameter(trackIds).Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.AlbumId);
        var back = new List<Guid>();
        foreach (var album in albums)
        {
            // The same album made again, or the one most of its tracks are on now (joined albums get new ids)
            var id = there.Contains(album.Id) ? album.Id
                : album.TrackIds.Where(albumOf.ContainsKey).GroupBy(t => albumOf[t]).MaxBy(g => g.Count())?.Key;
            if (id is not { } albumId) continue;
            back.Add(album.Id);
            // The same album was made with its date (AlbumRedirects.OldAlbums)
            if (albumId != album.Id)
                await context.Albums.Where(a => a.Id == albumId && a.CreatedAt > album.CreatedAt)
                    .ExecuteUpdateAsync(set => set.SetProperty(a => a.CreatedAt, album.CreatedAt));
            if (Read<List<ByUser>>(album.FavoritedBy) is not { Count: > 0 } favorites) continue;
            var have = await context.FavoriteAlbums.IgnoreQueryFilters().Where(f => f.AlbumId == albumId).Select(f => f.UserId).ToListAsync();
            context.FavoriteAlbums.AddRange(favorites.Where(f => users.Contains(f.UserId) && !have.Contains(f.UserId))
                .Select(f => new FavoriteAlbum { Id = Guid.NewGuid(), AlbumId = albumId, UserId = f.UserId, CreatedAt = f.At }));
            await SaveAndForget();
        }
        await context.RememberedAlbums.Where(a => EF.Parameter(back).Contains(a.Id)).ExecuteDeleteAsync();

        var artists = await context.RememberedArtists.AsNoTracking().ToListAsync();
        var names = artists.Select(a => a.Name).ToList();
        var byName = artists.Count == 0 ? [] : (await context.Artists.Where(a => EF.Parameter(names).Contains(a.Name)).Select(a => new { a.Id, a.Name }).ToListAsync())
            .GroupBy(a => a.Name).ToDictionary(g => g.Key, g => g.First().Id);
        back.Clear();
        foreach (var artist in artists)
        {
            if (!byName.TryGetValue(artist.Name, out var artistId)) continue;
            back.Add(artist.Id);
            if (Read<List<ByUser>>(artist.FavoritedBy) is not { Count: > 0 } favorites) continue;
            var have = await context.FavoriteArtists.IgnoreQueryFilters().Where(f => f.ArtistId == artistId).Select(f => f.UserId).ToListAsync();
            context.FavoriteArtists.AddRange(favorites.Where(f => users.Contains(f.UserId) && !have.Contains(f.UserId))
                .Select(f => new FavoriteArtist { Id = Guid.NewGuid(), ArtistId = artistId, UserId = f.UserId, CreatedAt = f.At }));
            await SaveAndForget();
        }
        await context.RememberedArtists.Where(a => EF.Parameter(back).Contains(a.Id)).ExecuteDeleteAsync();
    }

    private static async Task<HashSet<Guid>> Ids<T>(IQueryable<T> rows) where T : BaseTable =>
        (await rows.Select(r => r.Id).ToListAsync()).ToHashSet();

    /// <summary>Saves, and lets go of the rows written here: a scan's context lives long.</summary>
    private async Task SaveAndForget()
    {
        var mine = context.ChangeTracker.Entries().Where(e => e.State is EntityState.Added or EntityState.Deleted).ToList();
        await context.SaveChangesAsync();
        mine.ForEach(e => e.State = EntityState.Detached);
    }
}
