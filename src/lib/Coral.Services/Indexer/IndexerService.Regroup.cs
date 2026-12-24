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
    /// <param name="ReadAt">The write time the file had when a scan read it.</param>
    private record StoredLooseFile(string Path, bool? Tagged, DateTime ReadAt);

    /// <param name="FilesLeft">A file is missing or can't be read now: the choice stays pending.</param>
    private record RegroupedFolder(IReadOnlyList<IndexEvent> Events, bool FilesLeft);

    /// <param name="Unread">A file can't be read now: its track stays where it is.</param>
    private record LooseFilesRead(List<ATL.Track> Tracks, bool Unread);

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
        await LoadUnfinishedMoves();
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
            await using (var regrouping = new Regrouping(this, choice, rules))
            {
                foreach (var folder in files.GroupBy(f => Path.GetDirectoryName(f.Path)!).OrderBy(g => g.Key, StringComparer.Ordinal))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var regrouped = await RegroupFolder(folder.ToList(), library, cancellationToken);
                    allDone &= !regrouped.FilesLeft;
                    read += regrouped.Events.Count;
                    foreach (var indexEvent in regrouped.Events)
                        yield return indexEvent;
                }
                regrouping.Ended = allDone;
            }
            _logger.LogInformation("Grouped {Count} tracks without an album name in {Seconds:F1} s", read, started.Elapsed.TotalSeconds);
        }

        // A file that isn't there is deleted, or its drive is gone, and one that can't be read may be in use or closed
        // to Coral: the next scan tells, and does the rest
        if (!allDone)
        {
            _logger.LogWarning("Coral can’t read some files in {Folder} now. The next scan groups them.", library.LibraryPath);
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
            .Select(t => new { t.AudioFile.FilePath, t.AudioFile.UpdatedAt, t.OwnAlbumTagged, t.OwnAlbumName, t.Album.Name })
            .ToListAsync(cancellationToken))
        .Where(t => MaybeLoose(t.OwnAlbumTagged, t.FilePath, t.OwnAlbumName ?? t.Name))
        .Select(t => new StoredLooseFile(t.FilePath, t.OwnAlbumTagged, t.UpdatedAt))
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

        /// <summary>Every folder is done. Else the next run needs the moves and redirects of the albums still in use.</summary>
        public bool Ended { get; set; }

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
            await _indexer.FinishRegroup(Ended);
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
        var (tracks, unread) = await ReadAgain(there, cancellationToken);
        var missing = there.Count < files.Count
                      || await SlowDisk.Read(() => there.Any(f => !File.Exists(f.Path)), cancellationToken);
        // The drive went away: the files read before that say nothing about the folder
        if (missing && !await SlowDisk.Read(() => Directory.Exists(library.LibraryPath), cancellationToken))
            return new RegroupedFolder([], FilesLeft: true);
        var left = missing || unread;
        var events = tracks.Select(t => new IndexEvent(IndexerOperation.Update, t.Path, null)).ToList();

        var loose = tracks.Where(LooseFiles.IsLoose).ToList();
        _readTagged.UnionWith(tracks.Where(t => !LooseFiles.IsLoose(t)).Select(t => t.Path));
        // Untagged files on a release of their folder: it adopted them, so they stay. Only on an album named as the
        // folder can that also be the folder album, and there the rule for adopting decides.
        var onRelease = await UntaggedOnARelease(loose);
        var folderName = Path.GetFileName(Path.GetDirectoryName(files[0].Path));
        loose.RemoveAll(t => onRelease.TryGetValue(t.Path, out var album) && album != folderName);
        if (loose.Count == 0)
            return new RegroupedFolder(events, left);
        var siblings = await StoredSiblings(loose);

        // Stored before OwnAlbumTagged was kept, a file may be one its folder's release adopted: it stays there. A file
        // known to be loose is never adopted here: albums that have a name don't change.
        var known = files.Where(f => f.Tagged == false && !onRelease.ContainsKey(f.Path))
            .Select(f => f.Path).ToHashSet(StringComparer.Ordinal);
        var maybeAdopted = loose.Where(t => !known.Contains(t.Path)).ToList();
        AdoptUntaggedFiles(maybeAdopted, [.. siblings,
            .. loose.Where(t => known.Contains(t.Path)).Select(_ => new FolderSibling(null, null, null, null, null, null))]);
        loose.RemoveAll(t => !LooseFiles.IsLoose(t));
        if (loose.Count == 0)
            return new RegroupedFolder(events, left);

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
        return new RegroupedFolder(events, left);
    }

    /// <summary>
    /// The files stored as untagged whose album (name and group key) a tagged file of their folder has too: path → that
    /// album's name. A scan stores a file its release adopts as tagged, but the data migration ReadReleaseTags stored
    /// the ones an older Coral adopted as untagged.
    /// </summary>
    private async Task<Dictionary<string, string>> UntaggedOnARelease(List<ATL.Track> loose)
    {
        if (loose.Count == 0)
            return [];
        var directory = Path.GetDirectoryName(loose[0].Path)!;
        var prefix = directory.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var stored = (await _context.Tracks.AsNoTracking()
                .Where(t => t.AudioFile.FilePath.StartsWith(prefix))
                .Select(t => new
                {
                    t.AudioFile.FilePath, t.OwnAlbumTagged,
                    Album = new
                    {
                        Name = t.OwnAlbumName ?? t.Album.Name,
                        GroupKey = t.OwnAlbumName != null ? t.OwnGroupKey : t.Album.GroupKey,
                    },
                })
                .ToListAsync())
            .Where(t => Path.GetDirectoryName(t.FilePath) == directory)
            .ToList();
        var loosePaths = loose.Select(t => t.Path).ToHashSet(StringComparer.Ordinal);
        var releases = stored.Where(t => t.OwnAlbumTagged != false && !loosePaths.Contains(t.FilePath))
            .Select(t => t.Album).ToHashSet();
        return stored.Where(t => t.OwnAlbumTagged == false && releases.Contains(t.Album))
            .DistinctBy(t => t.FilePath, StringComparer.Ordinal)
            .ToDictionary(t => t.FilePath, t => t.Album.Name, StringComparer.Ordinal);
    }

    /// <summary>The files' tags. One that can't be read keeps its album, and the others are grouped without it.</summary>
    private async Task<LooseFilesRead> ReadAgain(List<StoredLooseFile> files, CancellationToken cancellationToken)
    {
        var tracks = new List<ATL.Track>();
        var unread = false;
        foreach (var file in files)
        {
            try
            {
                // ATL reads a file it can't open as one without tags and audio
                await SlowDisk.Read(() => TryOpen(file.Path), cancellationToken);
                var read = await SlowDisk.Read(() => ReadTracksInDirectory([new FileInfo(file.Path)], cancellationToken), cancellationToken);
                tracks.AddRange(read.Tracks);
                // It held audio when the scan read it. Changed since: the next scan reads it anyway
                unread |= read.Skipped.Count > 0 && File.GetLastWriteTimeUtc(file.Path) == file.ReadAt;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                unread = true;
                _logger.LogWarning("Coral can’t read {File}. It keeps its album until the next scan. {Reason}", file.Path, e.Message);
            }
        }
        return new LooseFilesRead(tracks, unread);
    }

    /// <summary>Throws when the file can't be opened: closed to Coral, in use, or its drive is gone.</summary>
    private static bool TryOpen(string path)
    {
        using var file = File.OpenRead(path);
        return file.CanRead;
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
        var labels = await _context.RecordLabels.AsNoTracking()
            .Where(l => _context.Tracks.Any(t => t.OwnLabelId == l.Id && paths.Contains(t.AudioFile.FilePath)))
            .ToDictionaryAsync(l => l.Id, l => l.Name);
        foreach (var track in stored)
        {
            var target = albumOf[track.AudioFile.FilePath];
            SetOwnRelease(track, target.Album, target.File);
            if (track.AlbumId == target.Album.Id)
                continue;
            await InheritDate(track.AlbumId, target.Album, target.File);
            moves.Add(new AlbumMove { Id = Guid.NewGuid(), FromAlbumId = track.AlbumId, ToAlbumId = target.Album.Id });
            track.AlbumId = target.Album.Id;
            track.SearchText = TrackSearchText.Build(
                track.Title,
                track.ArtistLinks.OrderBy(l => l.AppearanceOrder).Select(l => l.ArtistWithRole.Artist.Name),
                target.Album.Name,
                target.Album.ReleaseYear,
                GenreSearchText(track.GenreLinks.OrderBy(l => l.AppearanceOrder).Select(l => l.Genre).ToList()),
                track.OwnLabelId is { } label ? labels.GetValueOrDefault(label) : null,
                track.OwnCatalogNumber,
                track.OwnUpc,
                track.Isrc);
        }
        // The dates before the moves: a crash in between leaves albums without tracks, and those go
        await WriteAlbumDates();
        // From here on the album they left may be empty: where they went is saved with the moves (LoadUnfinishedMoves)
        _context.AlbumMoves.AddRange(moves);
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
        foreach (var move in moves)
            CountMove(move.FromAlbumId, move.ToAlbumId);
    }

    /// <summary>
    /// After the moves: covers, dates, favourites, redirects, then the emptied albums go and the changed ones get their
    /// order, credits, type and search text. No other album is touched. Never cancelled.
    /// </summary>
    private async Task FinishRegroup(bool ended)
    {
        await ProcessPendingArtworksAsync(CancellationToken.None);
        await _context.SaveBulkChangesAsync(retainCache: false, ct: CancellationToken.None);
        _context.ChangeTracker.Clear();

        // All of it or none: after a crash in between, the next run finds the moves and does it again
        await using var transaction = _context.Database.CurrentTransaction == null
            ? await _context.Database.BeginTransactionAsync()
            : null;
        var changed = _albumMoves.Keys.Concat(_albumMoves.Values.SelectMany(targets => targets.Keys)).ToHashSet();
        if (changed.Count > 0)
        {
            await MoveFavorites(ended);
            await DeleteEmptyArtistsAndAlbums();
            if (await RefreshAlbums(changed, CancellationToken.None))
                await DeleteEmptyArtistsAndAlbums();
        }
        if (ended)
            await AlbumRedirects.DeleteGivenBack(_context);
        if (transaction != null) await transaction.CommitAsync();

        _oldAlbums = null;
        _loosePlan = null;
        _ownAlbumFiles = new HashSet<string>(StringComparer.Ordinal);
        _ownAlbumTracks = [];
        _albumsPickedThisScan.Clear();
        _albumsInBatch.Clear();
        _albumsMadeThisScan.Clear();
        _albumDates.Clear();
    }
}
