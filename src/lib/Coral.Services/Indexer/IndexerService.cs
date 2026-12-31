using System.Linq.Expressions;
using Coral.Services.Tagging;
using System.Text;
using System.Text.RegularExpressions;
using Coral.BulkExtensions;
using Coral.Database;
using Coral.Database.Models;
using Coral.Services.Helpers;
using Coral.Services.Sharing;
using Diacritics.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Coral.Services.Indexer;

public interface IIndexerService
{
    Task DeleteTrack(string filePath);
    Task HandleRename(string oldPath, string newPath);

    IAsyncEnumerable<IndexEvent> IndexDirectoryGroups(
        IAsyncEnumerable<DirectoryGroup> directoryGroups,
        MusicLibrary library,
        CancellationToken cancellationToken = default);

    Task FinalizeIndexing(MusicLibrary library, CancellationToken cancellationToken = default);

    /// <summary>
    /// Takes a music folder out of Coral, from the database alone: its files are never touched, and may be away. What
    /// belongs to its tracks is remembered (<see cref="TrackMemory"/>).
    /// </summary>
    Task RemoveLibrary(MusicLibrary library);

    /// <summary>
    /// Before the first scan of a music folder that was added with Combine: the music folders inside it become part of
    /// it, in the database alone. Their tracks stay as they are.
    /// </summary>
    /// <returns>True when the drive of one of them is away: nothing was changed, and this scan must not run.</returns>
    Task<bool> TakeInFoldersInside(MusicLibrary library, CancellationToken cancellationToken = default);

    /// <summary>
    /// Joins the split albums of this library and splits joins that no longer hold (<see cref="AlbumJoins"/>), from
    /// the database alone. Then deletes emptied albums, sets order, credits and types, and writes the search text of
    /// every joined album, and clears <see cref="MusicLibrary.AlbumJoinsPending"/>. Run again after a stop, it
    /// finishes what the first run left.
    /// </summary>
    Task<AlbumJoinResult> JoinAlbums(MusicLibrary library, CancellationToken cancellationToken = default);

    /// <summary>
    /// Puts the library's loose files (<see cref="LooseFiles"/>) on the albums its
    /// <see cref="MusicLibrary.AlbumsWithoutName"/> gives them, without a scan: only these files are read again, and
    /// only their album changes. Saves everything itself. It stops between two folders, with the moves so far complete;
    /// <see cref="MusicLibrary.AlbumNamesPending"/> then stays, and the next scan or job does the rest.
    /// </summary>
    /// <param name="counted">Hears how many files are read, before the first one.</param>
    IAsyncEnumerable<IndexEvent> RegroupLooseFiles(MusicLibrary library, Func<int, Task>? counted = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// How many albums the library's tracks are on, and how many there would be with the other choice for albums
    /// without a name. Changes nothing. Null when there is no such library, or it was never scanned to the end.
    /// </summary>
    Task<AlbumCounts?> CountAlbums(Guid libraryId, CancellationToken cancellationToken = default);
}

public enum IndexerOperation
{
    Create, Update, Delete,
    /// <summary>A file in the scan that holds no audio: not indexed.</summary>
    Skip,
    /// <summary>
    /// Every track created before this event is now saved. Not a file: FilePath is empty and Track is null.
    /// Tracks created after the last of these are saved by FinalizeIndexing.
    /// </summary>
    BatchSaved
}

public record IndexEvent(IndexerOperation Operation, string FilePath, Track? Track);

public partial class IndexerService : IIndexerService
{
    private readonly CoralDbContext _context;
    private readonly ISearchService _searchService;
    private readonly IArtworkService _artworkService;
    private readonly IEmbeddingService _embeddingService;
    private readonly ILogger<IndexerService> _logger;

    private const int DirectoriesPerBatch = 50; // ~500-1000 tracks per batch


    public IndexerService(
        CoralDbContext context,
        ISearchService searchService,
        ILogger<IndexerService> logger,
        IArtworkService artworkService,
        IEmbeddingService embeddingService)
    {
        _context = context;
        _searchService = searchService;
        _logger = logger;
        _artworkService = artworkService;
        _embeddingService = embeddingService;
        _memory = new TrackMemory(context, artworkService, embeddingService, logger);
    }

    private readonly TrackMemory _memory;


    public async Task DeleteTrack(string filePath)
    {
        var track = await _context.Tracks
            .Include(t => t.AudioFile)
            .FirstOrDefaultAsync(t => t.AudioFile.FilePath == filePath);

        if (track == null)
        {
            _logger.LogWarning("Track {FilePath} not found", filePath);
            return;
        }

        _context.Tracks.Remove(track);
        await _context.SaveChangesAsync();
        await DeleteEmptyArtistsAndAlbums();
    }

    public async Task HandleRename(string oldPath, string newPath)
    {
        var audioFile = await _context.AudioFiles.FirstOrDefaultAsync(af => af.FilePath == oldPath);
        if (audioFile == null)
        {
            _logger.LogWarning("Audio file {OldPath} not found", oldPath);
            return;
        }

        audioFile.FilePath = newPath;
        audioFile.UpdatedAt = File.GetLastWriteTimeUtc(newPath);
        await _context.SaveChangesAsync();
    }

    private readonly Dictionary<Guid, string> _albumsForArtworkProcessing = new();

    // Albums of loose files that show no picture, with the folders that have none for them: an earlier scan's picture
    // goes once that is every folder of the album (ProcessPendingArtworksAsync)
    private readonly Dictionary<Guid, HashSet<string>> _albumsWithoutArtwork = new();
    // Of those, the albums whose cover is the picture of a file that left for an album of its own
    private readonly HashSet<Guid> _albumsWithAPictureThatLeft = new();

    // Albums given artwork during this scan: each is picked once, so an album spread over folders (CD1, CD2) or
    // batches doesn't flip between pictures
    private readonly HashSet<Guid> _albumsPickedThisScan = new();

    /// <summary>The admin's artist-name rules (W19), loaded once per scan.</summary>
    private ArtistNameRules? _nameRules;

    /// <summary>Tags changed only in Coral, by file path, loaded once per scan.</summary>
    private Dictionary<string, Dictionary<string, string?>> _overrides = new();

    /// <summary>The file as ATL reads it, with the tags changed only in Coral in place of the file's own.</summary>
    private ATL.Track ReadFile(string path)
    {
        var track = AtlFile.Read(path);
        if ((_overrides.GetValueOrDefault(path) ?? _memory.Match(track)) is { } overrides)
            AtlOverrides.Apply(track, overrides);
        return track;
    }

    // Albums with tracks indexed since the last batch was saved: they get their credits, order and type with it
    private readonly HashSet<Guid> _albumsInBatch = new();

    // Files indexed since the last batch was saved: id -> write time on disk (see UntilSaved)
    private readonly Dictionary<Guid, DateTime> _filesInBatch = new();

    // Tracks moved to another album during this scan (regrouping): old album -> new album -> track count. A favourite
    // on an album left empty follows most of its tracks.
    private readonly Dictionary<Guid, Dictionary<Guid, int>> _albumMoves = new();

    // A track was written or deleted in this scan: its albums may join or split (AlbumJoins). Kept in the database too
    // (MusicLibrary.AlbumJoinsPending), so a scan stopped before FinalizeIndexing leaves the join step to the next one.
    private bool _tracksChanged;

    private async Task TracksChanged(MusicLibrary library)
    {
        if (_tracksChanged)
            return;
        _tracksChanged = true;
        await _context.MusicLibraries.Where(l => l.Id == library.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(l => l.AlbumJoinsPending, true));
    }
    // Emptied albums by their key, for a new album of that key (AlbumRedirects). Loaded once per scan.
    private Dictionary<AlbumRedirects.Key, AlbumRedirects.OldAlbum>? _oldAlbums;

    // Of those, the ones this scan made again, by id
    private readonly Dictionary<Guid, AlbumRedirects.OldAlbum> _albumsGivenBack = new();

    // The library's choice for its loose files, read once per scan: a change meanwhile queues a regroup of its own
    private AlbumsWithoutName _albumsWithoutName;

    // A folder's first scan (it has never finished one): its new albums get the oldest date of their files
    private bool _firstScan;

    // During a first scan, each file's added date by path (FileDates), from the listing
    private readonly Dictionary<string, DateTime> _fileDates = new();

    // Albums made during a first scan: id -> oldest file date of their tracks so far, null while none has one
    private readonly Dictionary<Guid, DateTime?> _albumDates = new();

    // Albums whose date moved back since the dates were last written (WriteAlbumDates)
    private readonly HashSet<Guid> _albumDatesToWrite = new();

    /// <param name="onlyLoose">
    /// Read again for the loose files' rule (stored files that may be loose): only the files that are loose when read
    /// are indexed. A tagged one is left as it is.
    /// </param>
    private async Task<List<IndexEvent>> IndexDirectory(List<FileInfo> tracksInDirectory, MusicLibrary library,
        CancellationToken cancellationToken, bool onlyLoose = false)
    {
        if (_firstScan)
        {
            foreach (var file in tracksInDirectory)
            {
                if (FileDates.Added(file) is { } added) _fileDates[file.FullName] = added;
            }
        }
        var (analyzedTracks, skipped) = await SlowDisk.Read(() => ReadTracksInDirectory(tracksInDirectory, cancellationToken), cancellationToken);
        var skipEvents = skipped.Select(path => new IndexEvent(IndexerOperation.Skip, path, null)).ToList();
        await RememberSkipped(library, skipped);
        if (onlyLoose)
        {
            _readTagged.UnionWith(analyzedTracks.Where(t => !LooseFiles.IsLoose(t)).Select(t => t.Path));
            analyzedTracks.RemoveAll(t => !LooseFiles.IsLoose(t));
            _looseFilesReadAgain += analyzedTracks.Count;
        }
        if (analyzedTracks.Count == 0)
        {
            return skipEvents;
        }
        var storedSiblings = await Prepare(analyzedTracks, cancellationToken);

        // Loose files: which of them is an album of its own depends on all of them, so the folder's other loose files
        // are read too (a rescan reads only the changed ones). Also when a file read now was loose and isn't any more
        // (it got an album tag): the others may now all have the same picture.
        _ownAlbumFiles = new HashSet<string>(StringComparer.Ordinal);
        _ownAlbumTracks = [];
        _loosePlan = null;
        _readToCompare = [];
        var storedLoose = await StoredLooseFiles(Path.GetDirectoryName(analyzedTracks[0].Path)!);
        if (analyzedTracks.Any(LooseFiles.IsLoose) || analyzedTracks.Any(t => storedLoose.Any(f => f.Path == t.Path)))
        {
            var readNow = analyzedTracks.Select(t => t.Path).Concat(skipped).ToHashSet(StringComparer.Ordinal);
            var others = storedLoose.Where(f => !readNow.Contains(f.Path) && File.Exists(f.Path)).DistinctBy(f => f.Path).ToList();
            if (others.Count > 0)
            {
                _readToCompare = others.ToDictionary(f => f.Path, StringComparer.Ordinal);
                var (more, moreSkipped) = await SlowDisk.Read(
                    () => ReadTracksInDirectory(others.Select(f => new FileInfo(f.Path)).ToList(), cancellationToken), cancellationToken);
                skipEvents.AddRange(moreSkipped.Select(path => new IndexEvent(IndexerOperation.Skip, path, null)));
                await RememberSkipped(library, moreSkipped);
                // Stored before OwnAlbumTagged was kept, a file may turn out tagged: it is left as it is
                _readTagged.UnionWith(more.Where(t => !LooseFiles.IsLoose(t)).Select(t => t.Path));
                more.RemoveAll(t => !LooseFiles.IsLoose(t));
                analyzedTracks.AddRange(more);
                storedSiblings = await Prepare(analyzedTracks, cancellationToken);
            }
            var loose = analyzedTracks.Where(LooseFiles.IsLoose).ToList();
            if (loose.Count > 0)
            {
                _loosePlan = LooseFiles.Plan(loose.Select(LooseFiles.Read).ToList(), _albumsWithoutName);
                _ownAlbumFiles = _loosePlan.OwnAlbum;
                _ownAlbumTracks = loose.Where(t => _loosePlan.OwnAlbum.Contains(t.Path)).ToList();
                _folderOnlyLoose = loose.Count == analyzedTracks.Count && storedSiblings.All(s => string.IsNullOrWhiteSpace(s.Album));
            }
        }

        // One album name and one album artist (or, untagged, one artist): see AlbumIdentity. A loose file with an
        // album of its own, or of its artist (UnknownAlbum), makes the folder one of single files.
        bool folderIsAlbum = _ownAlbumFiles.Count == 0 && _loosePlan is not { UnknownAlbum.Count: > 0 } && analyzedTracks
            .Select(x => new { x.Album, GroupKey = AlbumIdentity.GroupKey(x) })
            .Distinct().Count() == 1;

        var parent = Directory.GetParent(tracksInDirectory.First().FullName)?.FullName;

        if (folderIsAlbum)
        {
            _logger.LogDebug("Indexing {Path} as album", parent);
            return [.. await IndexAlbumBulk(analyzedTracks, library, cancellationToken), .. skipEvents];
        }

        _logger.LogDebug("Indexing {Path} as single files", parent);
        return [.. await IndexSingleFilesBulk(analyzedTracks, library, cancellationToken), .. skipEvents];
    }

    /// <summary>
    /// Fills in what the files read now lack from their folder's other files (stored, and other disc folders), and lets
    /// a release adopt its untagged files. Returns the stored siblings.
    /// </summary>
    private async Task<List<FolderSibling>> Prepare(List<ATL.Track> tracks, CancellationToken cancellationToken)
    {
        var storedSiblings = await StoredSiblings(tracks);
        var otherDiscs = await SlowDisk.Read(() => OtherDiscFolders(tracks), cancellationToken);
        FillMissingReleaseFields(tracks, [.. storedSiblings, .. otherDiscs]);
        DiscNumberFromFolder(tracks);
        AdoptUntaggedFiles(tracks, storedSiblings);
        return storedSiblings;
    }

    // The folder being indexed: its loose files with an album of their own, and the plan for its loose files
    private IReadOnlySet<string> _ownAlbumFiles = new HashSet<string>();
    private List<ATL.Track> _ownAlbumTracks = [];
    private LoosePlan? _loosePlan;
    // Every file of the folder being indexed, stored or read now, is loose
    private bool _folderOnlyLoose;
    // Its unchanged loose files, read again only to compare them with the changed ones: as they are stored
    private Dictionary<string, StoredFile> _readToCompare = [];

    /// <summary>
    /// Whether the file was read only to compare it and stays on the album it is on: then nothing of it is saved again.
    /// A folder of dubs or downloads has hundreds of them, and saving them all made one tag edit take 20 seconds.
    /// </summary>
    private bool StaysAsStored(string path, Album album) =>
        _readToCompare.TryGetValue(path, out var stored) && stored.AlbumId == album.Id && stored.Tagged == false
        && stored.OwnAlbumName != null && stored.GroupedBy == _albumsWithoutName;

    /// <summary>The stored files of this folder (not its subfolders) that were loose when they were read.</summary>
    private async Task<List<StoredFile>> StoredLooseFiles(string directory) =>
        (await StoredFilesIn(directory)).Where(MaybeLoose).ToList();

    /// <summary>
    /// Whether a stored file may be loose. Stored before OwnAlbumTagged was kept, it may when its album is named after
    /// its folder, as an untagged file's is: reading it again tells.
    /// </summary>
    private static bool MaybeLoose(bool? ownAlbumTagged, string path, string albumName) =>
        ownAlbumTagged == null ? albumName == Path.GetFileName(Path.GetDirectoryName(path)) : !ownAlbumTagged.Value;

    private bool MaybeLoose(StoredFile file) =>
        !_readTagged.Contains(file.Path) && MaybeLoose(file.Tagged, file.Path, file.OwnAlbumName ?? file.AlbumName);

    private int _looseFilesReadAgain;
    // Files read again for that rule that turned out tagged: they stay as stored, and count as tagged siblings
    private readonly HashSet<string> _readTagged = new(StringComparer.Ordinal);

    // This scan made the one-time correction of loose files (MusicLibrary.LooseFilesPending)
    private bool _looseFilesCorrected;

    // Folders whose loose files are read again before the scan's own folders (see IndexDirectoryGroups)
    private readonly HashSet<string> _looseFoldersToRead = new(StringComparer.Ordinal);

    /// <summary>
    /// For the one-time correction: the folders of the library where loose files share an album that has a cover.
    /// Only there could the cover be another file's picture.
    /// </summary>
    private async Task<List<string>> FoldersWithLooseCovers(MusicLibrary library)
    {
        var rows = await _context.Tracks.AsNoTracking()
            .Where(t => t.AudioFile.LibraryId == library.Id && t.Album.Artwork != null && t.OwnAlbumTagged != true
                        && t.Album.Tracks.Count() > 1)
            .Select(t => new { t.AudioFile.FilePath, t.OwnAlbumTagged, t.OwnAlbumName, t.Album.Name })
            .ToListAsync();
        return rows
            .Where(t => MaybeLoose(t.OwnAlbumTagged, t.FilePath, t.OwnAlbumName ?? t.Name))
            .Select(t => Path.GetDirectoryName(t.FilePath)!)
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    private async Task<List<IndexEvent>> IndexAlbumBulk(List<ATL.Track> tracks, MusicLibrary library, CancellationToken cancellationToken)
    {
        // In album order, so album credits come out in the order they first appear
        tracks = tracks
            .OrderBy(t => t.DiscNumber ?? 0)
            .ThenBy(t => t.TrackNumber ?? 0)
            .ThenBy(t => t.Path, StringComparer.Ordinal)
            .ToList();

        // Parse all artists for all tracks (deduplicated automatically by BulkInsertContext caching)
        var artistsForTracks = new Dictionary<ATL.Track, List<ArtistWithRole>>();
        foreach (var track in tracks)
        {
            var artists = await ParseArtistsBulk(track.Artist, track.Title);
            artistsForTracks.Add(track, artists);
        }

        // Collect all unique album artists from all tracks (for various artist releases), in order of appearance
        var allArtistsWithRoles = tracks.SelectMany(t => artistsForTracks[t]).ToList();
        var albumArtists = allArtistsWithRoles
            .GroupBy(a => a.ArtistId)
            .Select(g => g.First()) // Take first occurrence of each unique artist
            .ToList();

        // Get or create album with bulk caching. Its type is set after the scan (AlbumTypes).
        var firstTrack = tracks.First();
        var album = await GetAlbumBulk(albumArtists, firstTrack);

        // Index each track
        List<IndexEvent> events = [];
        foreach (var trackToIndex in tracks)
        {
            // Between two tracks: a new one isn't saved yet, a changed one is saved whole
            cancellationToken.ThrowIfCancellationRequested();
            if (StaysAsStored(trackToIndex.Path, album))
                continue;
            var trackGenres = await GetGenresBulk(trackToIndex.Genre);

            events.Add(await IndexTrackBulk(artistsForTracks[trackToIndex], album, trackGenres, trackToIndex, library));
        }

        // After the tracks: whether any moved in from another album decides if its artwork is picked again
        await PickArtwork(album, tracks, folderIsAlbum: true, cancellationToken);
        return events;
    }

    private async Task<List<IndexEvent>> IndexSingleFilesBulk(List<ATL.Track> tracks, MusicLibrary library, CancellationToken cancellationToken)
    {
        List<IndexEvent> events = [];
        var tracksByAlbum = new Dictionary<Guid, AlbumTracks>();
        foreach (var track in tracks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var artists = await ParseArtistsBulk(track.Artist, track.Title);

            // Create single-track album
            var album = await GetAlbumBulk(artists, track);
            var stays = StaysAsStored(track.Path, album);
            // An album of its own shows its own picture, which is the one it has
            if (stays && _ownAlbumFiles.Contains(track.Path) && _readToCompare[track.Path].HasCover)
                continue;
            if (!tracksByAlbum.TryGetValue(album.Id, out var entry))
            {
                entry = new AlbumTracks(album, []);
                tracksByAlbum[album.Id] = entry;
            }
            entry.Tracks.Add(track);
            if (stays)
                continue;

            var genres = await GetGenresBulk(track.Genre);
            events.Add(await IndexTrackBulk(artists, album, genres, track, library));
        }

        // Each album from its own tracks' art; a mixed folder's loose image belongs to none of them. But a folder of
        // one release split by album artist ("Mix / Guest Mix" by A, B and C) is still that release's folder: every
        // piece gets its image, as the whole would have.
        var oneRelease = OneRelease(tracks.Select(t => t.Album));
        foreach (var (album, albumTracks) in tracksByAlbum.Values)
        {
            await PickArtwork(album, AlbumOrder(albumTracks), folderIsAlbum: oneRelease, cancellationToken);
        }
        return events;
    }

    private record AlbumTracks(Album Album, List<ATL.Track> Tracks);

    private static List<ATL.Track> AlbumOrder(IEnumerable<ATL.Track> tracks) => tracks
        .OrderBy(t => t.DiscNumber ?? 0)
        .ThenBy(t => t.TrackNumber ?? 0)
        .ThenBy(t => t.Path, StringComparer.Ordinal)
        .ToList();

    /// <summary>
    /// Queues the album's artwork (see AlbumArtworkSource). A folder that is one album: its image (the user's choice),
    /// kept once the album has artwork; with no image there, or an all-black one, its tracks' art. Anywhere else (Downloads, loose files):
    /// the first of these tracks with embedded art that reads completely, never the folder's image. On a rescan a
    /// track's own art replaces what the album had, and an album that gained tracks from another (regrouped, tags
    /// fixed) is picked again.
    /// Loose files (see LooseFiles): one with an album of its own takes its own picture. The album of the others takes
    /// no track's picture unless they all have the same one: it shows the folder's image when the folder holds only
    /// loose files, else none, and loses the picture an earlier scan gave it. An Unknown Album never has one: its
    /// tracks come from many folders.
    /// </summary>
    private async Task PickArtwork(Album album, List<ATL.Track> tracksInAlbumOrder, bool folderIsAlbum, CancellationToken cancellationToken)
    {
        // The user chose this album's cover, or none, in Coral: it stays
        if (await CoverRows.Decide(_context, album.Id))
            return;
        if (UnknownAlbum.Is(album.GroupKey))
            return;
        // Regrouping changes no file: an album that got no tracks keeps the cover it has
        if (_regrouping && !ReceivedTracks(album.Id)
            && await _context.Artworks.AnyAsync(a => a.AlbumId == album.Id, CancellationToken.None))
            return;

        var embedded = true;
        if (_ownAlbumFiles.Contains(tracksInAlbumOrder[0].Path))
        {
            folderIsAlbum = false;
        }
        else if (_loosePlan is { FolderAlbumKeepsPicture: false } && tracksInAlbumOrder.All(LooseFiles.IsLoose))
        {
            folderIsAlbum = _folderOnlyLoose;
            embedded = false;
        }

        // Without the image library nothing is copied or extracted, so no copy is left without artwork
        if (_albumsPickedThisScan.Contains(album.Id) || !_artworkService.CanReadImages())
            return;

        string? artworkPath = null;
        var folderImage = folderIsAlbum
            ? await SlowDisk.Read(() => AlbumFolderImage(tracksInAlbumOrder[0].Path), cancellationToken)
            : null;
        if (folderImage != null)
        {
            if (!ReceivedTracks(album.Id) && await _context.Artworks.AnyAsync(a => a.AlbumId == album.Id))
            {
                _albumsPickedThisScan.Add(album.Id);
                return;
            }
            // An all-black image shows nothing: the tracks' own art is used instead
            if (await SlowDisk.Read(() => ArtworkImage.AllBlack(folderImage), cancellationToken))
                folderImage = null;
        }
        if (folderImage == null && !embedded)
        {
            // Not picked: another folder of this album can still have a picture for it
            if (!_albumsWithoutArtwork.TryGetValue(album.Id, out var without))
                _albumsWithoutArtwork[album.Id] = without = new HashSet<string>(StringComparer.Ordinal);
            without.UnionWith(tracksInAlbumOrder.Select(t => Path.GetDirectoryName(t.Path)!));
            if (await SlowDisk.Read(() => CoverIsAPictureThatLeft(album.Id), cancellationToken))
                _albumsWithAPictureThatLeft.Add(album.Id);
            return;
        }
        // No artwork failure may stop the scan: the album is indexed without art
        try
        {
            if (folderImage != null)
                artworkPath = await SlowDisk.Read(() => _artworkService.CopyFolderArtwork(folderImage), cancellationToken);
            else
                artworkPath = await SlowDisk.Read(() => FirstEmbeddedArtwork(tracksInAlbumOrder), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning("Couldn't take the artwork for album {Album} ({Image}): {Reason}",
                album.Name, folderImage ?? tracksInAlbumOrder[0].Path, ex.Message);
            return;
        }

        if (artworkPath == null)
            return;
        _albumsPickedThisScan.Add(album.Id);
        _albumsForArtworkProcessing[album.Id] = artworkPath;
    }

    /// <summary>
    /// A copy of the first picture, in album order, that reads completely. A picture that doesn't (cut short, broken)
    /// is skipped and the next track's is tried; with none, null.
    /// </summary>
    private async Task<string?> FirstEmbeddedArtwork(List<ATL.Track> tracksInAlbumOrder)
    {
        foreach (var track in AlbumArtworkSource.WithPicture(tracksInAlbumOrder))
        {
            if (await _artworkService.ExtractEmbeddedArtwork(track) is { } copy)
                return copy;
        }
        return null;
    }

    /// <summary>
    /// Whether a folder is one release, from its tracks' album tags (one per track; null or empty for an untagged
    /// file): every tagged track carries the same album name, however its album artists split it, and tagged tracks
    /// outnumber untagged ones (a bonus file without tags, not a Mixes folder with one tagged mix).
    /// </summary>
    public static bool OneRelease(IEnumerable<string?> trackAlbumTags)
    {
        var tags = trackAlbumTags.Select(n => n?.Trim() ?? "").ToList();
        var tagged = tags.Where(t => t.Length > 0).ToList();
        return tagged.Distinct().Count() == 1 && tagged.Count > tags.Count - tagged.Count;
    }

    /// <summary>
    /// In a folder that is one release (see OneRelease), a file without an album tag (a bonus track, a ripped extra)
    /// joins that release instead of becoming an album of its own named after the folder: it takes the release's album
    /// name and album artist, and, without an artist tag, the album artist as its artist. Only the read tags change,
    /// never the file.
    /// </summary>
    /// <param name="tracks">The files read now.</param>
    /// <param name="stored">The folder's other indexed files, not read again this time (a rescan reads only changed
    /// files): they count towards the release as much as the files read now.</param>
    internal static void AdoptUntaggedFiles(List<ATL.Track> tracks, IReadOnlyList<FolderSibling> stored)
    {
        var untagged = tracks.Where(t => string.IsNullOrWhiteSpace(t.Album)).ToList();
        if (untagged.Count == 0)
            return;

        var all = tracks
            .Select(t => new FolderSibling(t.Album, t.AlbumArtist, t.Artist, t.Year, t.DiscTotal, t.TrackTotal))
            .Concat(stored)
            .ToList();
        if (!OneRelease(all.Select(t => t.Album)))
            return;

        var tagged = all.Where(t => !string.IsNullOrWhiteSpace(t.Album)).ToList();

        static string? MostCommon(IEnumerable<string?> values) => values
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .GroupBy(v => v!.Trim())
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => g.Key)
            .FirstOrDefault();

        var album = tagged[0].Album!.Trim();
        // The release's identity as its album key has it (name, year, totals: see GetAlbumBulk), so the file joins
        // the release itself, not a new album of the same name
        var identity = tagged
            .GroupBy(t => (t.Year, t.DiscTotal, t.TrackTotal))
            .OrderByDescending(g => g.Count())
            .First().Key;
        var albumArtist = MostCommon(tagged.Select(t => t.AlbumArtist));
        var artist = albumArtist ?? MostCommon(tagged.Select(t => t.Artist));
        foreach (var track in untagged)
        {
            track.Album = album;
            track.Year = identity.Year;
            track.DiscTotal = identity.DiscTotal;
            track.TrackTotal = identity.TrackTotal;
            if (albumArtist != null)
                track.AlbumArtist = albumArtist;
            if (string.IsNullOrWhiteSpace(track.Artist) && artist != null)
                track.Artist = artist;
            // Its place in the release from the file name ("06 - Mixed wav.wav" is track 6)
            if (track.TrackNumber is null or 0 && LeadingNumberRegex.Match(Path.GetFileName(track.Path)) is { Success: true } number)
                track.TrackNumber = int.Parse(number.Groups[1].Value);
        }
    }

    /// <summary>
    /// A tagged file missing its year, disc total or track total (null or 0) takes the value its siblings with the same
    /// album and album artist tags have (the most common): in its folder, stored or read now, and in the release's
    /// other disc folders (see OtherDiscFolders). These are part of the
    /// album key (see GetAlbumBulk), so without this a release whose wav and alac files carry no date splits into a
    /// dated album and a year-0 one. A value a file has is never changed.
    /// </summary>
    internal static void FillMissingReleaseFields(List<ATL.Track> tracks, IReadOnlyList<FolderSibling> stored)
    {
        static bool Missing(int? value) => value is null or 0;
        static string Key(string? album, string? albumArtist) => $"{album?.Trim()}\u0001{albumArtist?.Trim()}";

        var incomplete = tracks.Where(MissesReleaseFields).ToList();
        if (incomplete.Count == 0)
            return;

        var releases = tracks
            .Where(t => !string.IsNullOrWhiteSpace(t.Album))
            .Select(t => new FolderSibling(t.Album, t.AlbumArtist, t.Artist, t.Year, t.DiscTotal, t.TrackTotal))
            .Concat(stored.Where(s => !string.IsNullOrWhiteSpace(s.Album)))
            .GroupBy(s => Key(s.Album, s.AlbumArtist))
            .ToDictionary(g => g.Key, g => g.ToList());

        static int? MostCommon(IEnumerable<int?> values) => values
            .Where(v => !Missing(v))
            .GroupBy(v => v)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key)
            .Select(g => g.Key)
            .FirstOrDefault();

        foreach (var track in incomplete)
        {
            var siblings = releases[Key(track.Album, track.AlbumArtist)];
            if (Missing(track.Year) && MostCommon(siblings.Select(s => s.Year)) is { } year)
                track.Year = year;
            if (Missing(track.DiscTotal) && MostCommon(siblings.Select(s => s.DiscTotal)) is { } discTotal)
                track.DiscTotal = discTotal;
            if (Missing(track.TrackTotal) && MostCommon(siblings.Select(s => s.TrackTotal)) is { } trackTotal)
                track.TrackTotal = trackTotal;
        }
    }

    private static bool MissesReleaseFields(ATL.Track t) =>
        !string.IsNullOrWhiteSpace(t.Album) && (t.Year is null or 0 || t.DiscTotal is null or 0 || t.TrackTotal is null or 0);

    /// <summary>
    /// For files in a disc folder (CD2/) that miss their year or totals, the tags of the audio files in the release's
    /// other disc folders, read from disk: each folder is indexed on its own, and the order they are indexed in must
    /// not decide whether CD2 joins CD1's release.
    /// </summary>
    internal static List<FolderSibling> OtherDiscFolders(List<ATL.Track> tracks)
    {
        var directory = Path.GetDirectoryName(tracks[0].Path);
        var albumDirectory = AlbumIdentity.AlbumDirectory(tracks[0].Path);
        if (directory == null || albumDirectory == directory || !tracks.Any(MissesReleaseFields))
            return [];
        var siblings = new List<FolderSibling>();
        foreach (var discFolder in Directory.EnumerateDirectories(albumDirectory))
        {
            if (discFolder == directory || AlbumIdentity.DiscFolderNumber(discFolder) == null)
                continue;
            foreach (var file in Directory.EnumerateFiles(discFolder).Where(DirectoryScanner.IsAudioPath))
            {
                try
                {
                    var t = AtlFile.Read(file);
                    siblings.Add(new FolderSibling(t.Album, t.AlbumArtist, t.Artist, t.Year, t.DiscTotal, t.TrackTotal));
                }
                catch (Exception)
                {
                    // An unreadable sibling just doesn't count
                }
            }
        }
        return siblings;
    }

    /// <summary>A file in a disc folder without a disc number takes the folder's ("CD2/…" is disc 2).</summary>
    internal static void DiscNumberFromFolder(List<ATL.Track> tracks)
    {
        foreach (var track in tracks.Where(t => t.DiscNumber is null or 0))
        {
            if (AlbumIdentity.DiscFolderNumber(Path.GetDirectoryName(track.Path) ?? "") is { } disc)
                track.DiscNumber = disc;
        }
    }

    /// <summary>
    /// A file's tags as they count for <see cref="OneRelease"/> and for joining its release: album, album artist,
    /// artist, and the album key's year and totals.
    /// </summary>
    internal record FolderSibling(
        string? Album, string? AlbumArtist, string? Artist, int? Year, int? DiscTotal, int? TrackTotal);

    private static readonly Regex LeadingNumberRegex = new(@"^(\d{1,3})(?!\d)", RegexOptions.Compiled);

    /// <summary>
    /// The indexed files in the folder of <paramref name="tracks"/> that aren't among them, with their stored tags.
    /// Stored before OwnAlbumTagged was kept, a file on an album named after the folder, without an album artist tag, is an
    /// untagged one (see GetAlbumBulk).
    /// </summary>
    private async Task<List<FolderSibling>> StoredSiblings(List<ATL.Track> tracks) =>
        Path.GetDirectoryName(tracks[0].Path) is { } directory ? Siblings(await StoredFilesIn(directory), tracks) : [];

    private List<FolderSibling> Siblings(IEnumerable<StoredFile> folder, IEnumerable<ATL.Track> tracks)
    {
        var readNow = tracks.Select(t => t.Path).ToHashSet(StringComparer.Ordinal);
        return folder.Where(f => !readNow.Contains(f.Path))
            .Select(f => new FolderSibling(
                // A loose file's own album is named by its title (LooseFiles): it is untagged all the same
                f.Tagged == false
                || (f.Tagged == null && f.AlbumName == Path.GetFileName(f.Directory) && f.AlbumArtistTag == null
                    && !_readTagged.Contains(f.Path)) ? null : f.AlbumName,
                f.AlbumArtistTag, f.ArtistTag, f.Year, f.DiscTotal, f.TrackTotal))
            .ToList();
    }

    /// <summary>A track as it is stored, with its album and what its file's own tags make.</summary>
    /// <param name="Tagged">Track.OwnAlbumTagged. Null: stored before that was kept, so it may have an album name.</param>
    /// <param name="OwnAlbumName">Null: stored before the Own values were kept. Then the album's are the track's.</param>
    private record StoredFile(
        Guid TrackId, Guid LibraryId, string Path, bool? Tagged, AlbumsWithoutName? GroupedBy, string Title, string? ArtistTag,
        int? DiscNumber, int? TrackNumber,
        Guid AlbumId, string AlbumName, int? Year, int? DiscTotal, int? TrackTotal, string? GroupKey, string? AlbumArtistTag,
        bool IsCompilation, bool HasCover,
        string? OwnAlbumName, int? OwnYear, int? OwnDiscTotal, int? OwnTrackTotal, string? OwnGroupKey, string? OwnAlbumArtistTag,
        bool OwnIsCompilation)
    {
        public string Directory { get; } = System.IO.Path.GetDirectoryName(Path) ?? "";
    }

    private static readonly Expression<Func<Track, StoredFile>> ToStoredFile = t => new StoredFile(
        t.Id, t.AudioFile.LibraryId, t.AudioFile.FilePath, t.OwnAlbumTagged, t.GroupedBy, t.Title, t.ArtistTag,
        t.DiscNumber, t.TrackNumber,
        t.AlbumId, t.Album.Name, t.Album.ReleaseYear, t.Album.DiscTotal, t.Album.TrackTotal, t.Album.GroupKey, t.Album.AlbumArtistTag,
        t.Album.IsCompilation, t.Album.Artwork != null,
        t.OwnAlbumName, t.OwnReleaseYear, t.OwnDiscTotal, t.OwnTrackTotal, t.OwnGroupKey, t.OwnAlbumArtistTag,
        t.OwnIsCompilation);

    /// <summary>The stored files of this folder, not of its subfolders.</summary>
    private async Task<List<StoredFile>> StoredFilesIn(string directory)
    {
        var prefix = directory.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return (await _context.Tracks.AsNoTracking().Where(t => t.AudioFile.FilePath.StartsWith(prefix)).Select(ToStoredFile).ToListAsync())
            .Where(f => f.Directory == directory)
            .ToList();
    }

    /// <summary>
    /// The write time to store with a file for now: one that can't match the file. The next scan skips the files whose
    /// stored time matches, but a track is saved before the rest of its batch (its album's cover, or its artists), and a
    /// stop or a crash can come in between. So a file counts as read only once <see cref="MarkFilesRead"/> has run, and the
    /// next scan reads the files of an unfinished batch again.
    /// </summary>
    private DateTime UntilSaved(AudioFile file, DateTime writtenAt)
    {
        _filesInBatch[file.Id] = writtenAt;
        return writtenAt.AddSeconds(-1);
    }

    /// <summary>After a batch is saved: its files get their real write time, all of them or none.</summary>
    private async Task MarkFilesRead()
    {
        if (_filesInBatch.Count == 0) return;
        // A test's own transaction does the same
        await using var transaction = _context.Database.CurrentTransaction == null
            ? await _context.Database.BeginTransactionAsync()
            : null;
        foreach (var (id, writtenAt) in _filesInBatch)
        {
            await _context.AudioFiles.Where(f => f.Id == id)
                .ExecuteUpdateAsync(set => set.SetProperty(f => f.UpdatedAt, writtenAt));
        }
        if (transaction != null) await transaction.CommitAsync();
        _filesInBatch.Clear();
    }

    /// <summary>The tracks in AlbumMoves are found by their new album. Before MoveFavorites deletes the rows.</summary>
    private async Task RefreshSearchOfMovedTracks()
    {
        var moved = await _context.AlbumMoves.Select(m => m.TrackId).Distinct().ToListAsync();
        await TrackSearchText.Refresh(_context, moved, CancellationToken.None);
    }

    private HashSet<Guid> MovedAlbums() =>
        _albumMoves.Keys.Concat(_albumMoves.Values.SelectMany(targets => targets.Keys)).ToHashSet();

    private bool ReceivedTracks(Guid albumId) => _albumMoves.Values.Any(targets => targets.ContainsKey(albumId));

    /// <summary>The image in a track's folder, else in its album folder (the parent of CD1, Disc 2).</summary>
    internal static string? AlbumFolderImage(string trackPath)
    {
        var directory = Path.GetDirectoryName(trackPath)!;
        var albumDirectory = AlbumIdentity.AlbumDirectory(trackPath);
        return AlbumArtworkSource.FolderImage(directory)
               ?? (albumDirectory != directory ? AlbumArtworkSource.FolderImage(albumDirectory) : null);
    }

    private async Task<IndexEvent> IndexTrackBulk(
        List<ArtistWithRole> artists,
        Album album,
        List<Genre> genres,
        ATL.Track atlTrack,
        MusicLibrary library)
    {
        // Check if track already exists (for rescans). A path stored twice updates its newest copy, the one
        // DeleteMissingTracks keeps; the oldest would win at random and replace the track's id.
        var existingTrack = await _context.Tracks
            .Include(t => t.AudioFile)
            .Where(t => t.AudioFile.FilePath == atlTrack.Path)
            .OrderByDescending(t => t.AudioFile.UpdatedAt)
            .FirstOrDefaultAsync();

        await TracksChanged(library);
        DateAlbum(album.Id, atlTrack.Path);
        if (existingTrack == null)
            return new IndexEvent(IndexerOperation.Create, atlTrack.Path,
                await CreateTrackBulk(artists, album, genres, atlTrack, library));
        
        return new IndexEvent(IndexerOperation.Update, atlTrack.Path, await UpdateTrackBulk(existingTrack, artists, album, genres, atlTrack));
    }

    /// <summary>An album made during this first scan takes the file's date when it is older than the album's.</summary>
    private void DateAlbum(Guid albumId, string path)
    {
        if (!_albumDates.TryGetValue(albumId, out var date) || !_fileDates.TryGetValue(path, out var fileDate)) return;
        if (date != null && date <= fileDate) return;
        _albumDates[albumId] = fileDate;
        _albumDatesToWrite.Add(albumId);
    }

    /// <summary>
    /// Writes the dates of the albums made in this first scan, once they are saved. A date only moves back, so an
    /// album's date is the oldest of all its files read in this scan.
    /// </summary>
    private async Task WriteAlbumDates()
    {
        if (_albumDatesToWrite.Count == 0) return;
        foreach (var id in _albumDatesToWrite)
        {
            var date = _albumDates[id]!.Value;
            await _context.Albums.Where(a => a.Id == id && a.CreatedAt > date)
                .ExecuteUpdateAsync(set => set.SetProperty(a => a.CreatedAt, date));
        }
        _albumDatesToWrite.Clear();
    }

    private async Task<Track> CreateTrackBulk(
        List<ArtistWithRole> artists,
        Album album,
        List<Genre> genres,
        ATL.Track atlTrack,
        MusicLibrary library)
    {
        var audioMetadata = await GetAudioMetadataBulk(atlTrack);

        // Create new audio file using bulk extensions
        var audioFile = await _context.AudioFiles.GetOrAddBulk(
            af => af.FilePath,
            () => new AudioFile
            {
                Id = Guid.NewGuid(),
                FilePath = atlTrack.Path,
                FileSizeInBytes = new FileInfo(atlTrack.Path).Length,
                Codec = AtlCodec.From(atlTrack),
                AudioMetadata = audioMetadata,
                AudioMetadataId = audioMetadata.Id,
                Library = library,
                LibraryId = library.Id,
                CreatedAt = DateTime.UtcNow
            });

        audioFile.UpdatedAt = UntilSaved(audioFile, File.GetLastWriteTimeUtc(atlTrack.Path));

        // Build SearchText for track
        var trackTitle = TextSanitizer.SanitizeForUtf8(!string.IsNullOrEmpty(atlTrack.Title)
            ? atlTrack.Title
            : Path.GetFileName(atlTrack.Path))!;
        var trackIsrc = ReleaseTags.Isrc(atlTrack);
        var tags = ReleaseTags.Read(atlTrack);
        var label = await GetRecordLabelBulk(tags.Label);
        var searchText = BuildTrackSearchText(
            trackTitle,
            artists,
            album.Name,
            album.ReleaseYear,
            GenreSearchText(genres),
            tags,
            trackIsrc);

        var keyAndBpm = MusicalKeys.ReadTags(atlTrack);

        // Create new track using bulk extensions
        var old = _memory.Returning(atlTrack.Path);
        var track = await _context.Tracks.GetOrAddBulk(
            t => t.AudioFile!.FilePath,
            () => new Track
            {
                Id = old?.Id ?? Guid.NewGuid(),
                Title = trackTitle,
                Comment = TextSanitizer.SanitizeForUtf8(atlTrack.Comment),
                Genre = genres.FirstOrDefault(),
                GenreId = genres.FirstOrDefault()?.Id,
                DiscNumber = atlTrack.DiscNumber,
                TrackNumber = atlTrack.TrackNumber,
                DurationInSeconds = atlTrack.Duration,
                Isrc = trackIsrc,
                Album = album,
                AlbumId = album.Id,
                AudioFile = audioFile,
                AudioFileId = audioFile.Id,
                ArtistTag = TextSanitizer.SanitizeForUtf8(atlTrack.Artist),
                MusicalKey = keyAndBpm.MusicalKey,
                MusicalKeySource = keyAndBpm.MusicalKey != null ? MusicalKeySource.Tag : null,
                Bpm = keyAndBpm.Bpm,
                BpmSource = keyAndBpm.Bpm != null ? BpmSource.Tag : null,
                SearchText = searchText,
                CreatedAt = old?.CreatedAt ?? DateTime.UtcNow
            });
        if (old != null) TrackMemory.GiveAnalysis(track, old);
        SetOwnRelease(track, album, atlTrack);
        track.GroupedBy = LooseFiles.IsLoose(atlTrack) ? _albumsWithoutName : null;
        SetOwnTags(track, tags, label);

        // Register track-artist relationships for new tracks, in the order they appear
        for (var i = 0; i < artists.Count; i++)
        {
            _context.AddRelationshipBulk(track, artists[i], AppearanceOrder(i));
        }

        // And its genres, in the order the tag lists them
        for (var i = 0; i < genres.Count; i++)
        {
            _context.AddRelationshipBulk(track, genres[i], AppearanceOrder(i));
        }

        _logger.LogDebug("Created new track: {TrackPath}", atlTrack.Path);
        return track;
    }

    /// <summary>The file's format row, shared by every file with the same format (cached automatically).</summary>
    private Task<AudioMetadata> GetAudioMetadataBulk(ATL.Track atlTrack) =>
        _context.AudioMetadata.GetOrAddBulk(
            am => new {am.Codec, am.Bitrate, am.SampleRate, am.BitDepth, am.Channels},
            () => new AudioMetadata
            {
                Id = Guid.NewGuid(),
                Codec = atlTrack.AudioFormat.ShortName,
                Bitrate = AtlFormat.Bitrate(atlTrack),
                SampleRate = atlTrack.SampleRate,
                Channels = atlTrack.ChannelsArrangement?.NbChannels,
                BitDepth = atlTrack.BitDepth != -1 ? atlTrack.BitDepth : null,
                CreatedAt = DateTime.UtcNow
            });

    private async Task<Track> UpdateTrackBulk(
        Track existingTrack,
        List<ArtistWithRole> newArtists,
        Album newAlbum,
        List<Genre> newGenres,
        ATL.Track atlTrack)
    {
        var newGenre = newGenres.FirstOrDefault();
        var existingGenreIds = await _context.Set<TrackGenre>()
            .Where(l => l.TrackId == existingTrack.Id)
            .OrderBy(l => l.AppearanceOrder)
            .Select(l => l.GenreId)
            .ToListAsync();
        var genresChanged = !existingGenreIds.SequenceEqual(newGenres.Select(g => g.Id));

        // Query existing artist IDs directly from the database without loading the collection
        // This avoids tracking the ArtistWithRole entities, which would cause conflicts later
        // when we try to add new artists with the same IDs
        // In appearance order, so a change of order alone also counts as a change
        var existingArtistIds = await _context.Set<TrackArtist>()
            .Where(l => l.TracksId == existingTrack.Id)
            .OrderBy(l => l.AppearanceOrder)
            .Select(l => new { l.ArtistWithRole.ArtistId, l.ArtistWithRole.Role })
            .AsNoTracking()
            .ToListAsync();

        var newArtistIds = newArtists
            .Select(a => new { a.ArtistId, a.Role })
            .ToList();

        var artistsChanged = !existingArtistIds.SequenceEqual(newArtistIds);

        // The file may have been replaced, or was read while still being written (no duration, so no bitrate):
        // its format is read again like everything else.
        var audioMetadata = await GetAudioMetadataBulk(atlTrack);
        var formatChanged = existingTrack.AudioFile!.AudioMetadataId != audioMetadata.Id;
        var tags = ReleaseTags.Read(atlTrack);
        var label = await GetRecordLabelBulk(tags.Label);

        // If album, genre, artists or format changed, we need to persist the bulk cache first
        // because the new entities might only exist in the bulk cache, not in the database
        if (existingTrack.AlbumId != newAlbum.Id || genresChanged || existingTrack.GenreId != newGenre?.Id || artistsChanged || formatChanged)
        {
            await _context.SaveBulkChangesAsync();
        }

        // Update existing audio file through EF Core (scalar properties only)
        var audioFile = existingTrack.AudioFile!;
        var currentFileInfo = new FileInfo(atlTrack.Path);
        // When ATL can't tell, a file of the same size (re-read for a regroup, which resets UpdatedAt) keeps the codec
        // ffprobe found. One of another size may hold other audio: null, probed again on its next delivery or at startup.
        var sameSize = audioFile.FileSizeInBytes == currentFileInfo.Length;
        audioFile.Codec = AtlCodec.From(atlTrack) ?? (sameSize ? audioFile.Codec : null);
        audioFile.UpdatedAt = UntilSaved(audioFile, currentFileInfo.LastWriteTimeUtc);
        audioFile.FileSizeInBytes = currentFileInfo.Length;
        // By key only, as the album below: the format row may be the bulk cache's (saved above).
        if (formatChanged)
        {
            audioFile.AudioMetadataId = audioMetadata.Id;
            _logger.LogDebug("Track {TrackPath} format changed", atlTrack.Path);
        }

        // Update existing track scalar properties
        existingTrack.Title = TextSanitizer.SanitizeForUtf8(!string.IsNullOrEmpty(atlTrack.Title)
            ? atlTrack.Title
            : Path.GetFileName(atlTrack.Path))!;
        existingTrack.Comment = TextSanitizer.SanitizeForUtf8(atlTrack.Comment);
        existingTrack.DiscNumber = atlTrack.DiscNumber;
        existingTrack.TrackNumber = atlTrack.TrackNumber;
        existingTrack.DurationInSeconds = atlTrack.Duration;
        existingTrack.Isrc = ReleaseTags.Isrc(atlTrack);
        existingTrack.ArtistTag = TextSanitizer.SanitizeForUtf8(atlTrack.Artist);
        MusicalKeys.Apply(existingTrack, MusicalKeys.ReadTags(atlTrack));
        SetOwnRelease(existingTrack, newAlbum, atlTrack);
        existingTrack.GroupedBy = LooseFiles.IsLoose(atlTrack) ? _albumsWithoutName : null;
        SetOwnTags(existingTrack, tags, label);

        // Another album (its name, year, totals or album artist changed, or the grouping did): move the track.
        // Its old album is deleted once empty, and a favourite on it follows the tracks (see MoveFavorites).
        // By key only: attaching the bulk cache's album would attach its label too, which another album already
        // tracked can hold as a different instance ("RecordLabel cannot be tracked"). The new album is saved above.
        var moved = existingTrack.AlbumId != newAlbum.Id;
        if (moved)
        {
            var oldAlbumId = existingTrack.AlbumId;
            await InheritDate(existingTrack.Id, oldAlbumId, newAlbum);
            CountMove(oldAlbumId, newAlbum.Id);
            _context.AlbumMoves.Add(new AlbumMove { Id = Guid.NewGuid(), FromAlbumId = oldAlbumId, ToAlbumId = newAlbum.Id, TrackId = existingTrack.Id });

            existingTrack.AlbumId = newAlbum.Id;
            _context.ChangeTracker.DetectChanges();   // the stale Album reference follows the key now
            _logger.LogDebug("Track {TrackPath} moved to album {NewAlbum}", atlTrack.Path, newAlbum.Name);
        }

        // Update genre if changed
        if (existingTrack.GenreId != newGenre?.Id)
        {
            existingTrack.Genre = newGenre;
            existingTrack.GenreId = newGenre?.Id;
            _logger.LogDebug("Track {TrackPath} genre changed to {NewGenre}",
                atlTrack.Path, newGenre?.Name ?? "(none)");
        }

        if (genresChanged)
        {
            // Same as the credits below: replace the links by key, forgetting rows still tracked from this scan
            await _context.Set<TrackGenre>()
                .Where(l => l.TrackId == existingTrack.Id)
                .ExecuteDeleteAsync();
            foreach (var entry in _context.ChangeTracker.Entries<TrackGenre>()
                         .Where(e => e.Entity.TrackId == existingTrack.Id).ToList())
            {
                entry.State = EntityState.Detached;
            }
            _context.Set<TrackGenre>().AddRange(newGenres.Select((genre, i) => new TrackGenre
            {
                TrackId = existingTrack.Id,
                GenreId = genre.Id,
                AppearanceOrder = i,
            }));
        }

        // Update artist relationships if changed
        if (artistsChanged)
        {
            // Replace the track's credits with the new ones, in the order they appear.
            // The link rows are written by key, so no ArtistWithRole entity gets tracked.
            await _context.Set<TrackArtist>()
                .Where(l => l.TracksId == existingTrack.Id)
                .ExecuteDeleteAsync();
            // Rows added by an earlier update of this track in the same scan are still tracked: forget them
            foreach (var entry in _context.ChangeTracker.Entries<TrackArtist>()
                         .Where(e => e.Entity.TracksId == existingTrack.Id).ToList())
            {
                entry.State = EntityState.Detached;
            }
            _context.Set<TrackArtist>().AddRange(newArtists.DistinctBy(a => a.Id).Select((artist, i) => new TrackArtist
            {
                TracksId = existingTrack.Id,
                ArtistsId = artist.Id,
                AppearanceOrder = i,
            }));

            _logger.LogDebug("Track {TrackPath} artists changed", atlTrack.Path);
        }

        // Update SearchText for the track, from the album it is on now
        var album = moved ? newAlbum : existingTrack.Album ?? newAlbum;
        existingTrack.SearchText = BuildTrackSearchText(
            existingTrack.Title,
            newArtists,
            album.Name,
            album.ReleaseYear,
            GenreSearchText(newGenres),
            tags,
            existingTrack.Isrc);
        // The album's search text is written from all its tracks after the batch (RefreshAlbums)

        // Save updates immediately via EF Core (don't mix with bulk operations)
        await _context.SaveChangesAsync();

        // Note: We don't call DeleteEmptyArtistsAndAlbums() here because:
        // - If only one track changes, old entities might not be empty yet
        // - Cleanup happens once at the end in FinalizeIndexing after all tracks are processed

        _logger.LogDebug("Updated existing track: {TrackPath}", atlTrack.Path);
        return existingTrack;
    }


    /// <summary>The genres a genre tag lists, in order ("House; Disco" gives two). Empty when there's no tag.</summary>
    private async Task<List<Genre>> GetGenresBulk(string? genreTag)
    {
        var genres = new List<Genre>();
        foreach (var name in GenreNames.Split(genreTag))
        {
            genres.Add(await _context.Genres.GetOrAddBulk(
                keySelector: g => g.Name,
                createFunc: () => new Genre
                {
                    Id = Guid.NewGuid(),
                    Name = name,
                    CreatedAt = DateTime.UtcNow
                }));
        }
        return genres;
    }

    private static string? GenreSearchText(List<Genre> genres) =>
        genres.Count > 0 ? string.Join(' ', genres.Select(g => g.Name)) : null;

    private async Task<Artist> GetArtistBulk(string artistName)
    {
        if (string.IsNullOrEmpty(artistName)) artistName = "Unknown Artist";

        // Sanitize artist name for UTF-8 compatibility
        var sanitizedName = TextSanitizer.SanitizeForUtf8(artistName)!;

        return await _context.Artists.GetOrAddBulk(
            keySelector: a => a.Name,
            createFunc: () =>
            {
                _logger.LogDebug("Creating new artist: {Artist}", sanitizedName);
                var original = sanitizedName.ToLowerInvariant();
                var normalized = original.RemoveDiacritics();
                var old = _memory.ReturningArtist(sanitizedName);
                return new Artist
                {
                    Id = old?.Id ?? Guid.NewGuid(),
                    Name = sanitizedName,
                    SearchText = original == normalized ? original : $"{original} {normalized}",
                    CreatedAt = old?.CreatedAt ?? DateTime.UtcNow
                };
            });
    }

    private async Task<List<ArtistWithRole>> GetArtistWithRoleBulk(List<string> artists, ArtistRole role)
    {
        var artistsWithRoles = new List<ArtistWithRole>();
        foreach (var artistName in artists)
        {
            var artist = await GetArtistBulk(artistName.Trim());

            var artistWithRole = await _context.ArtistsWithRoles.GetOrAddBulk(
                keySelector: awr => new {awr.ArtistId, awr.Role},
                createFunc: () => new ArtistWithRole
                {
                    Id = Guid.NewGuid(),
                    Artist = artist,
                    ArtistId = artist.Id,
                    Role = role,
                    CreatedAt = DateTime.UtcNow
                });

            // Ensure Artist navigation property is always set (important for keyword string generation)
            // GetOrAddBulk might return an existing entity from DB without navigation properties loaded
            if (artistWithRole.Artist == null)
            {
                artistWithRole.Artist ??= artist;
            }

            artistsWithRoles.Add(artistWithRole);
        }

        return artistsWithRoles;
    }

    private async Task<List<ArtistWithRole>> ParseArtistsBulk(string artist, string title)
    {
        // In the order they appear: the artist tag, then artists featured in the title, then remixers
        var artistList = new List<ArtistWithRole>();
        _nameRules ??= await ArtistNameRules.Load(_context);
        foreach (var credit in ArtistCredits.Parse(artist, title, _nameRules))
        {
            artistList.AddRange(await GetArtistWithRoleBulk([credit.Name], credit.Role));
        }

        return artistList;
    }

    private async Task<RecordLabel?> GetRecordLabelBulk(string? name)
    {
        if (name == null) return null;

        return await _context.RecordLabels.GetOrAddBulk(
            keySelector: l => l.Name,
            createFunc: () => new RecordLabel
            {
                Id = Guid.NewGuid(),
                Name = name,
                CreatedAt = DateTime.UtcNow
            });
    }

    private async Task<Album> GetAlbumBulk(List<ArtistWithRole> artists, ATL.Track atlTrack)
    {
        if (_loosePlan?.UnknownAlbum.Contains(atlTrack.Path) == true)
            return await GetUnknownAlbumBulk(atlTrack);

        // The same album: name, year and totals as tagged, plus its album artist or folder (AlbumIdentity)
        var key = AlbumKeyOf(atlTrack);
        var ownAlbum = _ownAlbumFiles.Contains(atlTrack.Path);

        // A new album starts with its first track's values. They come from all its tracks after the batch
        // (AlbumReleaseInfo), so the file a scan reads first doesn't decide. An album without an album tag has none.
        var tags = !ownAlbum && !string.IsNullOrEmpty(atlTrack.Album)
            ? ReleaseTags.Read(atlTrack)
            : new ReleaseTags(null, null, null, atlTrack.Year is > 0 ? atlTrack.Year.Value.ToString("D4") : null);
        var label = await GetRecordLabelBulk(tags.Label);

        // Build SearchText for album
        var searchText = BuildAlbumSearchText(
            key.Name,
            artists,
            atlTrack.Year,
            atlTrack.Genre,
            tags);

        var old = await OldAlbumOf(key);
        var album = await _context.Albums.GetOrAddBulk(
            keySelector: a => new
            {
                a.Name,
                a.ReleaseYear,
                a.DiscTotal,
                a.TrackTotal,
                a.GroupKey
            },
            createFunc: () => NewAlbum(new Album
            {
                Id = old?.Id ?? Guid.NewGuid(),
                Name = key.Name,
                ReleaseYear = key.Year,
                DiscTotal = key.DiscTotal,
                TrackTotal = key.TrackTotal,
                ReleaseDate = tags.Date,
                CatalogNumber = tags.CatalogNumber,
                Upc = tags.Upc,
                Label = label,
                AlbumArtistTag = AlbumArtistTag(atlTrack),
                GroupKey = key.GroupKey,
                IsCompilation = AlbumIdentity.IsCompilation(atlTrack),
                SearchText = searchText,
                CreatedAt = old?.AddedAt ?? DateTime.UtcNow
            }, old));

        // Its credits are set from its tracks once they are saved: with each batch, then after the scan (AlbumCredits)
        _albumsInBatch.Add(album.Id);
        return album;
    }
    
    /// <summary>The key of the album this file goes to, by the plan for its folder's loose files.</summary>
    private AlbumRedirects.Key AlbumKeyOf(ATL.Track atlTrack)
    {
        if (_loosePlan?.UnknownAlbum.Contains(atlTrack.Path) == true)
            return new AlbumRedirects.Key(UnknownAlbum.Name, null, null, null, UnknownAlbum.GroupKey(UnknownArtistOf(atlTrack)));

        // A loose file with an album of its own (LooseFiles) is named by its title
        var ownAlbum = _ownAlbumFiles.Contains(atlTrack.Path);
        var name = ownAlbum ? LooseFiles.AlbumName(atlTrack)
            : !string.IsNullOrEmpty(atlTrack.Album) ? atlTrack.Album
            : Directory.GetParent(atlTrack.Path)?.Name;
        return new AlbumRedirects.Key(TextSanitizer.SanitizeForUtf8(name)!, atlTrack.Year, atlTrack.DiscTotal, atlTrack.TrackTotal,
            ownAlbum ? LooseFiles.GroupKey(atlTrack.Path) : AlbumIdentity.GroupKey(atlTrack));
    }

    /// <summary>Who the file's Unknown Album is by. The artist name rules are loaded.</summary>
    private string UnknownArtistOf(ATL.Track atlTrack) =>
        UnknownAlbum.Artist(atlTrack.AlbumArtist, atlTrack.Artist, _nameRules ?? ArtistNameRules.None);

    /// <summary>
    /// The label, catalog number, UPC and date of the track's own tags. The label by its id only: a new one is saved
    /// with the batch, and Tracks has no foreign key to it.
    /// </summary>
    private static void SetOwnTags(Track track, ReleaseTags tags, RecordLabel? label)
    {
        track.OwnLabelId = label?.Id;
        track.OwnCatalogNumber = tags.CatalogNumber;
        track.OwnUpc = tags.Upc;
        track.OwnReleaseDate = tags.Date;
    }

    /// <summary>The album the track's own tags make, kept on the track for AlbumJoins.</summary>
    private static void SetOwnRelease(Track track, Album ownAlbum, ATL.Track atlTrack)
    {
        track.OwnAlbumName = ownAlbum.Name;
        // An Unknown Album has no year and totals: the file's own stay with the track, for the way back
        var unknown = UnknownAlbum.Is(ownAlbum.GroupKey);
        track.OwnReleaseYear = unknown ? atlTrack.Year : ownAlbum.ReleaseYear;
        track.OwnDiscTotal = unknown ? atlTrack.DiscTotal : ownAlbum.DiscTotal;
        track.OwnTrackTotal = unknown ? atlTrack.TrackTotal : ownAlbum.TrackTotal;
        track.OwnGroupKey = ownAlbum.GroupKey;
        track.OwnAlbumArtistTag = AlbumArtistTag(atlTrack);
        track.OwnIsCompilation = AlbumIdentity.IsCompilation(atlTrack);
        track.OwnAlbumTagged = !string.IsNullOrWhiteSpace(atlTrack.Album);
    }

    /// <summary>
    /// The emptied album of this key, once: an album that a join or regroup emptied before gets its old id back (apps
    /// keep album ids), with its added date and its favourites.
    /// </summary>
    private async Task<AlbumRedirects.OldAlbum?> OldAlbumOf(AlbumRedirects.Key key)
    {
        _oldAlbums ??= await AlbumRedirects.OldAlbums(_context);
        return _oldAlbums.Remove(key, out var old) ? old : null;
    }

    /// <summary>
    /// A new album. In a first scan, it gets its files' dates (DateAlbum). One that got its old id and date back
    /// (<paramref name="old"/>) keeps them.
    /// </summary>
    private Album NewAlbum(Album album, AlbumRedirects.OldAlbum? old)
    {
        if (old != null) _albumsGivenBack[album.Id] = old;
        if (_firstScan && old?.AddedAt == null) _albumDates[album.Id] = null;
        _albumsMadeThisScan.Add(album.Id);
        return album;
    }

    /// <summary>The Unknown Album of a loose file's artist (<see cref="UnknownAlbum"/>).</summary>
    private async Task<Album> GetUnknownAlbumBulk(ATL.Track atlTrack)
    {
        _nameRules ??= await ArtistNameRules.Load(_context);
        var artist = UnknownArtistOf(atlTrack);
        var key = AlbumKeyOf(atlTrack);
        var old = await OldAlbumOf(key);
        var album = await _context.Albums.GetOrAddBulk(
            // The same key as every album's: one selector, one cache
            keySelector: a => new
            {
                a.Name,
                a.ReleaseYear,
                a.DiscTotal,
                a.TrackTotal,
                a.GroupKey
            },
            createFunc: () => NewAlbum(new Album
            {
                Id = old?.Id ?? Guid.NewGuid(),
                Name = key.Name,
                AlbumArtistTag = artist,
                GroupKey = key.GroupKey,
                SearchText = AlbumSearchText.Build(UnknownAlbum.Name, [artist], null, null, null, null, null),
                CreatedAt = old?.AddedAt ?? DateTime.UtcNow
            }, old));
        _albumsInBatch.Add(album.Id);
        return album;
    }

    // By track: when the album was added that it was on before its Unknown Album. Loaded once per scan.
    private Dictionary<Guid, DateTime>? _datesBeforeUnknown;

    // Albums made in this scan (see InheritDate)
    private readonly HashSet<Guid> _albumsMadeThisScan = new();

    /// <summary>
    /// A track moved to an album made in this scan, for example because its album tag changed: the album takes the added
    /// date of the album the track was on when that is older. Its music isn't new, so it doesn't go to Recently added. An album that got its own old date back keeps that. An Unknown Album takes
    /// the oldest date also when it was there before: its tracks can come from several music folders. A track that
    /// leaves an Unknown Album for a new album brings the date of the album it was on before that.
    /// Written with the first-scan dates (WriteAlbumDates).
    /// </summary>
    private async Task InheritDate(Guid trackId, Guid fromAlbumId, Album to)
    {
        if (!UnknownAlbum.Is(to.GroupKey)
            && (!_albumsMadeThisScan.Contains(to.Id) || _albumsGivenBack.GetValueOrDefault(to.Id)?.AddedAt != null))
            return;
        var from = await _context.Albums.AsNoTracking().Where(a => a.Id == fromAlbumId)
            .Select(a => new { a.CreatedAt, a.GroupKey }).FirstOrDefaultAsync();
        if (from == null)
            return;
        var date = from.CreatedAt;
        if (UnknownAlbum.Is(from.GroupKey) && !UnknownAlbum.Is(to.GroupKey))
        {
            _datesBeforeUnknown ??= await AlbumRedirects.DatesBeforeUnknown(_context);
            date = _datesBeforeUnknown.GetValueOrDefault(trackId, date);
        }
        if ((_albumDates.TryGetValue(to.Id, out var known) && known <= date))
            return;
        _albumDates[to.Id] = date;
        _albumDatesToWrite.Add(to.Id);
    }

    private void CountMove(Guid fromAlbumId, Guid toAlbumId)
    {
        if (!_albumMoves.TryGetValue(fromAlbumId, out var targets))
            _albumMoves[fromAlbumId] = targets = new();
        targets[toAlbumId] = targets.GetValueOrDefault(toAlbumId) + 1;
    }

    /// <summary>
    /// What a scan or a regroup that was killed or stopped left: its moves, and the albums that got their old id back.
    /// Each run starts with these, so its end gives the emptied albums their redirects and favourites.
    /// </summary>
    private async Task LoadUnfinishedMoves()
    {
        _albumMoves.Clear();
        // Back on the album they left (the choice was changed back meanwhile): not moved
        await _context.AlbumMoves.Where(m => _context.Tracks.Any(t => t.Id == m.TrackId && t.AlbumId == m.FromAlbumId))
            .ExecuteDeleteAsync();
        var moves = await _context.AlbumMoves.AsNoTracking()
            .Where(m => _context.Albums.Any(a => a.Id == m.ToAlbumId))
            .GroupBy(m => new { m.FromAlbumId, m.ToAlbumId })
            .Select(g => new { g.Key.FromAlbumId, g.Key.ToAlbumId, Count = g.Count() })
            .ToListAsync();
        foreach (var from in moves.GroupBy(m => m.FromAlbumId))
            _albumMoves[from.Key] = from.ToDictionary(m => m.ToAlbumId, m => m.Count);

        _oldAlbums = null;
        _datesBeforeUnknown = null;
        _albumsGivenBack.Clear();
        foreach (var old in await AlbumRedirects.GivenBack(_context))
            _albumsGivenBack[old.Id] = old;
    }

    private static Dictionary<string, object> AppearanceOrder(int order) =>
        new() { [nameof(TrackArtist.AppearanceOrder)] = order };

    /// <summary>The album artist tag as written, or null when the file has none.</summary>
    internal static string? AlbumArtistTag(ATL.Track atlTrack) =>
        string.IsNullOrWhiteSpace(atlTrack.AlbumArtist) ? null : TextSanitizer.SanitizeForUtf8(atlTrack.AlbumArtist);

    private static string BuildTrackSearchText(
        string title,
        IEnumerable<ArtistWithRole> artists,
        string albumName,
        int? releaseYear,
        string? genreName,
        ReleaseTags tags,
        string? isrc) =>
        TrackSearchText.Build(title, artists.Select(a => a.Artist.Name), albumName, releaseYear, genreName,
            tags.Label, tags.CatalogNumber, tags.Upc, isrc);

    private static string BuildAlbumSearchText(
        string albumName,
        IEnumerable<ArtistWithRole> artists,
        int? releaseYear,
        string? genreName,
        ReleaseTags tags) =>
        AlbumSearchText.Build(albumName, artists.Select(a => a.Artist.Name), releaseYear, genreName, tags.Label,
            tags.CatalogNumber, tags.Upc);

    /// <summary>Stores the files skipped in a folder with their write time, so the next scan leaves them unread.</summary>
    private async Task RememberSkipped(MusicLibrary library, List<string> skipped)
    {
        if (skipped.Count == 0)
            return;
        await _context.SkippedFiles
            .Where(f => f.LibraryId == library.Id && skipped.Contains(f.FilePath))
            .ExecuteDeleteAsync();
        await _context.SkippedFiles.AddRangeAsync(skipped.Select(path => new SkippedFile
        {
            Id = Guid.NewGuid(), LibraryId = library.Id, FilePath = path, ModifiedAt = File.GetLastWriteTimeUtc(path),
        }));
        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// Deletes the tracks whose files are gone. Only a complete list of the folder says that: when the scan is cancelled
    /// while it reads, this throws and nothing is deleted. Once it deletes, it finishes.
    /// </summary>
    private async Task<List<IndexEvent>> DeleteMissingTracks(MusicLibrary library, CancellationToken cancellationToken)
    {
        // Paths as they are spelled on disk. File.Exists ignores case on Windows and macOS, so a file renamed only in
        // case ("remix" -> "Remix") kept its old row, and the scan added a second track for the new spelling.
        // An unreachable library (a drive not mounted) has lost nothing: delete no tracks for it.
        var root = new DirectoryInfo(library.LibraryPath);
        if (!root.Exists)
        {
            return [];   // DirectoryScanner has logged it
        }
        // Nothing stored for this folder yet (its first scan, or one stopped before it saved anything): nothing can be
        // missing, so the folder isn't listed a second time. Asked of the database, never of LastScan. Skipped files
        // alone still get their check below.
        if (!await _context.AudioFiles.AnyAsync(f => f.LibraryId == library.Id, cancellationToken)
            && !await _context.SkippedFiles.AnyAsync(f => f.LibraryId == library.Id, cancellationToken))
        {
            return [];
        }
        // Spelled as DirectoryScanner spells them (FileInfo.FullName under the same DirectoryInfo): a library stored
        // as "C:/Music" or "/music//x" once matched none of its files, and every track was deleted. A folder that
        // can't be read throws (FolderFiles), and the scan stops before it deletes: skipped, its tracks would look
        // missing.
        HashSet<string> onDisk;
        try
        {
            onDisk = await SlowDisk.Read(() => FolderFiles.All(root.FullName, cancellationToken)
                .Select(f => f.FullName).ToHashSet(StringComparer.Ordinal), cancellationToken);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("Can't read library {Directory}. No tracks deleted. {Reason}", library.LibraryPath, e.Message);
            throw;
        }

        // A drive not mounted leaves its empty mount folder on Linux: not one audio file where there were tracks.
        // A user empties a library by removing its folder in Settings.
        if (!onDisk.Any(DirectoryScanner.IsAudioPath)
            && await _context.AudioFiles.AnyAsync(f => f.LibraryId == library.Id))
        {
            _logger.LogWarning("Library {Directory} has no audio files. No tracks deleted.",
                library.LibraryPath);
            return [];
        }

        var goneSkipped = (await _context.SkippedFiles.Where(f => f.LibraryId == library.Id)
                .Select(f => new { f.Id, f.FilePath }).ToListAsync())
            .Where(f => !onDisk.Contains(f.FilePath)).Select(f => f.Id).ToList();
        if (goneSkipped.Count > 0)
            await _context.SkippedFiles.Where(f => goneSkipped.Contains(f.Id)).ExecuteDeleteAsync();
        var indexedFiles = await _context.AudioFiles
            .Where(f => f.Library.Id == library.Id)
            .Select(f => new { f.Id, f.FilePath, f.UpdatedAt })
            .ToListAsync();

        // A path indexed twice (saturn had 10, from some earlier scan): the scan only ever reads one of them again,
        // so the other is a stale second copy of the track. Keep the newest; the rest go like missing files.
        var secondCopies = indexedFiles
            .GroupBy(f => f.FilePath, StringComparer.Ordinal)
            .SelectMany(g => g.OrderByDescending(f => f.UpdatedAt).Skip(1))
            .Select(f => f.Id)
            .ToHashSet();

        // Renamed only in case: the row takes the new spelling, so its track keeps its id, favourites, playlist
        // places and embedding. Not when the new spelling has a row of its own (an earlier scan's duplicate): then the
        // old row is missing like any other, and goes.
        var indexedPaths = indexedFiles.Select(f => f.FilePath).ToHashSet(StringComparer.Ordinal);
        var onDiskIgnoringCase = onDisk
            .GroupBy(p => p, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() == 1)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var renamed = new HashSet<Guid>();
        foreach (var file in indexedFiles.Where(f => !onDisk.Contains(f.FilePath)))
        {
            if (!onDiskIgnoringCase.TryGetValue(file.FilePath, out var spelled) || !indexedPaths.Add(spelled))
                continue;
            await _context.AudioFiles.Where(f => f.Id == file.Id)
                .ExecuteUpdateAsync(set => set.SetProperty(f => f.FilePath, spelled));
            renamed.Add(file.Id);
        }
        if (renamed.Count > 0)
            _logger.LogInformation("Updated the path of {Count} files renamed only in case", renamed.Count);

        var missingFiles = indexedFiles
            .Where(f => (!onDisk.Contains(f.FilePath) && !renamed.Contains(f.Id)) || secondCopies.Contains(f.Id))
            .ToList();
        // A whole drive can be missing: EF.Parameter sends the list as one parameter, as SQLite takes 32,766
        var missingFileIds =  missingFiles.Select(f => f.Id).ToList();

        if (!missingFiles.Any()) return [];

        // A loose file gone: the other loose files of its folder may now all have the same picture. They are read again
        // in this scan (IndexDirectoryGroups), and marked as not read in the database first, so a scan stopped before
        // that reads them on the next one.
        var looseFolders = (await _context.Tracks.AsNoTracking()
                .Where(t => EF.Parameter(missingFileIds).Contains(t.AudioFile.Id) && t.OwnAlbumTagged == false)
                .Select(t => t.AudioFile.FilePath)
                .ToListAsync())
            .Select(path => Path.GetDirectoryName(path)!)
            .ToHashSet(StringComparer.Ordinal);
        foreach (var folder in looseFolders)
        {
            var others = (await StoredLooseFiles(folder)).Select(f => f.Path).ToList();
            await _context.AudioFiles.Where(f => others.Contains(f.FilePath) && !EF.Parameter(missingFileIds).Contains(f.Id))
                .ReadAgain(CancellationToken.None);
        }
        _looseFoldersToRead.UnionWith(looseFolders);

        var trackIds = await _context.Tracks
            .Where(t => EF.Parameter(missingFileIds).Contains(t.AudioFile.Id))
            .Select(t => t.Id)
            .ToListAsync();
        // The drive of a folder in here may only be unplugged: remembered, the tracks come back with it. A second copy
        // of a path isn't: its track is still here under another id.
        var copies = await _context.Tracks.Where(t => EF.Parameter(secondCopies).Contains(t.AudioFile.Id)).Select(t => t.Id).ToListAsync();
        var withMusic = onDisk.Where(DirectoryScanner.IsAudioPath).Select(Path.GetDirectoryName).ToHashSet(StringComparer.Ordinal);
        await using (var transaction = _context.Database.CurrentTransaction == null ? await _context.Database.BeginTransactionAsync() : null)
        {
            await _context.PlaylistTracks.Where(p => EF.Parameter(copies).Contains(p.TrackId)).ExecuteDeleteAsync();
            await _context.Tracks.Where(t => EF.Parameter(copies).Contains(t.Id)).ExecuteDeleteAsync();
            await _memory.Remember(trackIds.Except(copies).ToList(), path => withMusic.Contains(Path.GetDirectoryName(path)));
            if (transaction != null) await transaction.CommitAsync();
        }
        if (trackIds.Count > 0)
        {
            _logger.LogInformation("Deleted {Tracks} missing tracks", trackIds.Count);
            await SetEmbeddingsAside(trackIds);
        }

        // One of them can be the last track of an album whose other tracks an unfinished regroup moved
        await FollowEmptiedAlbums();
        await DeleteEmptyArtistsAndAlbums();

        // Finally, delete the missing file entries
        await _context.AudioFiles
            .Where(f => EF.Parameter(missingFileIds).Contains(f.Id))
            .ExecuteDeleteAsync();
        
        return missingFiles.Select(m => new IndexEvent(IndexerOperation.Delete, m.FilePath, null)).ToList();
    }

    private async Task SetEmbeddingsAside(IReadOnlyCollection<Guid> trackIds)
    {
        try
        {
            await _embeddingService.SetAsideAsync(trackIds);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to set the embeddings of {Count} tracks aside", trackIds.Count);
        }
    }

    public async Task RemoveLibrary(MusicLibrary library)
    {
        var trackIds = await _context.Tracks.Where(t => t.AudioFile.LibraryId == library.Id).Select(t => t.Id).ToListAsync();
        await using (var transaction = _context.Database.CurrentTransaction == null ? await _context.Database.BeginTransactionAsync() : null)
        {
            await _memory.Remember(trackIds, _ => false);
            await _context.AudioFiles.Where(f => f.LibraryId == library.Id).ExecuteDeleteAsync();
            await _context.SkippedFiles.Where(f => f.LibraryId == library.Id).ExecuteDeleteAsync();
            await _context.MusicLibraries.Where(l => l.Id == library.Id).ExecuteDeleteAsync();
            // Albums that other folders have a part of may split now: the next scan sees to it
            await _context.MusicLibraries.ExecuteUpdateAsync(set => set.SetProperty(l => l.AlbumJoinsPending, true));
            if (transaction != null) await transaction.CommitAsync();
        }
        await SetEmbeddingsAside(trackIds);
        _context.ChangeTracker.Clear();
        await FollowEmptiedAlbums();
        await DeleteEmptyArtistsAndAlbums();
        if (await RefreshAlbums(null, CancellationToken.None))
            await DeleteEmptyArtistsAndAlbums();
        await _memory.RecallAlbumsAndArtists();
        await SharedLinkAlbums.Follow(_context);
        _logger.LogInformation("Removed the music folder {Directory} with {Tracks} tracks. Its files stay.", library.LibraryPath, trackIds.Count);
    }

    public async Task<bool> TakeInFoldersInside(MusicLibrary library, CancellationToken cancellationToken)
    {
        // Older versions let one folder be inside another without asking: those that were scanned stay two folders
        if (library.LastScan != default
            || await _context.AudioFiles.AnyAsync(f => f.LibraryId == library.Id, cancellationToken)
            || await _context.SkippedFiles.AnyAsync(f => f.LibraryId == library.Id, cancellationToken))
            return false;
        var root = LibraryPaths.Normalize(library.LibraryPath);
        var inside = (await _context.MusicLibraries.AsNoTracking().Where(l => l.LibraryPath != "").ToListAsync(cancellationToken))
            .Where(l => LibraryPaths.IsInside(LibraryPaths.Normalize(l.LibraryPath), root)).ToList();
        if (inside.Count == 0 || LibraryPaths.Overlap(inside.Select(l => LibraryPaths.Normalize(l.LibraryPath)).ToList()))
            return false;

        foreach (var folder in inside)
        {
            // An unplugged drive can leave its empty mount folder
            if (await _context.AudioFiles.AnyAsync(f => f.LibraryId == folder.Id, cancellationToken)
                && !await SlowDisk.Read(() => Directory.Exists(folder.LibraryPath)
                    && FolderFiles.All(folder.LibraryPath, cancellationToken).Any(f => DirectoryScanner.IsAudioPath(f.Name)), cancellationToken))
            {
                _logger.LogWarning("{Inside} has no audio files now. The scan of {Directory} waits for them.", folder.LibraryPath, library.LibraryPath);
                return true;
            }
        }

        var ids = inside.Select(l => l.Id).ToList();
        await using var transaction = _context.Database.CurrentTransaction == null
            ? await _context.Database.BeginTransactionAsync(CancellationToken.None) : null;
        // Work they had not finished, read again: it can be marked at any time. On the object, as this scan reads it there
        foreach (var folder in await _context.MusicLibraries.AsNoTracking().Where(l => ids.Contains(l.Id)).ToListAsync(CancellationToken.None))
        {
            library.AlbumJoinsPending |= folder.AlbumJoinsPending;
            library.LooseFilesPending |= folder.LooseFilesPending;
            library.AlbumNamesPending |= folder.AlbumNamesPending;
        }
        await _context.SaveChangesAsync(CancellationToken.None);
        await _context.AudioFiles.Where(f => ids.Contains(f.LibraryId)).ExecuteUpdateAsync(set => set.SetProperty(f => f.LibraryId, library.Id), CancellationToken.None);
        await _context.SkippedFiles.Where(f => ids.Contains(f.LibraryId)).ExecuteUpdateAsync(set => set.SetProperty(f => f.LibraryId, library.Id), CancellationToken.None);
        await _context.MusicLibraries.Where(l => ids.Contains(l.Id)).ExecuteDeleteAsync(CancellationToken.None);
        if (transaction != null) await transaction.CommitAsync(CancellationToken.None);
        _logger.LogInformation("{Directory} took in {Folders}", library.LibraryPath, string.Join(", ", inside.Select(l => l.LibraryPath)));
        return false;
    }

    private async Task DeleteEmptyArtistsAndAlbums()
    {
        // Albums first: deleting one removes its credits, so the roles only it used are deleted below
        var emptyAlbumsArtwork = await _context.Albums
            .Include(t => t.Artwork)
            .Where(a => !a.Tracks.Any() && a.Artwork != null)
            .Select(a => a.Artwork!)
            .ToListAsync();

        foreach (var artwork in emptyAlbumsArtwork)
        {
            await _artworkService.DeleteArtwork(artwork);
        }

        var deletedAlbums = await _context.Albums
            .Where(a => !a.Tracks.Any())
            .ExecuteDeleteAsync();

        if (deletedAlbums > 0)
        {
            _logger.LogInformation("Deleted {DeletedAlbums} albums with no tracks", deletedAlbums);
        }

        // Roles credited on no track and no album (an album artist can be credited on the album only)
        var deletedArtistRoles = await _context.ArtistsWithRoles
            .Where(a => !a.Tracks.Any() && !a.Albums.Any())
            .ExecuteDeleteAsync();

        if (deletedArtistRoles > 0)
        {
            _logger.LogInformation("Deleted {DeletedArtistRoles} artist roles with no tracks", deletedArtistRoles);
        }

        // Delete Artists with no roles (orphaned after relationship cleanup)
        var deletedArtists = await _context.Artists
            .Where(a => !_context.ArtistsWithRoles.Any(awr => awr.ArtistId == a.Id))
            .ExecuteDeleteAsync();

        if (deletedArtists > 0)
        {
            _logger.LogInformation("Deleted {DeletedArtists} orphaned artists", deletedArtists);
        }

        var deletedGenres = await UnusedGenres.Delete(_context);
        if (deletedGenres > 0)
        {
            _logger.LogInformation("Deleted {DeletedGenres} genres no track uses", deletedGenres);
        }
    }

    /// <summary>
    /// Redirects and favourites of the albums that unfinished moves left without tracks, and the credits of the albums
    /// they moved to. Before DeleteEmptyArtistsAndAlbums, which takes the emptied albums' ids and favourites along.
    /// Returns whether there are any.
    /// </summary>
    private async Task<bool> FollowEmptiedAlbums()
    {
        var moved = MovedAlbums();
        if (await MoveFavorites(ended: false) == 0)
            return false;
        await RefreshAlbums(moved, CancellationToken.None);
        return true;
    }

    /// <summary>
    /// A favourite on an album that regrouping left empty moves to the album most of its tracks went to, unless that
    /// one is a favourite already, or it went back to the album it came from (ReturnFavorites). Before the empty albums
    /// are deleted.
    /// </summary>
    /// <remarks>
    /// Each emptied album also leaves a redirect (<see cref="AlbumRedirects"/>). All of it is saved or none, and it
    /// saves the context.
    /// </remarks>
    /// <param name="ended">The run is done with every album. Else the moves from albums that still have tracks stay,
    /// for the rest of this run or the next one.</param>
    /// <returns>How many albums were emptied.</returns>
    private async Task<int> MoveFavorites(bool ended)
    {
        // A test's own transaction does the same
        await using var transaction = _context.Database.CurrentTransaction == null
            ? await _context.Database.BeginTransactionAsync()
            : null;
        await ReturnFavorites();
        await FollowOwnTracks();
        var movedTracks = (await _context.AlbumMoves.Where(m => m.TrackId != Guid.Empty)
                .Select(m => new { m.FromAlbumId, m.TrackId }).Distinct().ToListAsync())
            .ToLookup(m => m.FromAlbumId, m => m.TrackId);
        var emptied = new List<Guid>();
        foreach (var (oldAlbumId, targets) in _albumMoves)
        {
            if (await _context.Tracks.AnyAsync(t => t.AlbumId == oldAlbumId))
                continue;
            emptied.Add(oldAlbumId);
            // One that still has tracks: the moved files can be gone too
            var targetIds = targets.Keys.ToList();
            var inUse = await _context.Tracks.Where(t => targetIds.Contains(t.AlbumId)).Select(t => t.AlbumId).Distinct().ToListAsync();
            var target = targets.OrderByDescending(t => inUse.Contains(t.Key)).ThenByDescending(t => t.Value).First().Key;
            // Apps keep album ids (downloads): the old id opens the album most of its tracks went to
            await AlbumRedirects.Add(_context, oldAlbumId, target, movedTracks[oldAlbumId].ToList());
            // Every user's (the scan has no signed-in user), except users who have the target already: theirs stands for
            // both albums from now on
            await _context.FavoriteAlbums.IgnoreQueryFilters()
                .Where(f => f.AlbumId == target && f.WentBack
                            && _context.FavoriteAlbums.IgnoreQueryFilters().Any(o => o.AlbumId == oldAlbumId && !o.WentBack && o.UserId == f.UserId))
                .ExecuteUpdateAsync(set => set.SetProperty(f => f.WentBack, false));
            var moved = await _context.FavoriteAlbums.IgnoreQueryFilters()
                .Where(f => f.AlbumId == oldAlbumId && !f.WentBack
                            && !_context.FavoriteAlbums.IgnoreQueryFilters().Any(o => o.AlbumId == target && o.UserId == f.UserId))
                .ExecuteUpdateAsync(set => set.SetProperty(f => f.AlbumId, target));
            if (moved > 0)
                _logger.LogInformation("Moved the favourite on album {Old} to {New}", oldAlbumId, target);
        }
        await _context.AlbumMoves.Where(m => ended || emptied.Contains(m.FromAlbumId)).ExecuteDeleteAsync();
        if (transaction != null) await transaction.CommitAsync();

        foreach (var album in emptied)
            _albumMoves.Remove(album);
        if (ended)
        {
            _albumMoves.Clear();
            _albumsGivenBack.Clear();
        }
        return emptied.Count;
    }

    /// <summary>
    /// An album that got its old id back is a favourite again for each user who had it as one then, and still has the
    /// album that favourite went to. That album keeps its favourite while it has tracks. Once: a favourite the user
    /// removes after that stays removed, also while the redirect stays for an unfinished change.
    /// </summary>
    private async Task ReturnFavorites()
    {
        foreach (var (albumId, old) in _albumsGivenBack.ToList())
        {
            // No tracks: an album of this key existed, or a stop came before they moved
            if (old.FavoritedBy.Count == 0 || !await _context.Tracks.AnyAsync(t => t.AlbumId == albumId))
                continue;
            if (await AlbumRedirects.Resolve(_context, old.ToAlbumId) is { } from && from != albumId)
                await ReturnFavorites(from, albumId, old.FavoritedBy);
            await _context.AlbumRedirects.Where(r => r.FromAlbumId == albumId)
                .ExecuteUpdateAsync(set => set.SetProperty(r => r.FavoritedBy, (List<Guid>?)null));
            _albumsGivenBack[albumId] = old with { FavoritedBy = [] };
        }
    }

    /// <summary>
    /// Old ids whose tracks all left the album they open (<see cref="AlbumRedirects.FollowTracks"/>) open the album
    /// most of them are on now. When they came out of an Unknown Album, the old album's favourites go there too.
    /// </summary>
    private async Task FollowOwnTracks()
    {
        foreach (var home in await AlbumRedirects.FollowTracks(_context))
            await ReturnFavorites(home.FromAlbumId, home.ToAlbumId, home.FavoritedBy);
    }

    /// <summary>The favourite of each of these users who still has album <paramref name="from"/> as one.</summary>
    private async Task ReturnFavorites(Guid from, Guid to, IReadOnlyList<Guid> users)
    {
        if (users.Count == 0)
            return;
        var favorites = await _context.FavoriteAlbums.IgnoreQueryFilters().AsNoTracking()
            .Where(f => f.AlbumId == from && users.Contains(f.UserId))
            .Select(f => new
            {
                f.Id, f.UserId, f.CreatedAt,
                Has = _context.FavoriteAlbums.IgnoreQueryFilters().Any(o => o.AlbumId == to && o.UserId == f.UserId),
            })
            .ToListAsync();
        _context.FavoriteAlbums.AddRange(favorites.Where(f => !f.Has).Select(f => new FavoriteAlbum
        {
            Id = Guid.NewGuid(), AlbumId = to, UserId = f.UserId, CreatedAt = f.CreatedAt, UpdatedAt = DateTime.UtcNow,
        }));
        await _context.SaveChangesAsync();
        var wentBack = favorites.Select(f => f.Id).ToList();
        await _context.FavoriteAlbums.IgnoreQueryFilters().Where(f => wentBack.Contains(f.Id))
            .ExecuteUpdateAsync(set => set.SetProperty(f => f.WentBack, true));
    }

    private async Task<MusicLibrary> GetLibrary(MusicLibrary library)
    {
        var existingLibrary = await _context.MusicLibraries.FindAsync(library.Id);
        return existingLibrary ?? library;
    }

    /// <summary>
    /// Whether the file holds audio. ATL finds no duration or bitrate in an empty, random or non-audio file with an
    /// audio extension, but also in some real files (long DJ mixes, some AIFFs and MP3s): those are asked of ffprobe,
    /// and only a file it finds no audio stream with a sample rate in is skipped. Without ffprobe, every file is kept.
    /// </summary>
    private static async Task<bool> HasAudio(ATL.Track track, CancellationToken cancellationToken)
    {
        if (track.DurationMs > 0 && track.Bitrate > 0)
            return true;
        if (!Coral.Encoders.CommonEncoderMethods.CheckEncoderExists("ffprobe"))
            return true;

        // ffprobe guesses a stream even in random bytes (probe score 1), but without a sample rate. A duration isn't
        // required: a FLAC written as a stream (a recorder's) has none in its header
        var probe = await Ffprobe.GetAudioMetadata(track.Path, cancellationToken: cancellationToken);
        if (probe == null)
            return false;
        static bool Positive(string? value) =>
            double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture,
                out var number) && number > 0;
        return probe.Streams.Any(stream => stream.CodecType == "audio" && Positive(stream.SampleRate));
    }

    private record DirectoryRead(List<ATL.Track> Tracks, List<string> Skipped);

    private async Task<DirectoryRead> ReadTracksInDirectory(List<FileInfo> tracksInDirectory, CancellationToken cancellationToken)
    {
        var maxRetries = 10;
        var analyzedTracks = new List<ATL.Track>();
        var skipped = new List<string>();

        foreach (var file in tracksInDirectory)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var retries = 0;
            while (retries < maxRetries)
            {
                try
                {
                    var track = ReadFile(file.FullName);
                    track.TrackNumber = ReleaseTags.TrackNumber(track.TrackNumber);
                    if (await HasAudio(track, cancellationToken))
                    {
                        analyzedTracks.Add(track);
                    }
                    else
                    {
                        _logger.LogWarning("Skipped {File}: no audio could be read from it", file.FullName);
                        skipped.Add(file.FullName);
                    }
                    break;
                }
                catch (InvalidDataException ex)
                {
                    _logger.LogWarning("Skipped a file: {Error}", ex.Message);
                    skipped.Add(file.FullName);
                    break;
                }
                catch (IOException ex)
                {
                    retries++;
                    _logger.LogWarning("Failed to read track {File} (attempt {Retry}/{Max}): {Error}",
                        file.FullName, retries, maxRetries, ex.Message);

                    if (retries >= maxRetries)
                    {
                        _logger.LogError("Failed to read track {File} after {Max} attempts", file.FullName, maxRetries);
                        skipped.Add(file.FullName);
                    }
                    else
                    {
                        await Task.Delay(100 * retries, cancellationToken); // Exponential backoff
                    }
                }
            }
        }

        return new DirectoryRead(analyzedTracks, skipped);
    }
    
    public async IAsyncEnumerable<IndexEvent> IndexDirectoryGroups(
        IAsyncEnumerable<DirectoryGroup> directoryGroups,
        MusicLibrary library,
        [System.Runtime.CompilerServices.EnumeratorCancellation]
        CancellationToken cancellationToken)
    {
        library = await GetLibrary(library);
        _nameRules = await ArtistNameRules.Load(_context, cancellationToken);
        // LastScan is set only when a scan finishes, so a first scan stopped and run again is still a first scan
        _firstScan = library.LastScan == default;
        _fileDates.Clear();
        _albumDates.Clear();
        _albumDatesToWrite.Clear();
        _albumsMadeThisScan.Clear();
        _readTagged.Clear();
        _looseFoldersToRead.Clear();
        var albumNames = await AlbumNamesOf(library, cancellationToken);
        _albumsWithoutName = albumNames.Choice;

        // Before anything deletes the albums they emptied
        await LoadUnfinishedMoves();
        await RefreshSearchOfMovedTracks();
        if (await FollowEmptiedAlbums())
            await DeleteEmptyArtistsAndAlbums();

        var events = await DeleteMissingTracks(library, cancellationToken);
        // What an earlier scan made and could not finish, then what this one may find again
        await _memory.Recall();
        await _memory.Load(library.LibraryPath);
        // After Recall: tags it gave back count too, when a file is read again
        _overrides = await TagOverrideStore.ByPath(_context, library.Id, cancellationToken);
        if (events.Count > 0)
            await TracksChanged(library);
        foreach (var deleteEvent in events)
        {
            yield return deleteEvent;
        }

        // A regroup of loose files that was stopped, or whose drive was gone: finished before the scan's own files
        if (albumNames.Pending)
        {
            await foreach (var indexEvent in RegroupLooseFiles(library, null, cancellationToken))
                yield return indexEvent;
        }

        await using var cutShort = new CutShort(this, cancellationToken);

        // Loose files whose albums may change: once after the update that made LooseFiles (the library's loose files
        // in albums with a cover), and in folders where a loose file was deleted
        _looseFilesCorrected = false;
        var correcting = library.LooseFilesPending;
        if (correcting)
            _looseFoldersToRead.UnionWith(await FoldersWithLooseCovers(library));
        if (_looseFoldersToRead.Count > 0)
        {
            var folders = _looseFoldersToRead.Order(StringComparer.Ordinal).ToList();
            _looseFoldersToRead.Clear();
            _looseFilesReadAgain = 0;
            foreach (var folder in folders)
            {
                var loose = (await StoredLooseFiles(folder)).Where(f => File.Exists(f.Path)).Select(f => new FileInfo(f.Path)).ToList();
                if (loose.Count == 0)
                    continue;
                foreach (var indexEvent in await IndexDirectory(loose, library, cancellationToken, onlyLoose: true))
                    yield return indexEvent;
            }
            if (_looseFilesReadAgain > 0)
                _logger.LogInformation("Read {Count} loose files again", _looseFilesReadAgain);
        }
        _looseFilesCorrected = correcting;
        var directoryCount = 0;
        await foreach (var directoryGroup in directoryGroups.WithCancellation(cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var filesInDirectory = directoryGroup.Files;
            if (!filesInDirectory.Any())
            {
                _logger.LogWarning("Skipping empty directory {Directory}", directoryGroup.DirectoryPath);
                continue;
            }

            // Index the directory (stores in bulk context, doesn't save yet)
            foreach (var indexEvent in await IndexDirectory(filesInDirectory, library, cancellationToken))
            {
                yield return indexEvent;
            }

            _logger.LogDebug("Completed indexing of {Path}", directoryGroup.DirectoryPath);
            directoryCount++;

            // Save incrementally to make tracks available for playback sooner
            if (directoryCount % DirectoriesPerBatch == 0)
            {
                await ProcessPendingArtworksAsync(cancellationToken);
                // From here on a stop waits for the batch, which is saved in several transactions. After a crash in
                // between, the next scan reads its files again (UntilSaved).
                var stats = await _context.SaveBulkChangesAsync(
                    new BulkInsertOptions { Logger = _logger },
                    retainCache: true,
                    CancellationToken.None);

                _logger.LogInformation(
                    "Incremental save: {Entities} entities, {Relationships} relationships ({Directories} directories processed)",
                    stats.TotalEntitiesInserted,
                    stats.TotalRelationshipsInserted,
                    directoryCount);

                await MarkFilesRead();
                await WriteAlbumDates();
                await _memory.Recall();

                // A first scan can run for hours: its albums show their artists meanwhile. FinalizeIndexing does this
                // again for every album, when all of their tracks are in.
                await RefreshAlbums(_albumsInBatch, CancellationToken.None);
                _albumsInBatch.Clear();

                yield return new IndexEvent(IndexerOperation.BatchSaved, string.Empty, null);
            }
        }
    }

    /// <summary>
    /// At the end of a scan that was cancelled. Changed tracks are saved one by one, so a favourite follows the ones that
    /// moved to another album, and the id of the album they left empty opens the new one. New
    /// tracks of the unfinished batch aren't saved, so their copied artwork goes.
    /// </summary>
    private sealed class CutShort(IndexerService indexer, CancellationToken cancellationToken) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            if (!cancellationToken.IsCancellationRequested) return;
            indexer._context.ChangeTracker.Clear();   // a track changed halfway isn't saved
            await indexer.MoveFavorites(ended: false);
            indexer._artworkService.DiscardCopies(indexer._albumsForArtworkProcessing.Values);
            indexer._albumsForArtworkProcessing.Clear();
        }
    }

    /// <summary>
    /// Sets the track order, credits and type of these albums (null: of every album) from their saved tracks.
    /// Returns whether credits changed, which can leave artists with nothing.
    /// </summary>
    private async Task<bool> RefreshAlbums(IReadOnlyCollection<Guid>? albumIds, CancellationToken cancellationToken)
    {
        // Track order first: the credits follow it, and the types follow the credits
        var reordered = await AlbumTrackOrder.Refresh(_context, cancellationToken, albumIds);
        if (reordered > 0)
            _logger.LogInformation("Updated the album position of {Count} tracks", reordered);

        var credited = await AlbumCredits.Refresh(_context, cancellationToken, albumIds);
        if (credited > 0)
            _logger.LogInformation("Updated the artists of {Count} albums", credited);

        var retyped = await AlbumTypes.Refresh(_context, cancellationToken, albumIds);
        if (retyped > 0)
            _logger.LogInformation("Updated the type of {Count} albums", retyped);

        var described = await AlbumReleaseInfo.Refresh(_context, cancellationToken, albumIds);
        if (described.Count > 0)
            _logger.LogInformation("Updated the label, catalogue number, UPC or date of {Count} albums", described.Count);
        // Their credits and values are in: what search finds them by follows
        await AlbumSearchText.Refresh(_context, albumIds, cancellationToken);
        if (albumIds == null)
            await UnusedLabels.Delete(_context, cancellationToken);
        return credited > 0;
    }

    /// <summary>
    /// Processes pending artworks and adds them to the bulk context.
    /// Clears the artwork processing queue after completion.
    /// </summary>
    private async Task ProcessPendingArtworksAsync(CancellationToken cancellationToken)
    {
        await RemoveLooseArtwork();
        if (_albumsForArtworkProcessing.Count == 0)
            return;

        _logger.LogDebug("Processing artworks for {AlbumCount} albums", _albumsForArtworkProcessing.Count);
        var artworkEntities = await _artworkService.ProcessArtworksParallel(_albumsForArtworkProcessing, cancellationToken);
        _albumsForArtworkProcessing.Clear();

        // A rescan's new pick replaces the album's old artwork (its files in the data directory go with it)
        var albumIds = artworkEntities.Select(a => a.AlbumId).ToList();
        var replaced = await _context.Artworks.Where(a => albumIds.Contains(a.AlbumId)).ToListAsync();
        foreach (var old in replaced)
        {
            await _artworkService.DeleteArtwork(old);
        }

        foreach (var artwork in artworkEntities)
        {
            await _context.Artworks.GetOrAddBulk(
                a => new { a.AlbumId },
                () => artwork);
        }
    }

    public async Task<AlbumJoinResult> JoinAlbums(MusicLibrary library, CancellationToken cancellationToken = default)
    {
        var joins = await AlbumJoins.Apply(_context, library, _logger, cancellationToken);
        await DeleteEmptyArtistsAndAlbums();

        // Album credits and types depend on all of an album's tracks, which can come from several folders
        if (await RefreshAlbums(null, cancellationToken))
            await DeleteEmptyArtistsAndAlbums();
        // Joined and split albums: found by all of their artists now. Every joined album of the library, so a run
        // stopped after Apply's transaction gets its search text on the next run.
        var joined = await AlbumJoins.JoinedAlbumsOf(_context, library, CancellationToken.None);
        await AlbumSearchText.Refresh(_context, joins.ChangedAlbums.Concat(joined).ToHashSet(), CancellationToken.None);
        await CoverRows.Follow(_context, _artworkService, library.Id);
        _tracksChanged = false;
        await _context.MusicLibraries.Where(l => l.Id == library.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(l => l.AlbumJoinsPending, false), CancellationToken.None);
        return joins;
    }

    /// <summary>
    /// Whether the album's cover is the picture of a loose file of this folder that has an album of its own now.
    /// </summary>
    private async Task<bool> CoverIsAPictureThatLeft(Guid albumId)
    {
        if (_ownAlbumTracks.Count == 0)
            return false;
        var paths = await _context.Artworks.AsNoTracking().Where(a => a.AlbumId == albumId).Select(a => a.Paths).FirstOrDefaultAsync();
        var cover = paths?.FirstOrDefault(p => p.Size == ArtworkSize.Original)?.Path;
        if (cover == null || !File.Exists(cover))
            return false;
        return _ownAlbumTracks.Any(t => AlbumArtworkSource.Picture(t)?.PictureData is { } picture
                                        && ArtworkImage.SamePicture(cover, picture));
    }

    /// <summary>
    /// Removes the picture of the albums of loose files that show none. It goes when it is the picture of a file that
    /// left for an album of its own (CoverIsAPictureThatLeft), or when every track of the album is stored as loose.
    /// Never from a joined album: that is a real album. And never from an album of several folders (folders of one name,
    /// by one album artist) when one of them was not looked at now, or has a picture for it: that can be its cover.
    /// </summary>
    private async Task RemoveLooseArtwork()
    {
        if (_albumsWithoutArtwork.Count == 0)
            return;
        var withoutPicture = _albumsWithoutArtwork.ToDictionary();
        var ids = withoutPicture.Keys.ToList();
        var left = _albumsWithAPictureThatLeft.ToList();
        _albumsWithoutArtwork.Clear();
        _albumsWithAPictureThatLeft.Clear();
        var artworks = await _context.Artworks
            .Where(a => ids.Contains(a.AlbumId)
                        && !(a.Album.GroupKey != null && a.Album.GroupKey.StartsWith(AlbumIdentity.JoinPrefix))
                        && (left.Contains(a.AlbumId) || a.Album.Tracks.All(t => t.OwnAlbumTagged == false)))
            .ToListAsync();
        var folders = (await _context.Tracks.AsNoTracking().Where(t => ids.Contains(t.AlbumId))
                .Select(t => new { t.AlbumId, t.AudioFile.FilePath }).ToListAsync())
            .ToLookup(t => t.AlbumId, t => Path.GetDirectoryName(t.FilePath)!);
        artworks.RemoveAll(a => !left.Contains(a.AlbumId) && !withoutPicture[a.AlbumId].IsSupersetOf(folders[a.AlbumId]));
        foreach (var artwork in artworks)
        {
            await _artworkService.DeleteArtwork(artwork);
        }
        if (artworks.Count > 0)
            _logger.LogInformation("Removed the cover of {Count} albums of loose files", artworks.Count);
    }

    /// <summary>
    /// Finalizes indexing by saving all pending bulk operations and processing artworks.
    /// Must be called after IndexDirectoryGroups completes. Cancelled, it throws and leaves LastScan as it was: that
    /// scan isn't finished, and the next one does what is left.
    /// </summary>
    public async Task FinalizeIndexing(MusicLibrary library, CancellationToken cancellationToken)
    {
        await using var cutShort = new CutShort(this, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        // Process any remaining artworks from the final batch
        await ProcessPendingArtworksAsync(cancellationToken);
        _albumsPickedThisScan.Clear();

        // Save all remaining bulk operations
        var stats = await _context.SaveBulkChangesAsync(
            new BulkInsertOptions { Logger = _logger },
            retainCache: false,
            CancellationToken.None);

        _logger.LogInformation(
            "Bulk saved {Entities} entities and {Relationships} relationships in {Time:F2}s ({Rate:N0} entities/sec)",
            stats.TotalEntitiesInserted,
            stats.TotalRelationshipsInserted,
            stats.TotalTime.TotalSeconds,
            stats.TotalEntitiesInserted / stats.TotalTime.TotalSeconds);

        await MarkFilesRead();
        // Before the albums are tidied and refreshed below: a step there that joins albums can keep the oldest date
        await WriteAlbumDates();
        _fileDates.Clear();
        _albumDates.Clear();

        // Clear change tracker before cleanup to ensure fresh queries
        _context.ChangeTracker.Clear();
        await _memory.Recall();

        // Favourites follow regrouped tracks, then the pieces of one release join (and a join that no longer holds
        // splits). Then orphaned albums and artists go (album/genre changes during rescans).
        // While a folder waits for a file that can't be opened, the moves so far stay: its album can be emptied later, and
        // follows most of its tracks then
        var ended = !await _context.MusicLibraries.AnyAsync(l => l.AlbumNamesPending, CancellationToken.None);
        await MoveFavorites(ended);
        cancellationToken.ThrowIfCancellationRequested();
        var joinsPending = _tracksChanged
                           || await _context.MusicLibraries.AnyAsync(l => l.Id == library.Id && l.AlbumJoinsPending, cancellationToken);
        _albumsInBatch.Clear();
        if (joinsPending)
        {
            await JoinAlbums(library, cancellationToken);
        }
        else
        {
            await DeleteEmptyArtistsAndAlbums();
            // Album credits and types depend on all of an album's tracks, which can come from several folders
            if (await RefreshAlbums(null, cancellationToken))
                await DeleteEmptyArtistsAndAlbums();
        }

        await _memory.RecallAlbumsAndArtists();
        await SharedLinkAlbums.Follow(_context);
        if (ended)
            await AlbumRedirects.DeleteGivenBack(_context);
        _oldAlbums = null;
        if (_looseFilesCorrected)
        {
            _looseFilesCorrected = false;
            await _context.MusicLibraries.Where(l => l.Id == library.Id)
                .ExecuteUpdateAsync(set => set.SetProperty(l => l.LooseFilesPending, false), CancellationToken.None);
        }

        // Covers the update couldn't check while their files were missing (see CoverRepair)
        await new CoverRepair(_context, _artworkService, _logger).CheckPending(cancellationToken);

        _logger.LogInformation("Finalized indexing for {Directory}", library.LibraryPath);

        // The change tracker was cleared above, so `library` is no longer tracked: write the column directly
        library.LastScan = DateTime.UtcNow;
        await _context.MusicLibraries
            .Where(l => l.Id == library.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(l => l.LastScan, library.LastScan), cancellationToken);
    }
}