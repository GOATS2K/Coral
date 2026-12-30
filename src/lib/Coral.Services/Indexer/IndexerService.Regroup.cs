using System.Runtime.CompilerServices;
using Coral.BulkExtensions;
using Coral.Database.Models;
using Coral.Services.Helpers;
using Coral.Services.Sharing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Coral.Services.Indexer;

/// <summary>Regrouping a library's loose files after its choice for albums without a name changed.</summary>
public partial class IndexerService
{
    /// <param name="Pending">The loose files don't all follow the choice yet.</param>
    private record AlbumNames(AlbumsWithoutName Choice, bool Pending);

    /// <summary>A folder with loose files that don't all follow the choice yet.</summary>
    /// <param name="Stored">Every stored file of the folder.</param>
    /// <param name="Loose">Those that may be loose.</param>
    private record FolderToGroup(IReadOnlyList<StoredFile> Stored, IReadOnlyList<StoredFile> Loose);

    /// <param name="FilesLeft">A file is missing or can't be opened now: the choice stays pending for it.</param>
    private record RegroupedFolder(IReadOnlyList<IndexEvent> Events, bool FilesLeft);

    /// <param name="Tracks">The files' tags. A file without audio has those of its track in the database.</param>
    /// <param name="WithoutAudio">The files that hold no audio any more.</param>
    /// <param name="FilesLeft">A file can't be opened now: its track stays where it is.</param>
    private record LooseFilesRead(List<ATL.Track> Tracks, HashSet<string> WithoutAudio, bool FilesLeft);

    /// <summary>The loose files of one folder as the choice groups them.</summary>
    /// <param name="Tracks">In album order.</param>
    /// <param name="FolderIsAlbum">All of them are one album, with the first one's year and totals.</param>
    private record FolderGrouping(List<ATL.Track> Tracks, bool FolderIsAlbum);

    // The tracks of the files this regroup is done with. Marked at its end, so after a kill it does them again
    private readonly List<Guid> _regrouped = [];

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
        // Everything stored, once: a query for each folder would read all tracks each time
        var folders = FoldersToGroup(await StoredFolders(cancellationToken), library.Id, choice);
        if (counted != null)
            await counted(folders.Sum(f => f.Loose.Count));

        var allDone = true;
        var read = 0;
        if (folders.Count > 0)
        {
            _logger.LogInformation("Grouping the tracks without an album name in {Folder}: {Choice}", library.LibraryPath,
                choice == AlbumsWithoutName.UnknownAlbum ? UnknownAlbum.Name : "the folder's name");
            var started = System.Diagnostics.Stopwatch.StartNew();
            await using (var regrouping = new Regrouping(this, library.Id, choice, rules))
            {
                foreach (var folder in folders)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var regrouped = await RegroupFolder(folder, choice, library, cancellationToken);
                    allDone &= !regrouped.FilesLeft;
                    read += regrouped.Events.Count;
                    foreach (var indexEvent in regrouped.Events)
                        yield return indexEvent;
                }
                regrouping.Ended = allDone;
            }
            _logger.LogInformation("Grouped {Count} tracks without an album name in {Seconds:F1} s", read, started.Elapsed.TotalSeconds);
        }

        // Also with no folder left to group: a run killed before this is still pending, and the next one gets here
        await Tagging.CoverRows.Follow(_context, _artworkService, library.Id);

        // A file that isn't there is deleted, or its drive is gone, and one that can't be opened may be in use or closed
        // to Coral: the next scan tells, and does the rest
        if (!allDone)
        {
            _logger.LogWarning("Coral can’t open some files in {Folder} now. The next scan groups them.", library.LibraryPath);
            yield break;
        }
        // Changed meanwhile: the job of that change clears it
        if (rules.SameAs(await ArtistNameRules.Load(_context, CancellationToken.None)))
        {
            await _context.MusicLibraries.Where(l => l.Id == library.Id && l.AlbumsWithoutName == choice)
                .ExecuteUpdateAsync(set => set.SetProperty(l => l.AlbumNamesPending, false), CancellationToken.None);
        }
    }

    /// <summary>Every stored file, by folder.</summary>
    private async Task<ILookup<string, StoredFile>> StoredFolders(CancellationToken cancellationToken) =>
        (await _context.Tracks.AsNoTracking().Select(ToStoredFile).ToListAsync(cancellationToken))
        .ToLookup(f => f.Directory, StringComparer.Ordinal);

    /// <summary>The library's folders with a loose file that was not grouped by this choice, by path.</summary>
    private List<FolderToGroup> FoldersToGroup(ILookup<string, StoredFile> stored, Guid libraryId, AlbumsWithoutName choice) =>
        LooseFolders(stored, libraryId).Where(f => f.Loose.Any(file => file.GroupedBy != choice)).ToList();

    private IEnumerable<FolderToGroup> LooseFolders(ILookup<string, StoredFile> stored, Guid libraryId) => stored
        .OrderBy(folder => folder.Key, StringComparer.Ordinal)
        .Select(folder => new FolderToGroup(folder.ToList(), folder.Where(f => f.LibraryId == libraryId && MaybeLoose(f)).ToList()))
        .Where(folder => folder.Loose.Count > 0);

    /// <summary>
    /// The start and the end of a regroup. The end always runs, also when it is stopped: the moves so far get their
    /// redirects, favourites, covers and credits.
    /// </summary>
    private sealed class Regrouping : IAsyncDisposable
    {
        private readonly IndexerService _indexer;
        private readonly bool _firstScan;
        private readonly Guid _libraryId;
        private readonly AlbumsWithoutName _choice;
        private readonly ArtistNameRules _rules;

        /// <summary>Every folder is done. Else the next run needs the moves and redirects of the albums still in use.</summary>
        public bool Ended { get; set; }

        public Regrouping(IndexerService indexer, Guid libraryId, AlbumsWithoutName choice, ArtistNameRules rules)
        {
            _indexer = indexer;
            _libraryId = libraryId;
            _choice = choice;
            _rules = rules;
            _firstScan = indexer._firstScan;
            indexer._regrouping = true;
            indexer._firstScan = false;   // the files' own dates count only for a first scan
            indexer._albumsWithoutName = choice;
            indexer._nameRules = rules;
            indexer._regrouped.Clear();
        }

        public async ValueTask DisposeAsync()
        {
            await _indexer.FinishRegroup(Ended, _libraryId, _choice, _rules);
            _indexer._regrouping = false;
            _indexer._firstScan = _firstScan;
        }
    }

    /// <summary>
    /// Reads one folder's loose files and moves their tracks. Only the reading stops when cancelled: a folder is moved
    /// whole or not at all. The tracks keep everything but their album: a file changed since the last scan is still
    /// found by the next one.
    /// </summary>
    private async Task<RegroupedFolder> RegroupFolder(FolderToGroup folder, AlbumsWithoutName choice, MusicLibrary library,
        CancellationToken cancellationToken)
    {
        // Files that could not be opened the last time, and still can't: the folder's other files are not read again
        if (!await SlowDisk.Read(() => folder.Loose.Where(f => f.GroupedBy != choice).Any(f => CanOpen(f.Path)), cancellationToken))
            return new RegroupedFolder([], FilesLeft: true);
        var (tracks, withoutAudio, filesLeft) = await ReadAgain(folder.Loose, cancellationToken);
        // The drive went away: the files read before that say nothing about the folder
        if (filesLeft && !await SlowDisk.Read(() => Directory.Exists(library.LibraryPath), cancellationToken))
            return new RegroupedFolder([], FilesLeft: true);
        var events = tracks.Select(t => new IndexEvent(IndexerOperation.Update, t.Path, null)).ToList();
        var read = tracks.Select(t => t.Path).ToHashSet(StringComparer.Ordinal);
        var done = folder.Loose.Where(f => read.Contains(f.Path)).Select(f => f.TrackId).ToList();

        if (GroupFolder(folder, tracks, AsRead(tracks, withoutAudio)) is { } grouping)
        {
            var albums = new Dictionary<Guid, AlbumTracks>();
            foreach (var track in grouping.Tracks)
            {
                // The search text gets its artists once the album has its tracks (FinishRegroup)
                var album = await GetAlbumBulk([], grouping.FolderIsAlbum ? grouping.Tracks[0] : track);
                if (!albums.TryGetValue(album.Id, out var entry))
                    albums[album.Id] = entry = new AlbumTracks(album, []);
                entry.Tracks.Add(track);
            }
            await _context.SaveBulkChangesAsync(retainCache: true, ct: CancellationToken.None);
            await MoveTracks(albums.Values, folder.Stored);
            foreach (var (album, albumTracks) in albums.Values)
                await PickArtwork(album, albumTracks, grouping.FolderIsAlbum, CancellationToken.None);
        }
        _regrouped.AddRange(done);
        return new RegroupedFolder(events, filesLeft);
    }

    private static Dictionary<string, LooseFiles.File> AsRead(IEnumerable<ATL.Track> tracks, HashSet<string> withoutAudio) => tracks
        .Where(LooseFiles.IsLoose)
        .Select(t => withoutAudio.Contains(t.Path) ? new LooseFiles.File(t.Path, null, HasAudio: false) : LooseFiles.Read(t))
        .ToDictionary(f => f.Path, StringComparer.Ordinal);

    /// <summary>
    /// Plans the albums of a folder's loose files by the choice in _albumsWithoutName, as a scan of the whole folder
    /// would (IndexDirectory). AlbumKeyOf then gives each one's album. Null when none of them is loose or can move.
    /// </summary>
    /// <param name="tracks">The files as read now. One with an album name stays where it is.</param>
    /// <param name="looseFiles">The loose ones as the plan sees them, by path.</param>
    private FolderGrouping? GroupFolder(FolderToGroup folder, List<ATL.Track> tracks, IReadOnlyDictionary<string, LooseFiles.File> looseFiles)
    {
        var storedByPath = folder.Loose.DistinctBy(f => f.Path, StringComparer.Ordinal).ToDictionary(f => f.Path, StringComparer.Ordinal);
        var loose = tracks.Where(LooseFiles.IsLoose).ToList();
        _readTagged.UnionWith(tracks.Where(t => !LooseFiles.IsLoose(t)).Select(t => t.Path));
        // Untagged files on a release of their folder: it adopted them, so they stay. Only on an album named as the
        // folder can that also be the folder album, and there the rule for adopting decides.
        var onRelease = UntaggedOnARelease(folder.Stored, loose);
        var folderName = Path.GetFileName(folder.Stored[0].Directory);
        loose.RemoveAll(t => onRelease.TryGetValue(t.Path, out var album) && album != folderName);
        // Without audio, a file that is an album of its own can't show that it still has its picture: it stays one
        loose.RemoveAll(t => !looseFiles[t.Path].HasAudio && IsOwnAlbum(storedByPath[t.Path]));
        if (loose.Count == 0)
            return null;
        var siblings = Siblings(folder.Stored, loose);

        // Stored before OwnAlbumTagged was kept, a file may be one its folder's release adopted: it stays there. A file
        // known to be loose is never adopted here: albums that have a name don't change.
        var known = folder.Loose.Where(f => f.Tagged == false && !onRelease.ContainsKey(f.Path))
            .Select(f => f.Path).ToHashSet(StringComparer.Ordinal);
        var maybeAdopted = loose.Where(t => !known.Contains(t.Path)).ToList();
        AdoptUntaggedFiles(maybeAdopted, [.. siblings,
            .. loose.Where(t => known.Contains(t.Path)).Select(_ => new FolderSibling(null, null, null, null, null, null))]);
        loose.RemoveAll(t => !LooseFiles.IsLoose(t));
        if (loose.Count == 0)
            return null;

        _loosePlan = LooseFiles.Plan(loose.Select(t => looseFiles[t.Path]).ToList(), _albumsWithoutName);
        _ownAlbumFiles = _loosePlan.OwnAlbum;
        _ownAlbumTracks = loose.Where(t => _loosePlan.OwnAlbum.Contains(t.Path)).ToList();
        _folderOnlyLoose = loose.Count == tracks.Count && siblings.All(s => string.IsNullOrWhiteSpace(s.Album));
        // As a scan of the whole folder decides it (IndexDirectory)
        var folderIsAlbum = _folderOnlyLoose && _loosePlan is { OwnAlbum.Count: 0, UnknownAlbum.Count: 0 }
                            && loose.Select(AlbumIdentity.GroupKey).Distinct().Count() == 1;
        return new FolderGrouping(AlbumOrder(loose), folderIsAlbum);
    }

    /// <summary>
    /// The files stored as untagged whose album (name and group key) a tagged file of their folder has too: path → that
    /// album's name. A scan stores a file its release adopts as tagged, but the data migration ReadReleaseTags stored
    /// the ones an older Coral adopted as untagged.
    /// </summary>
    private static Dictionary<string, string> UntaggedOnARelease(IReadOnlyList<StoredFile> folder, List<ATL.Track> loose)
    {
        static AlbumOfFile AlbumOf(StoredFile f) => f.OwnAlbumName != null
            ? new AlbumOfFile(f.OwnAlbumName, f.OwnGroupKey)
            : new AlbumOfFile(f.AlbumName, f.GroupKey);

        var loosePaths = loose.Select(t => t.Path).ToHashSet(StringComparer.Ordinal);
        var releases = folder.Where(f => f.Tagged != false && !loosePaths.Contains(f.Path)).Select(AlbumOf).ToHashSet();
        return folder.Where(f => f.Tagged == false && releases.Contains(AlbumOf(f)))
            .DistinctBy(f => f.Path, StringComparer.Ordinal)
            .ToDictionary(f => f.Path, f => AlbumOf(f).Name, StringComparer.Ordinal);
    }

    private record AlbumOfFile(string Name, string? GroupKey);

    /// <summary>
    /// The files' tags. One that is missing or can't be opened now (closed to Coral, in use, its drive is gone) is left out.
    /// One that opens but holds no audio, or that the disk can't read, stays that way: it is grouped by the tags its track
    /// has, so it never keeps the choice pending.
    /// </summary>
    private async Task<LooseFilesRead> ReadAgain(IReadOnlyList<StoredFile> files, CancellationToken cancellationToken)
    {
        var tracks = new List<ATL.Track>();
        var withoutAudio = new HashSet<string>(StringComparer.Ordinal);
        var filesLeft = false;
        foreach (var file in files.DistinctBy(f => f.Path, StringComparer.Ordinal))
        {
            // ATL reads a file it can't open as one without tags and audio
            if (!await SlowDisk.Read(() => CanOpen(file.Path), cancellationToken))
            {
                filesLeft = true;
                _logger.LogWarning("Coral can’t open {File} now. It keeps its album until the next scan.", file.Path);
                continue;
            }
            var read = await SlowDisk.Read(() => ReadTracksInDirectory([new FileInfo(file.Path)], cancellationToken), cancellationToken);
            if (read.Tracks.Count > 0)
            {
                tracks.AddRange(read.Tracks);
            }
            else if (await SlowDisk.Read(() => CanOpen(file.Path), cancellationToken))
            {
                tracks.Add(StoredTags(file));
                withoutAudio.Add(file.Path);
            }
            else
            {
                filesLeft = true;   // gone while it was read
            }
        }
        return new LooseFilesRead(tracks, withoutAudio, filesLeft);
    }

    /// <summary>The tags that decide an untagged file's album, from its track in the database.</summary>
    private static ATL.Track StoredTags(StoredFile file)
    {
        var own = file.OwnAlbumName != null;
        var track = AtlFile.Unread(file.Path);
        track.Title = file.Title;
        track.Artist = file.ArtistTag ?? "";
        track.AlbumArtist = (own ? file.OwnAlbumArtistTag : file.AlbumArtistTag) ?? "";
        track.Year = own ? file.OwnYear : file.Year;
        track.DiscTotal = own ? file.OwnDiscTotal : file.DiscTotal;
        track.TrackTotal = own ? file.OwnTrackTotal : file.TrackTotal;
        track.DiscNumber = file.DiscNumber;
        track.TrackNumber = file.TrackNumber;
        if (own ? file.OwnIsCompilation : file.IsCompilation)
            track.AdditionalFields["COMPILATION"] = "1";
        return track;
    }

    /// <summary>False when it is missing, closed to Coral or in use, or its drive is gone.</summary>
    private static bool CanOpen(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Puts the tracks of these files on their albums, all of them or none. The albums are saved. The tracks get their
    /// search text at the end (FinishRegroup).
    /// </summary>
    private async Task MoveTracks(IEnumerable<AlbumTracks> albums, IReadOnlyList<StoredFile> folder)
    {
        var albumOf = albums.SelectMany(a => a.Tracks.Select(t => new { File = t, a.Album }))
            .ToDictionary(t => t.File.Path, StringComparer.Ordinal);
        var trackIds = folder.Where(f => albumOf.ContainsKey(f.Path)).Select(f => f.TrackId).ToList();
        var stored = await _context.Tracks
            .Include(t => t.AudioFile)
            .Where(t => trackIds.Contains(t.Id))
            .ToListAsync();
        var moves = new List<AlbumMove>();
        foreach (var track in stored)
        {
            var target = albumOf[track.AudioFile.FilePath];
            SetOwnRelease(track, target.Album, target.File);
            if (track.AlbumId == target.Album.Id)
                continue;
            await InheritDate(track.Id, track.AlbumId, target.Album);
            moves.Add(new AlbumMove { Id = Guid.NewGuid(), FromAlbumId = track.AlbumId, ToAlbumId = target.Album.Id, TrackId = track.Id });
            track.AlbumId = target.Album.Id;
            // Until the end marks it: after a kill, its folder is done again with any choice, also the one it had before
            track.GroupedBy = null;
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
    /// After the moves: covers, dates, favourites, redirects, then the changed albums get their order, credits, type and
    /// search text, and the emptied ones go. No other album is touched. Never cancelled.
    /// </summary>
    private async Task FinishRegroup(bool ended, Guid libraryId, AlbumsWithoutName choice, ArtistNameRules rules)
    {
        await ProcessPendingArtworksAsync(CancellationToken.None);
        await _context.SaveBulkChangesAsync(retainCache: false, ct: CancellationToken.None);
        _context.ChangeTracker.Clear();

        // All of it or none: after a crash in between, the next run finds the moves and does it again
        await using var transaction = _context.Database.CurrentTransaction == null
            ? await _context.Database.BeginTransactionAsync()
            : null;
        // The moves of another folder that still waits for a file stay too
        ended = ended && !await _context.MusicLibraries.AnyAsync(l => l.AlbumNamesPending && l.Id != libraryId);
        var changed = MovedAlbums();
        if (changed.Count > 0)
        {
            await RefreshSearchOfMovedTracks();
            await MoveFavorites(ended);
            // The credits first: an artist known only as the album artist of loose files is on the emptied album until
            // the new one credits them, and would be made again with a new id, without its favourites
            await RefreshAlbums(changed, CancellationToken.None);
            await DeleteEmptyArtistsAndAlbums();
            await SharedLinkAlbums.Follow(_context);
        }
        // With other artist name rules by now, these files are grouped again (ArtistNamesService)
        if (rules.SameAs(await ArtistNameRules.Load(_context)))
        {
            foreach (var chunk in _regrouped.Chunk(500))
                await _context.Tracks.Where(t => chunk.Contains(t.Id))
                    .ExecuteUpdateAsync(set => set.SetProperty(t => t.GroupedBy, choice));
        }
        _regrouped.Clear();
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
