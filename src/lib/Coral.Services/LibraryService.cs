using Coral.Dto.Mapping;
using Coral.Database;
using Coral.Database.Models;
using Coral.Dto.Models;
using Coral.Services.ChannelWrappers;
using Coral.Services.Helpers;
using Coral.Services.Indexer;
using Coral.Services.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Track = Coral.Database.Models.Track;

namespace Coral.Services
{
    public interface ILibraryService
    {
        public Task<TrackStream> GetStreamForTrack(Guid trackId);
        /// <summary>The tracks with these ids that exist, by id.</summary>
        public Task<Dictionary<Guid, SimpleTrackDto>> GetTracksById(IEnumerable<Guid> trackIds);
        public Task<Track?> GetTrack(Guid trackId);
        /// <summary>The track's file, without the track. Null: no such track.</summary>
        public Task<TrackFile?> GetTrackFile(Guid trackId);
        public Task<TrackDto?> GetTrackDto(Guid trackId);
        public IAsyncEnumerable<TrackDto> GetTracks();
        /// <summary>One page of the Tracks list: sorted and found as Coral.Web does (<see cref="TrackListOrder"/>).</summary>
        public Task<TrackPageDto> GetTrackPage(TrackSort sort, string? find, int offset, int limit, TrackFilter? filter = null);
        public Task<List<Guid>> GetTrackIds(TrackSort sort, string? find, int offset, int count, TrackFilter? filter = null);
        /// <summary>
        /// Up to <paramref name="limit"/> tracks in random order. No Find text or filter: every track up to 20 minutes the user
        /// hasn't hidden. With one: exactly the Tracks list's matches.
        /// </summary>
        public Task<List<SimpleTrackDto>> GetShuffle(string? find, int limit, TrackFilter? filter = null);
        public Task<ArtistDto?> GetArtist(Guid artistId);
        /// <summary>
        /// The artist's releases with their tracks, as the artist page lists them: Albums, EPs, Singles, then Featured
        /// in, Remixer in and Appears in, each newest first. Each release is listed once. Null: no such artist.
        /// </summary>
        public Task<PaginatedQuery<AlbumDto>?> GetDiscography(Guid artistId, int offset, int limit);
        public IAsyncEnumerable<SimpleAlbumDto> GetAlbums();
        public Task<string?> GetArtworkForTrack(Guid trackId);
        public Task<string?> GetArtworkForAlbum(Guid albumId);
        public Task<AlbumDto?> GetAlbum(Guid albumId);
        public Task<List<SimpleTrackDto>> GetRecommendationsForTrack(Guid trackId);
        /// <summary>
        /// <see cref="GetRecommendationsForTrack"/> for each seed, from one DuckDB scan and one track load. Every seed
        /// is a key.
        /// </summary>
        public Task<Dictionary<Guid, List<SimpleTrackDto>>> GetRecommendationsForTracks(IReadOnlyCollection<Guid> trackIds);
        /// <summary>
        /// The ids <see cref="GetRecommendationsForTracks"/> lists for each seed, in its order, with no track load and
        /// without the listening signal (the playlist scoring adds it itself). Every seed is a key.
        /// </summary>
        public Task<Dictionary<Guid, List<Guid>>> GetRecommendationPools(IReadOnlyCollection<Guid> trackIds);
        /// <summary>
        /// <see cref="GetRecommendationPools"/> for seeds given with their vectors, and, from the same scan, the
        /// distance to <paramref name="centre"/> of every track in the pools.
        /// </summary>
        public Task<PlaylistPools> GetPlaylistPools(IReadOnlyDictionary<Guid, float[]> seeds, float[] centre);
        /// <summary>The tracks with these ids that exist, as the playlist scoring sees them, by id.</summary>
        public Task<Dictionary<Guid, MoodFeatureTrack>> GetMoodFeatures(IEnumerable<Guid> trackIds);
        /// <summary>The spread of each mood value over the library's tracks with all five.</summary>
        public Task<FeatureSpread> GetFeatureSpread();
        /// <summary>The signed-in user's listening signal (<see cref="ListeningSignal"/>) for these candidates.</summary>
        public Task<Dictionary<Guid, TrackSignal>> GetListeningSignal(IReadOnlyCollection<Guid> trackIds);
        public Task<List<SimpleTrackDto>> GetRadioForTrack(Guid trackId, int limit = 50);
        public Task<List<AlbumRecommendationDto>> GetRecommendationsForAlbum(Guid albumId);
        public Task<List<MusicLibraryDto>> GetMusicLibraries();

        /// <summary>
        /// Adds these folders and queues their scans: all of them, or none and a problem for each one that can't be added.
        /// </summary>
        /// <param name="holdScans">
        /// Asked once with the paths, before they are added. True: the scans wait for the GPU offer's answer
        /// (MusicLibrary.ScanHeld).
        /// </param>
        public Task<AddFoldersResult> AddMusicFolders(IReadOnlyList<NewMusicFolder> folders,
            Func<IReadOnlyList<string>, bool>? holdScans = null, CancellationToken cancellationToken = default);

        /// <summary>
        /// Sets how the folder's files without an album name are grouped, and queues the regroup when that changed.
        /// False: no such folder.
        /// </summary>
        public Task<bool> SetAlbumsWithoutName(Guid libraryId, AlbumsWithoutName choice);

        /// <summary>What leaves Coral with this folder. Null: no such folder.</summary>
        public Task<FolderRemoval?> CountRemoval(Guid libraryId);
        /// <summary>Marks the folder and queues its removal (ScanType.Remove). Its files are never touched. False: no such folder.</summary>
        public Task<bool> RemoveMusicFolder(Guid libraryId);
        public Task<MusicLibrary?> GetMusicLibrary(Guid libraryId);
        Task<List<SimpleAlbumDto>> GetRecentlyAddedAlbums();
    }

    /// <param name="Problems">Empty when the folders were added.</param>
    /// <param name="ScansHeld">The scans wait for the GPU offer's answer.</param>
    public record AddFoldersResult(IReadOnlyList<MusicLibrary> Libraries, IReadOnlyList<FolderProblem> Problems, bool ScansHeld);

    /// <param name="Albums">Those with no track in another folder.</param>
    public record FolderRemoval(int Tracks, int Albums);

    public class LibraryService : ILibraryService
    {
        private readonly CoralDbContext _context;
        private readonly IScanChannel _scanChannel;
        private readonly ILogger<LibraryService> _logger;
        private readonly IEmbeddingService _embeddingService;
        private readonly IAlbumMappingHelper _albumMappingHelper;
        private readonly IFavoritedMappingHelper _favoritedMappingHelper;

        private readonly TrackListCache? _trackList;
        private readonly RunningScan? _runningScan;

        /// <param name="trackList">The server's one cache of the Tracks list (a singleton); null: none.</param>
        public LibraryService(CoralDbContext context, IScanChannel scanChannel, ILogger<LibraryService> logger, IEmbeddingService embeddingService, IAlbumMappingHelper albumMappingHelper, IFavoritedMappingHelper favoritedMappingHelper,
            TrackListCache? trackList = null, RunningScan? runningScan = null)
        {
            _runningScan = runningScan;
            _trackList = trackList;
            _context = context;
            _scanChannel = scanChannel;
            _logger = logger;
            _embeddingService = embeddingService;
            _albumMappingHelper = albumMappingHelper;
            _favoritedMappingHelper = favoritedMappingHelper;
        }

        public async Task<List<SimpleAlbumDto>> GetRecentlyAddedAlbums()
        {
            var albums = await _context
                .Albums
                .OrderByDescending(a => a.CreatedAt)
                .Take(20)
                .ProjectToSimpleAlbumDto()
                .ToListAsync();
            await _albumMappingHelper.MapAlbums(albums);
            await SetModified(albums);
            return albums;
        }

        public async Task<Track?> GetTrack(Guid trackId)
        {
            return await _context.Tracks
                .Include(t => t.AudioFile)
                .ThenInclude(a => a.AudioMetadata)
                .FirstOrDefaultAsync(t => t.Id == trackId);
        }

        public Task<TrackFile?> GetTrackFile(Guid trackId) => _context.Tracks
            .Where(t => t.Id == trackId)
            .Select(t => new TrackFile(t.AudioFile.FilePath, (long)t.AudioFile.FileSizeInBytes, t.AudioFile.Codec))
            .FirstOrDefaultAsync();

        public async Task<TrackDto?> GetTrackDto(Guid trackId)
        {
            var track = await _context.Tracks.Where(t => t.Id == trackId)
                .ProjectToTrackDto()
                .FirstOrDefaultAsync();

            if (track != null)
            {
                await _favoritedMappingHelper.MapFavoritedToTracks(track);
            }

            return track;
        }

        public async Task<TrackStream> GetStreamForTrack(Guid trackId)
        {
            var track = await _context.Tracks.Include(t => t.AudioFile).FirstOrDefaultAsync(t => t.Id == trackId);
            if (track == null)
            {
                throw new ArgumentException($"Track ID {trackId} not found.");
            }

            var fileStream = new FileStream(track.AudioFile.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            var trackStream = new TrackStream()
            {
                FileName = Path.GetFileName(track.AudioFile.FilePath),
                Length = new FileInfo(track.AudioFile.FilePath).Length,
                Stream = fileStream,
                ContentType = MimeTypeHelper.GetMimeTypeForExtension(Path.GetExtension(track.AudioFile.FilePath))
            };

            return trackStream;
        }

        public IAsyncEnumerable<TrackDto> GetTracks()
        {
            return _context
                .Tracks
                .ProjectToTrackDto()
                .AsAsyncEnumerable();
        }

        public async IAsyncEnumerable<SimpleAlbumDto> GetAlbums()
        {
            var albums = await _context
                .Albums
                .ProjectToSimpleAlbumDto()
                .ToListAsync();

            await _albumMappingHelper.MapAlbums(albums);

            await SetModified(albums);

            foreach (var album in albums)
            {
                yield return album;
            }
        }

        /// <summary>Shuffle with an empty Find leaves out mixes, audiobooks and other tracks longer than this.</summary>
        public const int ShuffleMaxSeconds = 20 * 60;

        public async Task<TrackPageDto> GetTrackPage(TrackSort sort, string? find, int offset, int limit, TrackFilter? filter = null)
        {
            var sorted = await SortedKeys(sort, find, filter);
            var ids = sorted.Skip(Math.Max(offset, 0)).Take(limit).Select(t => t.Id).ToList();
            return new TrackPageDto { Total = sorted.Count, Tracks = await LoadInOrder(ids) };
        }

        /// <summary>The ids of a range of the Tracks list, in the same sort and Find as its pages (a Shift range).</summary>
        public async Task<List<Guid>> GetTrackIds(TrackSort sort, string? find, int offset, int count, TrackFilter? filter = null)
        {
            var sorted = await SortedKeys(sort, find, filter);
            return sorted.Skip(Math.Max(offset, 0)).Take(count).Select(t => t.Id).ToList();
        }

        public async Task<List<SimpleTrackDto>> GetShuffle(string? find, int limit, TrackFilter? filter = null)
        {
            List<Guid> ids;
            if (TrackListOrder.HasText(find) || filter is { IsEmpty: false })
            {
                ids = (await SortedKeys(TrackSort.Title, find, filter)).Select(t => t.Id).ToList();
                Random.Shared.Shuffle(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(ids));
                ids = ids.Take(limit).ToList();
            }
            else
            {
                // SQLite picks them. The query filter makes ExcludedTracks the signed-in user's hidden tracks.
                ids = await _context.Tracks
                    .Where(t => t.DurationInSeconds <= ShuffleMaxSeconds && !_context.ExcludedTracks.Any(e => e.TrackId == t.Id))
                    .OrderBy(_ => EF.Functions.Random())
                    .Select(t => t.Id)
                    .Take(limit)
                    .ToListAsync();
            }
            return await LoadInOrder(ids);
        }

        private async Task<List<TrackListKey>> SortedKeys(TrackSort sort, string? find, TrackFilter? filter)
        {
            var keys = await ListKeys();
            var modified = sort == TrackSort.Modified ? await Modified(d => keys.All(k => d.Tracks.ContainsKey(k.Id))) : null;
            var found = keys.Where(TrackListOrder.Matches(find)).Where(TrackListOrder.Matches(filter ?? new TrackFilter()));
            var start = filter?.Seed is { } id ? keys.FirstOrDefault(k => k.Id == id) : null;
            if (start == null) return TrackListOrder.Sort(found, sort, modified);

            var distances = sort is TrackSort.Alike or TrackSort.Key ? await DistancesFrom(start.Id, keys) : new Dictionary<Guid, double>();
            var songs = new SongList();
            songs.TryAdd(start.Title, start.ArtistNames);
            return TrackListOrder.Sort(found, sort, modified, new ListSeed(start, distances))
                .Where(t => t.Id != start.Id && songs.TryAdd(t.Title, t.ArtistNames))
                .ToList();
        }

        /// <summary>How far each track's sound is from the seed's. Empty when Coral hasn't analysed the seed.</summary>
        private async Task<IReadOnlyDictionary<Guid, double>> DistancesFrom(Guid seed, IReadOnlyList<TrackListKey> keys)
        {
            if (_trackList?.Distances(seed) is { } kept) return kept;
            var version = _trackList?.Version ?? 0;
            var own = await _embeddingService.GetEmbeddingsAsync([seed]);
            if (!own.TryGetValue(seed, out var sound)) return new Dictionary<Guid, double>();
            var distances = await _embeddingService.GetDistancesAsync(sound, keys.Select(k => k.Id).ToList());
            _trackList?.Keep(seed, distances, version);
            return distances;
        }

        private async Task SetModified(List<SimpleAlbumDto> albums)
        {
            var modified = await Modified(d => albums.All(a => a.TrackCount == 0 || d.Albums.ContainsKey(a.Id)));
            foreach (var album in albums)
                album.ModifiedAt = modified.Albums.TryGetValue(album.Id, out var at) ? at : null;
        }

        /// <param name="complete">Whether the kept dates have all that is asked: a running scan may have saved more tracks.</param>
        private async Task<ModifiedDates> Modified(Func<ModifiedDates, bool> complete)
        {
            if (_trackList?.Dates is { } kept && complete(kept)) return kept;
            var version = _trackList?.Version ?? 0;
            // An older Coral reset the date to have the file read again: the date it was added, until a scan does
            var rows = await _context.Tracks.AsNoTracking()
                .Select(t => new ModifiedRow(t.Id, t.AlbumId,
                    t.AudioFile.UpdatedAt > DateTime.MinValue ? t.AudioFile.UpdatedAt : t.AudioFile.CreatedAt))
                .ToListAsync();
            var dates = new ModifiedDates(rows.ToDictionary(r => r.TrackId, r => r.At),
                rows.GroupBy(r => r.AlbumId).ToDictionary(g => g.Key, g => g.Max(r => r.At)));
            _trackList?.Keep(dates, version);
            return dates;
        }

        private async Task<IReadOnlyList<TrackListKey>> ListKeys()
        {
            if (_trackList?.Keys is { } kept) return kept;
            var version = _trackList?.Version ?? 0;
            var keys = await LoadListKeys();
            _trackList?.Keep(keys, version);
            return keys;
        }

        /// <summary>Only what the Tracks list sorts and finds on, for every track: two narrow queries.</summary>
        private async Task<List<TrackListKey>> LoadListKeys()
        {
            var tracks = await _context.Tracks.AsNoTracking()
                .Select(t => new TrackRow(t.Id, t.Title, t.Album.Name, t.MusicalKey, t.Bpm))
                .ToListAsync();
            var credits = (await _context.Set<TrackArtist>().AsNoTracking()
                    .Select(l => new CreditRow(l.TracksId, l.AppearanceOrder, l.ArtistWithRole.Role, l.ArtistWithRole.Artist.Name))
                    .ToListAsync())
                .GroupBy(c => c.TrackId)
                .ToDictionary(g => g.Key, g => g.OrderBy(c => c.Order).ToList());
            return tracks.Select(t =>
            {
                var artists = credits.GetValueOrDefault(t.Id) ?? [];
                // trackArtists in Coral.Web: the main artists, else all of them.
                var main = artists.Where(a => a.Role == ArtistRole.Main).ToList();
                var line = string.Join(", ", (main.Count > 0 ? main : artists).Select(a => a.Name));
                return new TrackListKey(t.Id, t.Title, t.Album, line, artists.Select(a => a.Name).ToList(), t.MusicalKey, t.Bpm);
            }).ToList();
        }

        private async Task<List<SimpleTrackDto>> LoadInOrder(List<Guid> ids)
        {
            var loaded = await GetTracksById(ids);
            return ids.Where(loaded.ContainsKey).Select(id => loaded[id]).ToList();
        }

        private record TrackRow(Guid Id, string Title, string Album, string? MusicalKey, double? Bpm);
        private record ModifiedRow(Guid TrackId, Guid AlbumId, DateTime At);
        private record CreditRow(Guid TrackId, int Order, ArtistRole Role, string Name);

        public async Task<ArtistDto?> GetArtist(Guid artistId)
        {
            var artist = await _context.Artists.Where(a => a.Id == artistId)
                .ProjectToSimpleArtistDto()
                .FirstOrDefaultAsync();

            if (artist == null) return null;

            // The artist's credits first, through the (ArtistId, Role) index: a filter on Albums would go through
            // every album (and every album credit, for the albums' artists) once per list
            var artistCredits = _context.Set<AlbumArtist>()
                .Where(l => l.ArtistWithRole.ArtistId == artist.Id);
            var credits = await artistCredits
                .Select(l => new ArtistAlbumCredit(
                    l.AlbumsId,
                    l.ArtistWithRole.Role,
                    l.Album.Type == AlbumType.Compilation || l.Album.IsCompilation))
                .ToListAsync();
            var rolesByAlbum = credits
                .GroupBy(c => c.AlbumId)
                .ToDictionary(g => g.Key, g => g.ToList());

            // A subquery: an artist like Various Artists has more albums than SQLite takes parameters
            var albums = await _context.Albums
                .Where(a => artistCredits.Select(l => l.AlbumsId).Contains(a.Id))
                .OrderBy(a => a.Id)
                .ProjectToSimpleAlbumDto()
                .ToListAsync();
            await _albumMappingHelper.MapAlbums(albums);

            // An album is in every list one of its credits puts it in
            List<SimpleAlbumDto> In(Func<ArtistAlbumCredit, bool> belongs) =>
                albums.Where(a => rolesByAlbum[a.Id].Any(belongs)).ToList();

            return new ArtistDto()
            {
                Id = artist.Id,
                Name = artist.Name,
                Favorited = artist.Favorited,
                Releases = In(c => c.Role == ArtistRole.Main && !c.Compilation),
                FeaturedIn = In(c => c.Role == ArtistRole.Guest && !c.Compilation),
                RemixerIn = In(c => c.Role == ArtistRole.Remixer),
                // "Appears on": compilations crediting the artist on any track (or by it, for Various Artists)
                InCompilation = In(c => c.Role != ArtistRole.Remixer && c.Compilation),
            };
        }

        public async Task<PaginatedQuery<AlbumDto>?> GetDiscography(Guid artistId, int offset, int limit)
        {
            var artist = await GetArtist(artistId);
            if (artist == null) return null;
            var order = DiscographyOrder(artist);
            var ids = order.Skip(Math.Max(0, offset)).Take(Math.Clamp(limit, 0, 100)).Select(a => a.Id).ToList();
            var albums = await _context.Albums
                .Where(a => ids.Contains(a.Id))
                .ProjectToAlbumDto()
                .AsSplitQuery()
                .ToListAsync();
            await _albumMappingHelper.MapAlbums(albums);
            await _favoritedMappingHelper.MapFavoritedToTracks(albums.SelectMany(a => a.Tracks));
            foreach (var album in albums)
                album.Tracks = album.Tracks.OrderBy(t => t.SortIndex).ToList();
            var byId = albums.ToDictionary(a => a.Id);
            var data = ids.Where(byId.ContainsKey).Select(id => byId[id]).ToList();
            return new PaginatedQuery<AlbumDto>
            {
                TotalRecords = order.Count,
                ResultCount = data.Count,
                AvailableRecords = Math.Max(0, order.Count - (Math.Max(0, offset) + ids.Count)),
                Data = data,
            };
        }

        /// <summary>The artist page's order of releases (see <see cref="GetDiscography"/>).</summary>
        internal static List<SimpleAlbumDto> DiscographyOrder(ArtistDto artist)
        {
            static int Kind(SimpleAlbumDto a) => a.Type switch
            {
                AlbumType.EP or AlbumType.MiniAlbum => 1,
                AlbumType.Single => 2,
                _ => 0,
            };
            static int Year(SimpleAlbumDto a) =>
                a.ReleaseYear > 0 ? a.ReleaseYear : a.ReleaseDate is { Length: >= 4 } d && int.TryParse(d[..4], out var y) ? y : 0;
            // Newest year first; in a year the full dates first, newest first; then the name
            static IEnumerable<SimpleAlbumDto> Newest(IEnumerable<SimpleAlbumDto> list) => list
                .OrderByDescending(Year)
                .ThenByDescending(a => a.ReleaseDate?.Length ?? 0)
                .ThenByDescending(a => a.ReleaseDate, StringComparer.Ordinal)
                .ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase);
            var own = artist.Releases.ToList();
            var seen = own.Select(a => a.Id).ToHashSet();
            IEnumerable<SimpleAlbumDto> Fresh(IEnumerable<SimpleAlbumDto> list) => Newest(list.Where(a => seen.Add(a.Id)));
            return Newest(own.Where(a => Kind(a) == 0))
                .Concat(Newest(own.Where(a => Kind(a) == 1)))
                .Concat(Newest(own.Where(a => Kind(a) == 2)))
                .Concat(Fresh(artist.FeaturedIn.ToList()))
                .Concat(Fresh(artist.RemixerIn.ToList()))
                .Concat(Fresh(artist.InCompilation.ToList()))
                .ToList();
        }

        private record ArtistAlbumCredit(Guid AlbumId, ArtistRole Role, bool Compilation);

        public async Task<string?> GetArtworkForTrack(Guid trackId)
        {
            var track = await _context.Tracks.Include(t => t.Album)
                .FirstOrDefaultAsync(t => t.Id == trackId);

            return track?.Album?.CoverFilePath;
        }

        public async Task<string?> GetArtworkForAlbum(Guid albumId)
        {
            var album = await _context.Albums
                .FirstOrDefaultAsync(a => a.Id == albumId);
            return album?.CoverFilePath;
        }

        public async Task<Dictionary<Guid, SimpleTrackDto>> GetTracksById(IEnumerable<Guid> trackIds)
        {
            var tracks = await LoadTracks(trackIds);
            await _favoritedMappingHelper.MapFavoritedToTracks(tracks.Values);
            return tracks;
        }

        /// <summary>
        /// The tracks with these ids that exist, by id, favourites not set. In chunks of 100 with split queries: as one
        /// query, SQLite first built the artists and genres of every track in the library (about 65 ms on 28,000
        /// tracks, however few ids); split, 100 tracks take about 5 ms. More ids per chunk got slower again.
        /// </summary>
        private async Task<Dictionary<Guid, SimpleTrackDto>> LoadTracks(IEnumerable<Guid> trackIds)
        {
            var tracks = new Dictionary<Guid, SimpleTrackDto>();
            foreach (var chunk in trackIds.Distinct().Chunk(100))
            {
                var loaded = await _context.Tracks
                    .Where(t => chunk.Contains(t.Id))
                    .ProjectToSimpleTrackDto()
                    .AsSplitQuery()
                    .ToListAsync();
                foreach (var track in loaded)
                    tracks[track.Id] = track;
            }
            return tracks;
        }

        public async Task<AlbumDto?> GetAlbum(Guid albumId)
        {
            // An old id of an album that a join emptied opens the album its tracks went to
            albumId = await AlbumRedirects.ResolveOrSame(_context, albumId);
            var album = await _context.Albums
                .ProjectToAlbumDto()
                .FirstOrDefaultAsync(a => a.Id == albumId);

            if (album == null)
            {
                return null;
            }

            await _albumMappingHelper.MapAlbums(album);
            await _favoritedMappingHelper.MapFavoritedToTracks(album.Tracks);

            album.Tracks = album.Tracks.OrderBy(t => t.SortIndex).ToList();
            return album;
        }

        public async Task<List<SimpleTrackDto>> GetRecommendationsForTrack(Guid trackId) =>
            (await GetRecommendationsForTracks([trackId]))[trackId];

        public async Task<Dictionary<Guid, List<SimpleTrackDto>>> GetRecommendationsForTracks(IReadOnlyCollection<Guid> trackIds)
        {
            var rankedBySeed = await GetRecommendationPools(trackIds, withSignal: true);

            // Full track info only for the tracks returned, once for every seed
            var tracks = await LoadTracks(rankedBySeed.Values.SelectMany(ids => ids));
            var result = rankedBySeed.ToDictionary(
                pair => pair.Key,
                pair => pair.Value.Where(tracks.ContainsKey).Select(id => tracks[id]).ToList());

            // Two seeds can list the same track: it is the same object, mapped once
            await _favoritedMappingHelper.MapFavoritedToTracks(result.Values.SelectMany(t => t).DistinctBy(t => t.Id).ToList());
            return result;
        }

        public Task<Dictionary<Guid, List<Guid>>> GetRecommendationPools(IReadOnlyCollection<Guid> trackIds) =>
            GetRecommendationPools(trackIds, withSignal: false);

        private async Task<Dictionary<Guid, List<Guid>>> GetRecommendationPools(IReadOnlyCollection<Guid> trackIds,
            bool withSignal)
        {
            // Query DuckDB once for all seeds: a pool of similar tracks per seed, larger than the list, so the ranking
            // can spread across keys
            var similarBySeed = await _embeddingService.GetSimilarTracksForTracksAsync(
                trackIds,
                limit: RecommendationRanker.PoolSize,
                maxDistance: RecommendationRanker.MaxDistance);
            return await RankPools(similarBySeed, withSignal);
        }

        public Task<Dictionary<Guid, TrackSignal>> GetListeningSignal(IReadOnlyCollection<Guid> trackIds) =>
            ListeningSignal.Load(_context, _embeddingService, DateTime.UtcNow, trackIds);

        public async Task<PlaylistPools> GetPlaylistPools(IReadOnlyDictionary<Guid, float[]> seeds, float[] centre)
        {
            var search = await _embeddingService.SearchFromVectorsAsync(seeds, centre,
                limit: RecommendationRanker.PoolSize,
                maxDistance: RecommendationRanker.MaxDistance);
            return new PlaylistPools(await RankPools(search.BySeed, withSignal: false), search.FromCentre);
        }

        /// <summary>
        /// Each seed's neighbours without the user's hidden tracks, ranked (<see cref="RankRecommendations"/>), with
        /// the user's listening signal when <paramref name="withSignal"/>.
        /// </summary>
        private async Task<Dictionary<Guid, List<Guid>>> RankPools(Dictionary<Guid, List<SimilarTrack>> similarBySeed,
            bool withSignal)
        {
            // Tracks the signed-in user hid from recommendations (the query filter makes them theirs).
            // Every track recommendation (More like this, playlist suggestions, radio) comes through here.
            var candidateIds = similarBySeed.Values.SelectMany(s => s).Select(t => t.TrackId).Distinct().ToList();
            var excluded = candidateIds.Count == 0
                ? new HashSet<Guid>()
                : (await _context.ExcludedTracks
                    .Where(e => candidateIds.Contains(e.TrackId))
                    .Select(e => e.TrackId)
                    .ToListAsync()).ToHashSet();

            // Filtering by distance already done in EmbeddingService
            var poolBySeed = similarBySeed.ToDictionary(
                pair => pair.Key,
                pair => pair.Value
                    .Where(t => !excluded.Contains(t.TrackId))
                    .DistinctBy(t => t.Distance)  // Identical distances = duplicates
                    .DistinctBy(t => t.TrackId)
                    .ToList());

            // Only what the ranking needs, once for every seed's pool, the seeds included
            var toRank = poolBySeed.Values.SelectMany(pool => pool.Select(t => t.TrackId))
                .Concat(poolBySeed.Where(pair => pair.Value.Count > 0).Select(pair => pair.Key))
                .Distinct()
                .ToList();
            var rankingInfo = toRank.Count == 0
                ? new Dictionary<Guid, RankingTrack>()
                : await GetRankingInfo(toRank);

            // Skips and likes of the signed-in user, once for every seed's pool
            var signal = withSignal && toRank.Count > 0
                ? await GetListeningSignal(toRank)
                : new Dictionary<Guid, TrackSignal>();

            return poolBySeed.ToDictionary(
                pair => pair.Key,
                pair => RankRecommendations(pair.Key, pair.Value, rankingInfo, signal));
        }

        public async Task<Dictionary<Guid, MoodFeatureTrack>> GetMoodFeatures(IEnumerable<Guid> trackIds)
        {
            var ids = trackIds.Distinct().ToList();
            if (ids.Count == 0) return new Dictionary<Guid, MoodFeatureTrack>();
            return await _context.Tracks
                .Where(t => ids.Contains(t.Id))
                .Select(t => new MoodFeatureTrack(
                    t.Id,
                    t.AlbumId,
                    t.Title,
                    t.ArtistLinks
                        .Where(l => l.ArtistWithRole.Role == ArtistRole.Main)
                        .Select(l => l.ArtistWithRole.ArtistId)
                        .ToList(),
                    new MoodFeatures(t.MusicalKey, t.Bpm, t.MoodAggressive, t.MoodRelaxed, t.MoodHappy, t.Valence,
                        t.Energy)))
                .ToDictionaryAsync(t => t.Id);
        }

        public async Task<FeatureSpread> GetFeatureSpread()
        {
            // SQLite has no STDEV: the population spread is sqrt(E[x²] - E[x]²), from one scan
            var moments = await _context.Tracks
                .Where(t => t.MoodAggressive != null && t.MoodRelaxed != null && t.MoodHappy != null
                            && t.Valence != null && t.Energy != null)
                .GroupBy(_ => 1)
                .Select(g => new
                {
                    Aggressive = g.Average(t => (double)t.MoodAggressive!.Value),
                    Aggressive2 = g.Average(t => (double)t.MoodAggressive!.Value * t.MoodAggressive!.Value),
                    Relaxed = g.Average(t => (double)t.MoodRelaxed!.Value),
                    Relaxed2 = g.Average(t => (double)t.MoodRelaxed!.Value * t.MoodRelaxed!.Value),
                    Happy = g.Average(t => (double)t.MoodHappy!.Value),
                    Happy2 = g.Average(t => (double)t.MoodHappy!.Value * t.MoodHappy!.Value),
                    Valence = g.Average(t => (double)t.Valence!.Value),
                    Valence2 = g.Average(t => (double)t.Valence!.Value * t.Valence!.Value),
                    Energy = g.Average(t => (double)t.Energy!.Value),
                    Energy2 = g.Average(t => (double)t.Energy!.Value * t.Energy!.Value),
                })
                .FirstOrDefaultAsync();
            if (moments == null) return FeatureSpread.Unit;

            static double Spread(double mean, double meanOfSquares) => Math.Sqrt(Math.Max(0, meanOfSquares - mean * mean));
            return new FeatureSpread(
                Spread(moments.Aggressive, moments.Aggressive2),
                Spread(moments.Relaxed, moments.Relaxed2),
                Spread(moments.Happy, moments.Happy2),
                Spread(moments.Valence, moments.Valence2),
                Spread(moments.Energy, moments.Energy2));
        }

        /// <summary>
        /// One seed's recommendations: its pool without the seed's own release, the seed's song on other releases and
        /// any song already listed from another release, then spread across artist, album and key, with farther
        /// tracks only when close in BPM, mood and key.
        /// </summary>
        private static List<Guid> RankRecommendations(Guid trackId, List<SimilarTrack> similar,
            Dictionary<Guid, RankingTrack> pool, IReadOnlyDictionary<Guid, TrackSignal> signal)
        {
            if (similar.Count == 0)
                return new List<Guid>();

            pool.TryGetValue(trackId, out var seed);

            var songs = new SongList();
            if (seed != null) songs.TryAdd(seed.Title, seed.MainArtists.Select(a => a.Name));
            var candidates = similar
                .Where(t => t.TrackId != trackId && pool.ContainsKey(t.TrackId))
                .Select(t => new { Track = pool[t.TrackId], t.Distance })
                .Where(c => seed == null || c.Track.AlbumId != seed.AlbumId)
                .Where(c => songs.TryAdd(c.Track.Title, c.Track.MainArtists.Select(a => a.Name)))
                .Select(c => new RankCandidate(
                    c.Track.Id,
                    c.Distance,
                    c.Track.AlbumId,
                    c.Track.MainArtists.Select(a => a.Id).Distinct().ToList(),
                    c.Track.Features));

            return RecommendationRanker.Rank(
                seed?.Features ?? new TrackFeatures(null, null, null, null, null),
                candidates,
                RecommendationRanker.MaxResults,
                signal);
        }

        /// <summary>A track as the recommendation ranking sees it.</summary>
        private sealed record RankingTrack(Guid Id, Guid AlbumId, string Title, List<RankingArtist> MainArtists,
            TrackFeatures Features);

        private sealed record RankingArtist(Guid Id, string Name);

        private async Task<Dictionary<Guid, RankingTrack>> GetRankingInfo(IEnumerable<Guid> trackIds)
        {
            var ids = trackIds.ToList();
            return await _context.Tracks
                .Where(t => ids.Contains(t.Id))
                .Select(t => new RankingTrack(
                    t.Id,
                    t.AlbumId,
                    t.Title,
                    t.ArtistLinks
                        .Where(l => l.ArtistWithRole.Role == ArtistRole.Main)
                        .Select(l => new RankingArtist(l.ArtistWithRole.ArtistId, l.ArtistWithRole.Artist.Name))
                        .ToList(),
                    new TrackFeatures(t.MusicalKey, t.Bpm, t.MoodAggressive, t.MoodRelaxed, t.MoodHappy)))
                .ToDictionaryAsync(t => t.Id);
        }

        /// <summary>
        /// Track radio: the seed, then up to <paramref name="limit"/> of its recommendations in recommendation order,
        /// never two from the same album in a row. Tracks that can't be placed that way are left out.
        /// Empty when the seed is missing or nothing is similar. Nothing is saved.
        /// </summary>
        public async Task<List<SimpleTrackDto>> GetRadioForTrack(Guid trackId, int limit = 50)
        {
            var seed = await _context.Tracks
                .Where(t => t.Id == trackId)
                .ProjectToSimpleTrackDto()
                .FirstOrDefaultAsync();
            if (seed == null)
                return new List<SimpleTrackDto>();

            var pending = await GetRecommendationsForTrack(trackId);
            if (pending.Count == 0)
                return new List<SimpleTrackDto>();

            var radio = new List<SimpleTrackDto> { seed };
            while (radio.Count <= limit)
            {
                var previousAlbum = radio[^1].Album.Id;
                var next = pending.FindIndex(t => t.Album.Id != previousAlbum);
                if (next < 0) break;
                radio.Add(pending[next]);
                pending.RemoveAt(next);
            }

            await _favoritedMappingHelper.MapFavoritedToTracks(seed);
            return radio;
        }

        /// <summary>The same album released more than once: same name and artists, ignoring case.</summary>
        private static string AlbumKey(SimpleAlbumDto album)
        {
            var artists = album.Artists.Select(a => a.Name.ToLowerInvariant()).Order();
            return $"{album.Name.Trim().ToLowerInvariant()}\n{string.Join('\n', artists)}";
        }

        private record AlbumSimilarityScore
        {
            public int MatchCount { get; set; }
            public double TotalDistance { get; set; }
            public HashSet<Guid> MatchedTracks { get; init; } = new();
            public List<double> TrackDistances { get; init; } = new();
            public double AverageDistance => MatchCount > 0 ? TotalDistance / MatchCount : double.MaxValue;
            public double BestDistance => TrackDistances.Any() ? TrackDistances.Min() : 1.0;
            public double MedianDistance => TrackDistances.Any() ?
                TrackDistances.OrderBy(d => d).ElementAt(TrackDistances.Count / 2) : 1.0;

            // Average of best N tracks to prevent single/EP bias
            public double GetBestNAverage(int n = 3)
            {
                if (!TrackDistances.Any()) return 1.0;
                var bestN = TrackDistances.OrderBy(d => d).Take(Math.Min(n, TrackDistances.Count));
                return bestN.Average();
            }
        }

        public async Task<List<AlbumRecommendationDto>> GetRecommendationsForAlbum(Guid albumId)
        {
            albumId = await AlbumRedirects.ResolveOrSame(_context, albumId);
            // Get all tracks for the source album with their titles
            var albumTracksData = await _context.Tracks
                .Where(t => t.AlbumId == albumId)
                .Select(t => new { t.Id, t.Title })
                .ToListAsync();

            if (!albumTracksData.Any())
            {
                _logger.LogWarning("No tracks found for album {AlbumId}", albumId);
                return new List<AlbumRecommendationDto>();
            }

            var albumTracks = albumTracksData.Select(t => t.Id).ToList();
            // Create a set of source track titles to filter out same songs from singles/compilations
            var sourceTrackTitles = new HashSet<string>(
                albumTracksData.Select(t => t.Title.ToLowerInvariant()),
                StringComparer.InvariantCultureIgnoreCase);

            // Track intersection algorithm: Find albums that appear frequently in track recommendations
            var albumScores = new Dictionary<Guid, AlbumSimilarityScore>();

            // Limit tracks to check for performance (e.g., first 10 tracks for long albums)
            var tracksToCheck = albumTracks.Take(10).ToList();
            var tracksCheckedCount = tracksToCheck.Count;

            // Track the maximum match count to normalize scores
            int maxMatchCount = 0;
            double minDistance = double.MaxValue;

            foreach (var trackId in tracksToCheck)
            {
                // Get similar tracks for this track
                var similarTracks = await _embeddingService.GetSimilarTracksAsync(
                    trackId,
                    limit: 50,  // Fewer recommendations per track for performance
                    maxDistance: 0.25);  // Slightly more lenient for albums

                if (!similarTracks.Any())
                    continue;

                // Get album IDs and titles for similar tracks
                var similarTrackIds = similarTracks.Select(t => t.TrackId).ToList();
                var trackAlbumMap = await _context.Tracks
                    .Where(t => similarTrackIds.Contains(t.Id))
                    .Select(t => new { t.Id, t.AlbumId, t.Title })
                    .ToListAsync();

                // Aggregate scores by album
                foreach (var similar in similarTracks)
                {
                    var trackAlbum = trackAlbumMap.FirstOrDefault(t => t.Id == similar.TrackId);
                    if (trackAlbum == null || trackAlbum.AlbumId == albumId)
                        continue; // Skip tracks without album or from the same album

                    // Skip if this track has the same title as one in the source album (e.g., single release)
                    if (sourceTrackTitles.Contains(trackAlbum.Title.ToLowerInvariant()))
                        continue;

                    if (!albumScores.TryGetValue(trackAlbum.AlbumId, out var score))
                    {
                        score = new AlbumSimilarityScore();
                        albumScores[trackAlbum.AlbumId] = score;
                    }

                    // Only count each track match once per album
                    if (!score.MatchedTracks.Contains(similar.TrackId))
                    {
                        score.MatchedTracks.Add(similar.TrackId);
                        score.MatchCount++;
                        score.TotalDistance += similar.Distance;
                        score.TrackDistances.Add(similar.Distance);

                        // Track max/min for normalization
                        maxMatchCount = Math.Max(maxMatchCount, score.MatchCount);
                        minDistance = Math.Min(minDistance, similar.Distance);
                    }
                }
            }

            if (!albumScores.Any())
            {
                _logger.LogInformation("No similar albums found for album {AlbumId}", albumId);
                return new List<AlbumRecommendationDto>();
            }

            // Sort albums primarily by average distance (ascending), then by match count (descending)
            // This prioritizes sonic similarity over simple match count
            var topAlbums = albumScores
                .OrderBy(kvp => kvp.Value.AverageDistance)
                .ThenByDescending(kvp => kvp.Value.MatchCount)
                .Take(10)  // Return top 10 albums (matches UI display)
                .ToList();

            // Fetch full album info
            var albumIds = topAlbums.Select(kvp => kvp.Key).ToList();
            var albums = await _context.Albums
                .Where(a => albumIds.Contains(a.Id))
                .ProjectToSimpleAlbumDto()
                .ToListAsync();

            // Get track counts for target albums to normalize scores
            var albumTrackCounts = await _context.Albums
                .Where(a => albumIds.Contains(a.Id))
                .Select(a => new { a.Id, TrackCount = a.Tracks.Count })
                .ToDictionaryAsync(a => a.Id, a => a.TrackCount);

            // Create recommendation DTOs with similarity scores
            var albumDict = albums.ToDictionary(a => a.Id);
            var recommendations = new List<AlbumRecommendationDto>();

            foreach (var albumScore in topAlbums)
            {
                if (!albumDict.TryGetValue(albumScore.Key, out var album))
                    continue;

                var score = albumScore.Value;

                // Get target album track count for normalization
                int targetAlbumTrackCount = albumTrackCounts.GetValueOrDefault(albumScore.Key, 10);

                // Simple, effective similarity calculation
                // Prioritize sonic similarity (distance) with basic match count consideration

                // Distance score: Use best 3 tracks average to prevent single/EP bias
                // Singles use their 1 track, albums use best 3, creating fair comparison
                double avgDist = score.GetBestNAverage(3);
                double distanceScore = 1.0 - Math.Min(avgDist * 2.5, 1.0); // Scale 0-0.4 distance to 1-0 score

                // Gentle penalty for very short releases
                // Just enough to prevent single-track dominance
                double albumSizePenalty = targetAlbumTrackCount switch
                {
                    1 => 0.75,     // Single track: 25% penalty
                    2 => 0.85,     // 2-track single: 15% penalty
                    3 => 0.92,     // 3-track EP: 8% penalty
                    _ => 1.0       // 4+ tracks: no penalty
                };

                // Match score: Balance between raw count and coverage
                // Use sqrt to reduce impact of album size without extreme bias either way
                double sizeAdjustedMatchScore = score.MatchCount / Math.Max(Math.Sqrt(targetAlbumTrackCount), 1.0);
                double normalizedMatchScore = Math.Min(1.0, sizeAdjustedMatchScore / 3.0); // Normalize to 0-1 range

                // Reduce match score weight since distance is more reliable
                // 92% distance, 8% match count - distance is what really matters
                double combinedScore = (distanceScore * 0.92) + (normalizedMatchScore * 0.08);

                // Apply album size penalty
                combinedScore *= albumSizePenalty;

                // Simple boost for very close matches to create some differentiation
                if (avgDist < 0.15)
                    combinedScore = Math.Min(1.0, combinedScore * 1.1);

                // Convert to percentage
                int similarityPercentage = (int)Math.Round(combinedScore * 100);

                recommendations.Add(new AlbumRecommendationDto
                {
                    Album = album,
                    SimilarityPercentage = Math.Min(100, Math.Max(0, similarityPercentage))
                });
            }

            // Sort by similarity score (highest first); one entry per album when it was released more than once
            recommendations = recommendations
                .OrderByDescending(r => r.SimilarityPercentage)
                .DistinctBy(r => AlbumKey(r.Album))
                .ToList();

            // Populate artwork for all recommended albums
            var albumDtos = recommendations.Select(r => r.Album).ToList();
            await _albumMappingHelper.MapAlbums(albumDtos);

            _logger.LogInformation("Found {Count} similar albums for album {AlbumId}", recommendations.Count, albumId);
            return recommendations;
        }

        public async Task<List<MusicLibraryDto>> GetMusicLibraries()
        {
            return await _context
                .MusicLibraries
                .ProjectToMusicLibraryDto()
                .ToListAsync();
        }

        public async Task<AddFoldersResult> AddMusicFolders(IReadOnlyList<NewMusicFolder> folders,
            Func<IReadOnlyList<string>, bool>? holdScans = null, CancellationToken cancellationToken = default)
        {
            // The disk first: it can take long, and nothing else of Coral waits for it
            var onDisk = await SlowDisk.Read(() => folders.Select(f => MusicFolderChecks.OpenProblem(f.Path)).ToList(), cancellationToken);
            var problems = MusicFolderChecks.Check(folders, onDisk, await StoredPaths());
            if (problems.Count > 0)
                return new AddFoldersResult([], problems, false);
            var hold = holdScans != null
                       && await SlowDisk.Read(() => holdScans(folders.Select(f => LibraryPaths.Normalize(f.Path)).ToList()), cancellationToken);

            List<MusicLibrary> libraries;
            // Takes SQLite's write lock at its start, so of two equal calls the second sees the folders of the first
            await using (var transaction = _context.Database.CurrentTransaction == null   // a test's own does the same
                             ? await _context.Database.BeginTransactionAsync(CancellationToken.None)
                             : null)
            {
                problems = MusicFolderChecks.Check(folders, onDisk, await StoredPaths());
                if (problems.Count > 0)
                    return new AddFoldersResult([], problems, false);
                libraries = folders.Select(f => new MusicLibrary
                {
                    LibraryPath = LibraryPaths.Normalize(f.Path),
                    AlbumsWithoutName = f.AlbumsWithoutName,
                    ScanHeld = hold,
                    AudioFiles = [],
                }).ToList();
                _context.MusicLibraries.AddRange(libraries);
                await _context.SaveChangesAsync(CancellationToken.None);
                if (transaction != null) await transaction.CommitAsync(CancellationToken.None);
            }

            foreach (var library in libraries)
            {
                if (hold)
                {
                    _logger.LogInformation("Library added. Its scan waits for the GPU answer: {Path}", library.LibraryPath);
                    continue;
                }
                var requestId = Guid.NewGuid();
                await _scanChannel.Queue(new ScanJob(library, RequestId: requestId, Trigger: ScanTrigger.LibraryAdded), CancellationToken.None);
                _logger.LogInformation("Library added and scan queued: {Path} (RequestId: {RequestId})", library.LibraryPath, requestId);
            }
            return new AddFoldersResult(libraries, [], hold);

            Task<List<string>> StoredPaths() => _context.MusicLibraries.OrderBy(l => l.LibraryPath).Select(l => l.LibraryPath).ToListAsync(cancellationToken);
        }

        public async Task<bool> SetAlbumsWithoutName(Guid libraryId, AlbumsWithoutName choice)
        {
            // In one step: of two equal requests, one changes it
            var changed = await _context.MusicLibraries
                .Where(l => l.Id == libraryId && l.AlbumsWithoutName != choice && !l.Removing)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(l => l.AlbumsWithoutName, choice)
                    .SetProperty(l => l.AlbumNamesPending, true));
            var library = await _context.MusicLibraries.AsNoTracking().SingleOrDefaultAsync(l => l.Id == libraryId && !l.Removing);
            if (library != null && changed > 0)
                await _scanChannel.Queue(new ScanJob(library, ScanType.Regroup, RequestId: Guid.NewGuid()));
            return library != null;
        }

        public async Task<FolderRemoval?> CountRemoval(Guid libraryId)
        {
            if (!await _context.MusicLibraries.AnyAsync(l => l.Id == libraryId && !l.Removing)) return null;
            return new FolderRemoval(
                await _context.Tracks.CountAsync(t => t.AudioFile.LibraryId == libraryId),
                await _context.Albums.CountAsync(a => a.Tracks.Any() && a.Tracks.All(t => t.AudioFile.LibraryId == libraryId)));
        }

        public async Task<bool> RemoveMusicFolder(Guid libraryId)
        {
            var marked = await _context.MusicLibraries.Where(l => l.Id == libraryId && !l.Removing)
                .ExecuteUpdateAsync(set => set.SetProperty(l => l.Removing, true));
            var library = await _context.MusicLibraries.AsNoTracking().SingleOrDefaultAsync(l => l.Id == libraryId);
            if (library != null && marked > 0)
            {
                _runningScan?.Stop(libraryId);
                await _scanChannel.Queue(new ScanJob(library, ScanType.Remove, RequestId: Guid.NewGuid()));
            }
            return library != null;
        }

        public async Task<MusicLibrary?> GetMusicLibrary(Guid libraryId)
        {
            return await _context.MusicLibraries.FindAsync(libraryId);
        }
    }
}
