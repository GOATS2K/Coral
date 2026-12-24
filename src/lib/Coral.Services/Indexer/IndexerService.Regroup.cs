using System.Runtime.CompilerServices;
using Coral.BulkExtensions;
using Coral.Database.Models;
using Coral.Services.Helpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Coral.Services.Indexer;

/// <summary>Regrouping a library's loose files after its choice for albums without a name changed.</summary>
public partial class IndexerService
{
    /// <param name="Pending">The loose files don't all follow the choice yet.</param>
    private record AlbumNames(AlbumsWithoutName Choice, bool Pending);

    /// <param name="Tagged">Track.OwnAlbumTagged. Null: stored before that was kept, so it may have an album name.</param>
    private record StoredLooseFile(string Path, bool? Tagged);

    private record RegroupedFolder(IReadOnlyList<IndexEvent> Events, bool FilesMissing);

    private bool _regrouping;

    /// <summary>From the database, never from an entity: an admin can change it while a scan waits.</summary>
    private async Task<AlbumNames> AlbumNamesOf(MusicLibrary library, CancellationToken cancellationToken) =>
        await _context.MusicLibraries.AsNoTracking().Where(l => l.Id == library.Id)
            .Select(l => new AlbumNames(l.AlbumsWithoutName, l.AlbumNamesPending))
            .SingleOrDefaultAsync(cancellationToken)
        ?? new AlbumNames(library.AlbumsWithoutName, false);

    public async IAsyncEnumerable<IndexEvent> RegroupLooseFiles(MusicLibrary library, Func<int, Task>? counted = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var choice = (await AlbumNamesOf(library, cancellationToken)).Choice;
        var rules = await ArtistNameRules.Load(_context, cancellationToken);
        var files = await LooseFilesOf(library, cancellationToken);
        if (counted != null)
            await counted(files.Count);

        var allDone = true;
        var read = 0;
        if (files.Count > 0)
        {
            _logger.LogInformation("Grouping the tracks without an album name in {Folder}: {Choice}", library.LibraryPath,
                choice == AlbumsWithoutName.UnknownAlbum ? UnknownAlbum.Name : "the folder's name");
            var started = System.Diagnostics.Stopwatch.StartNew();
            await using (new Regrouping(this, choice, rules))
            {
                foreach (var folder in files.GroupBy(f => Path.GetDirectoryName(f.Path)!).OrderBy(g => g.Key, StringComparer.Ordinal))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var regrouped = await RegroupFolder(folder.ToList(), library, cancellationToken);
                    allDone &= !regrouped.FilesMissing;
                    read += regrouped.Events.Count;
                    foreach (var indexEvent in regrouped.Events)
                        yield return indexEvent;
                }
            }
            _logger.LogInformation("Grouped {Count} tracks without an album name in {Seconds:F1} s", read, started.Elapsed.TotalSeconds);
        }

        // A file that isn't there is deleted, or its drive is gone: the next scan tells, and does the rest
        if (!allDone)
        {
            _logger.LogWarning("Some files of {Folder} are missing. The next scan groups them.", library.LibraryPath);
            yield break;
        }
        // Changed meanwhile: the job of that change clears it
        if (rules.SameAs(await ArtistNameRules.Load(_context, CancellationToken.None)))
        {
            await _context.MusicLibraries.Where(l => l.Id == library.Id && l.AlbumsWithoutName == choice)
                .ExecuteUpdateAsync(set => set.SetProperty(l => l.AlbumNamesPending, false), CancellationToken.None);
        }
    }

    private async Task<List<StoredLooseFile>> LooseFilesOf(MusicLibrary library, CancellationToken cancellationToken) =>
        (await _context.Tracks.AsNoTracking()
            .Where(t => t.AudioFile.LibraryId == library.Id && t.OwnAlbumTagged != true)
            .Select(t => new { t.AudioFile.FilePath, t.OwnAlbumTagged, t.OwnAlbumName, t.Album.Name })
            .ToListAsync(cancellationToken))
        .Where(t => MaybeLoose(t.OwnAlbumTagged, t.FilePath, t.OwnAlbumName ?? t.Name))
        .Select(t => new StoredLooseFile(t.FilePath, t.OwnAlbumTagged))
        .DistinctBy(f => f.Path, StringComparer.Ordinal)
        .ToList();

    /// <summary>
    /// The start and the end of a regroup. The end always runs, also when it is stopped: the moves so far get their
    /// redirects, favourites, covers and credits.
    /// </summary>
    private sealed class Regrouping : IAsyncDisposable
    {
        private readonly IndexerService _indexer;
        private readonly bool _firstScan;

        public Regrouping(IndexerService indexer, AlbumsWithoutName choice, ArtistNameRules rules)
        {
            _indexer = indexer;
            _firstScan = indexer._firstScan;
            indexer._regrouping = true;
            indexer._firstScan = false;   // the files' own dates count only for a first scan
            indexer._albumsWithoutName = choice;
            indexer._nameRules = rules;
        }

        public async ValueTask DisposeAsync()
        {
            await _indexer.FinishRegroup();
            _indexer._regrouping = false;
            _indexer._firstScan = _firstScan;
        }
    }

    /// <summary>
    /// Reads one folder's loose files and moves their tracks. Only the reading stops when cancelled: a folder is moved
    /// whole or not at all. The tracks keep everything but their album: a file changed since the last scan is still
    /// found by the next one.
    /// </summary>
    private async Task<RegroupedFolder> RegroupFolder(List<StoredLooseFile> files, MusicLibrary library, CancellationToken cancellationToken)
    {
        var there = await SlowDisk.Read(() => files.Where(f => File.Exists(f.Path)).ToList(), cancellationToken);
        var tracks = await ReadAgain(there, cancellationToken);
        var missing = there.Count < files.Count
                      || await SlowDisk.Read(() => there.Any(f => !File.Exists(f.Path)), cancellationToken);
        // The drive went away: the files read before that say nothing about the folder
        if (missing && !await SlowDisk.Read(() => Directory.Exists(library.LibraryPath), cancellationToken))
            return new RegroupedFolder([], FilesMissing: true);
        var events = tracks.Select(t => new IndexEvent(IndexerOperation.Update, t.Path, null)).ToList();

        var loose = tracks.Where(LooseFiles.IsLoose).ToList();
        _readTagged.UnionWith(tracks.Where(t => !LooseFiles.IsLoose(t)).Select(t => t.Path));
        if (loose.Count == 0)
            return new RegroupedFolder(events, missing);
        var siblings = await StoredSiblings(loose);

        // Stored before OwnAlbumTagged was kept, a file may be one its folder's release adopted: it stays there. A file
        // known to be loose is never adopted here: albums that have a name don't change.
        var known = files.Where(f => f.Tagged == false).Select(f => f.Path).ToHashSet(StringComparer.Ordinal);
        var maybeAdopted = loose.Where(t => !known.Contains(t.Path)).ToList();
        AdoptUntaggedFiles(maybeAdopted, [.. siblings,
            .. loose.Where(t => known.Contains(t.Path)).Select(_ => new FolderSibling(null, null, null, null, null, null))]);
        loose.RemoveAll(t => !LooseFiles.IsLoose(t));
        if (loose.Count == 0)
            return new RegroupedFolder(events, missing);

        _loosePlan = LooseFiles.Plan(loose, _albumsWithoutName, ArtworkImage.DecodesCompletely);
        _ownAlbumFiles = _loosePlan.OwnAlbum;
        _ownAlbumTracks = loose.Where(t => _loosePlan.OwnAlbum.Contains(t.Path)).ToList();
        _folderOnlyLoose = loose.Count == tracks.Count && siblings.All(s => string.IsNullOrWhiteSpace(s.Album));
        // As a scan of the whole folder decides it (IndexDirectory)
        var folderIsAlbum = _folderOnlyLoose && _loosePlan is { OwnAlbum.Count: 0, UnknownAlbum.Count: 0 }
                            && loose.Select(AlbumIdentity.GroupKey).Distinct().Count() == 1;

        var ordered = AlbumOrder(loose);
        var albums = new Dictionary<Guid, AlbumTracks>();
        foreach (var track in ordered)
        {
            // The search text gets its artists once the album has its tracks (FinishRegroup)
            var album = await GetAlbumBulk([], folderIsAlbum ? ordered[0] : track);
            if (!albums.TryGetValue(album.Id, out var entry))
                albums[album.Id] = entry = new AlbumTracks(album, []);
            entry.Tracks.Add(track);
        }
        await _context.SaveBulkChangesAsync(retainCache: true, ct: CancellationToken.None);
        await MoveTracks(albums.Values);
        foreach (var (album, albumTracks) in albums.Values)
            await PickArtwork(album, albumTracks, folderIsAlbum, CancellationToken.None);
        return new RegroupedFolder(events, missing);
    }

    /// <summary>The files' tags. One that can't be read keeps its album, and the others are grouped without it.</summary>
    private async Task<List<ATL.Track>> ReadAgain(List<StoredLooseFile> files, CancellationToken cancellationToken)
    {
        var tracks = new List<ATL.Track>();
        foreach (var file in files)
        {
            try
            {
                var read = await SlowDisk.Read(() => ReadTracksInDirectory([new FileInfo(file.Path)], cancellationToken), cancellationToken);
                tracks.AddRange(read.Tracks);
            }
            catch (UnauthorizedAccessException e)
            {
                _logger.LogWarning("Can't read {File}. Its album stays. {Reason}", file.Path, e.Message);
            }
        }
        return tracks;
    }

    /// <summary>Puts the tracks of these files on their albums, all of them or none. The albums are saved.</summary>
    private async Task MoveTracks(IEnumerable<AlbumTracks> albums)
    {
        var albumOf = albums.SelectMany(a => a.Tracks.Select(t => new { File = t, a.Album }))
            .ToDictionary(t => t.File.Path, StringComparer.Ordinal);
        var paths = albumOf.Keys.ToList();
        var stored = await _context.Tracks
            .Include(t => t.AudioFile)
            .Include(t => t.ArtistLinks).ThenInclude(l => l.ArtistWithRole).ThenInclude(a => a.Artist)
            .Include(t => t.GenreLinks).ThenInclude(l => l.Genre)
            .AsSplitQuery()
            .Where(t => paths.Contains(t.AudioFile.FilePath))
            .ToListAsync();
        var moves = new List<AlbumMove>();
        foreach (var track in stored)
        {
            var target = albumOf[track.AudioFile.FilePath];
            SetOwnRelease(track, target.Album, target.File);
            if (track.AlbumId == target.Album.Id)
                continue;
            await InheritDate(track.AlbumId, target.Album, target.File);
            moves.Add(new AlbumMove(track.AlbumId, target.Album.Id));
            track.AlbumId = target.Album.Id;
            track.SearchText = BuildTrackSearchText(
                track.Title,
                track.ArtistLinks.OrderBy(l => l.AppearanceOrder).Select(l => l.ArtistWithRole),
                target.Album.Name,
                target.Album.ReleaseYear,
                GenreSearchText(track.GenreLinks.OrderBy(l => l.AppearanceOrder).Select(l => l.Genre).ToList()),
                target.Album.Label?.Name,
                target.Album.CatalogNumber,
                track.Isrc);
        }
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
        // Saved: from here on the album they left may be empty, and the end of the regroup must know where they went
        foreach (var move in moves)
            CountMove(move.From, move.To);
    }

    private record AlbumMove(Guid From, Guid To);

    /// <summary>
    /// After the moves: covers, dates, favourites, redirects, then the emptied albums go and the changed ones get their
    /// order, credits, type and search text. No other album is touched. Never cancelled.
    /// </summary>
    private async Task FinishRegroup()
    {
        await ProcessPendingArtworksAsync(CancellationToken.None);
        await _context.SaveBulkChangesAsync(retainCache: false, ct: CancellationToken.None);
        await WriteAlbumDates();
        _context.ChangeTracker.Clear();

        var changed = _albumMoves.Keys.Concat(_albumMoves.Values.SelectMany(targets => targets.Keys)).ToHashSet();
        if (changed.Count > 0)
        {
            await MoveFavorites(redirect: true);
            await DeleteEmptyArtistsAndAlbums();
            if (await RefreshAlbums(changed, CancellationToken.None))
                await DeleteEmptyArtistsAndAlbums();
            await AlbumSearchText.Refresh(_context, changed, CancellationToken.None);
            await AlbumRedirects.DeleteGivenBack(_context);
        }

        _oldAlbums = null;
        _loosePlan = null;
        _ownAlbumFiles = new HashSet<string>(StringComparer.Ordinal);
        _ownAlbumTracks = [];
        _albumsPickedThisScan.Clear();
        _albumsInBatch.Clear();
        _albumsMadeThisScan.Clear();
        _albumsGivenBack.Clear();
        _albumDates.Clear();
    }
}
