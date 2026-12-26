using Coral.Database;
using Coral.Database.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Coral.Services.Indexer;

/// <summary>A track as <see cref="AlbumJoins"/> sees it: where it is now, and the album its own tags make.</summary>
public record JoinTrack(
    Guid TrackId,
    Guid AlbumId,
    string Path,
    string AlbumName,
    int? Year,
    int? DiscTotal,
    int? TrackTotal,
    string? GroupKey,
    string? AlbumArtistTag,
    bool IsCompilation,
    string? ArtistTag,
    int? DiscNumber,
    int? TrackNumber,
    bool AlbumTagged = true);

/// <summary>One album made of tracks whose own tags split them into several.</summary>
public record AlbumJoin(
    string Name,
    string GroupKey,
    int? Year,
    int? DiscTotal,
    int? TrackTotal,
    string? AlbumArtistTag,
    bool IsCompilation,
    List<Guid> TrackIds);

/// <summary>What <see cref="AlbumJoins.Apply"/> changed.</summary>
public record AlbumJoinResult(IReadOnlyCollection<Guid> ChangedAlbums, int Joined, int SplitBack);

/// <summary>
/// Joins the albums of one release that their tags split, after each scan and from the database alone:
/// <list type="number">
/// <item>One folder (disc folders count as their parent) whose tracks all have one album name: one album, whatever
/// their years and totals. With different album artists only when the folder's name holds the album name. Never when
/// two of its albums have a track with the same number (two albums of the same name in one folder).</item>
/// <item>iTunes: album folders <c>root/artist/album</c> under one root, with one album name and no album artist tag.</item>
/// <item>iPod: folders F00 to F49 under one parent, with one album name and one album artist tag, or none on any of
/// them.</item>
/// <item>Loose files: a file in a folder of several albums (Downloads) that lacks its year or a total joins the one
/// album of its name and album artist tag. Also when that album has a track with its number: the file is a copy of it.</item>
/// </list>
/// 2 and 3 only when every track has a number, none comes twice, and no two tracks have different years, disc totals
/// or track totals (a missing one is no contradiction). Every track not in a join is on the album its own tags make,
/// so a joined album that no longer passes is split again, and the result is that of one scan of the same files.
/// </summary>
public static class AlbumJoins
{
    private record Piece(string Name, int? Year, int? DiscTotal, int? TrackTotal, string? GroupKey);

    private static Piece PieceOf(JoinTrack t) => new(t.AlbumName, t.Year, t.DiscTotal, t.TrackTotal, t.GroupKey);

    private record Release(string Name, string? GroupKey);

    private record Number(int Disc, int Track);

    private static Number NumberOf(JoinTrack t) => new(t.DiscNumber is null or 0 ? 1 : t.DiscNumber.Value, t.TrackNumber ?? 0);

    private static bool Missing(int? value) => value is null or 0;

    /// <summary>The joins for these tracks of a library (all of them), in a stable order whatever the input order.</summary>
    public static List<AlbumJoin> Plan(IReadOnlyList<JoinTrack> tracks, string libraryRoot, ArtistNameRules? rules = null)
    {
        var sorted = tracks.OrderBy(t => t.Path, StringComparer.Ordinal).ThenBy(t => t.TrackId).ToList();
        var joins = new List<AlbumJoin>();
        var joined = new HashSet<Guid>();

        // 3. iPod
        var ipodReleases = sorted
            .Where(t => t.AlbumTagged && AlbumIdentity.IsIpodFolder(Folder(t)))
            .GroupBy(t => new { Parent = Path.GetDirectoryName(Folder(t)) ?? "", t.AlbumName });
        foreach (var release in ipodReleases)
        {
            // The album artist as the album key sees it ("Ana" and "ana" are one, as are "VA" and "Various Artists")
            var byAlbumArtist = release
                .GroupBy(t => AlbumArtistKey(t.AlbumArtistTag))
                .ToList();
            foreach (var group in byAlbumArtist)
            {
                // Without an album artist tag only when none of them has one: else they may be different albums
                if (group.Key == null && byAlbumArtist.Count > 1)
                    continue;
                var members = group.ToList();
                if (members.Select(PieceOf).Distinct().Count() < 2 || !Consistent(members))
                    continue;
                Add($"join:ipod:{AlbumIdentity.Normalize(release.Key.Parent)}|{group.Key}", members);
            }
        }

        var folders = sorted
            .Where(t => !joined.Contains(t.TrackId))
            .GroupBy(t => AlbumIdentity.AlbumDirectory(t.Path))
            // Every file tagged with one album name: a folder of untagged files (named after the folder) stays as it is
            .Where(f => f.All(t => t.AlbumTagged) && f.Select(t => t.AlbumName).Distinct().Count() == 1)
            .ToList();

        // 2. iTunes
        var root = libraryRoot.TrimEnd(Path.DirectorySeparatorChar);
        var itunesGroups = folders
            .Where(f => !AlbumIdentity.IsIpodFolder(f.Key))
            .Select(f => new { Folder = f, Root = Path.GetDirectoryName(Path.GetDirectoryName(f.Key) ?? "") })
            .Where(f => f.Root != null && IsWithin(f.Root, root))
            .GroupBy(f => new { f.Root, f.Folder.First().AlbumName });
        foreach (var group in itunesGroups)
        {
            // An album artist tag in any of them: they may be different albums
            var members = group.SelectMany(f => f.Folder).ToList();
            if (group.Count() < 2 || members.Any(t => !string.IsNullOrWhiteSpace(t.AlbumArtistTag)) || members.Select(PieceOf).Distinct().Count() < 2 || !Consistent(members))
                continue;
            Add($"join:itunes:{AlbumIdentity.Normalize(group.Key.Root)}", members);
        }

        // 1. One folder
        foreach (var folder in folders.Where(f => f.All(t => !joined.Contains(t.TrackId))))
        {
            var members = folder.ToList();
            if (members.Select(PieceOf).Distinct().Count() < 2 || NumberInTwoAlbums(members))
                continue;
            // Album artists that differ: only in the album's own folder (two "Greatest Hits" in Downloads stay apart)
            if (members.Select(t => t.GroupKey).Distinct().Count() > 1 && !NamedAfter(folder.Key, members[0].AlbumName))
                continue;
            Add($"join:dir:{AlbumIdentity.Normalize(folder.Key)}", members);
        }

        // 4. Loose files
        var loose = sorted
            .GroupBy(t => AlbumIdentity.AlbumDirectory(t.Path))
            .Where(f => f.Select(t => t.AlbumName).Distinct().Count() > 1)
            .SelectMany(f => f.Where(t => HasAlbumArtist(t) && !NamedAfter(f.Key, t.AlbumName)))
            .ToLookup(t => new Release(t.AlbumName, t.GroupKey));
        var looseIds = loose.SelectMany(g => g).Select(t => t.TrackId).ToHashSet();
        var releases = sorted
            .Where(t => !looseIds.Contains(t.TrackId))
            .ToLookup(t => new Release(t.AlbumName, t.GroupKey));
        foreach (var files in loose)
        {
            var albums = releases[files.Key].GroupBy(PieceOf).ToList();
            if (albums.Any(a => a.Any(t => joined.Contains(t.TrackId))))
                continue;
            foreach (var album in albums)
            {
                // A file that fits two albums of the name (two editions) stays as it is
                var members = files
                    .Where(t => PieceOf(t) == album.Key
                                || (Fits(PieceOf(t), album.Key) && albums.Count(a => Fits(PieceOf(t), a.Key)) == 1))
                    .Concat(album)
                    .ToList();
                if (members.Select(PieceOf).Distinct().Count() < 2)
                    continue;
                Add($"join:loose:{files.Key.GroupKey}|{album.Key.Year}|{album.Key.DiscTotal}|{album.Key.TrackTotal}", members);
            }
        }

        return joins;

        void Add(string key, List<JoinTrack> members)
        {
            var albumArtist = AlbumArtistOf(members, rules);
            var compilation = albumArtist == null || AlbumIdentity.IsVariousArtists(albumArtist);
            joins.Add(new AlbumJoin(members[0].AlbumName, key,
                MostCommon(members.Select(t => t.Year)),
                MostCommon(members.Select(t => t.DiscTotal)),
                MostCommon(members.Select(t => t.TrackTotal)),
                albumArtist, compilation, members.Select(t => t.TrackId).ToList()));
            joined.UnionWith(members.Select(t => t.TrackId));
        }
    }

    /// <summary>
    /// Who a joined album is by: the artists who are main artists of more than half of its tracks, by each track's album
    /// artist (its tag, "Various Artists" for a compilation flag), else its artist tag. "A", "A feat. B" and "A &amp; B"
    /// make A the album's artist, and one track tagged Various Artists among others by A doesn't change it. Written
    /// as the most common of the tracks' own credits that name exactly those artists, else their first name. Null when
    /// no artist has most tracks: the album is by Various Artists.
    /// </summary>
    private static string? AlbumArtistOf(List<JoinTrack> members, ArtistNameRules? rules)
    {
        var credits = members
            .Select(t => !string.IsNullOrWhiteSpace(t.AlbumArtistTag)
                ? (AlbumIdentity.IsVariousArtists(t.AlbumArtistTag) ? AlbumIdentity.VariousArtists : t.AlbumArtistTag.Trim())
                : t.IsCompilation ? AlbumIdentity.VariousArtists : t.ArtistTag?.Trim())
            .Where(c => !string.IsNullOrEmpty(c))
            .Select(c => new
            {
                Credit = c!,
                Main = ArtistCredits.Parse(c, null, rules).Where(a => a.Role == ArtistRole.Main)
                    .Select(a => a.Name.ToLowerInvariant()).ToHashSet(),
            })
            .ToList();
        var most = credits.SelectMany(c => c.Main).Distinct()
            .Where(name => credits.Count(c => c.Main.Contains(name)) * 2 > members.Count)
            .ToHashSet();
        if (most.Count == 0)
            return null;
        return credits.Where(c => c.Main.SetEquals(most))
                   .GroupBy(c => c.Credit)
                   .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
                   .Select(g => g.Key).FirstOrDefault()
               ?? credits.SelectMany(c => ArtistCredits.Parse(c.Credit, null, rules))
                   .First(a => a.Role == ArtistRole.Main && most.Contains(a.Name.ToLowerInvariant())).Name;
    }

    /// <summary>Whether the folder's name holds the album name, by letters and digits ("VA - Hits: Vol 2 (2004)").</summary>
    private static bool NamedAfter(string folder, string albumName)
    {
        static string Letters(string s) => new(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
        var name = Letters(albumName);
        return name.Length > 0 && Letters(Path.GetFileName(folder)).Contains(name, StringComparison.Ordinal);
    }

    private static bool HasAlbumArtist(JoinTrack t) =>
        !string.IsNullOrWhiteSpace(t.AlbumArtistTag) && !AlbumIdentity.IsVariousArtists(t.AlbumArtistTag);

    /// <summary>Whether year and totals don't contradict: a missing one fits any.</summary>
    private static bool Fits(Piece a, Piece b)
    {
        return Same(a.Year, b.Year) && Same(a.DiscTotal, b.DiscTotal) && Same(a.TrackTotal, b.TrackTotal);

        static bool Same(int? x, int? y) => Missing(x) || Missing(y) || x == y;
    }

    /// <summary>The album artist as <see cref="AlbumIdentity.GroupKey"/> compares it; null without one.</summary>
    private static string? AlbumArtistKey(string? tag) =>
        string.IsNullOrWhiteSpace(tag) ? null
        : AlbumIdentity.IsVariousArtists(tag) ? AlbumIdentity.Normalize(AlbumIdentity.VariousArtists)
        : AlbumIdentity.Normalize(tag);

    private static string Folder(JoinTrack t) => Path.GetDirectoryName(t.Path) ?? "";

    private static bool IsWithin(string path, string root) =>
        path == root || path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    /// <summary>Every track has a number, none comes twice, and years and totals don't contradict.</summary>
    private static bool Consistent(List<JoinTrack> tracks)
    {
        if (tracks.Any(t => t.TrackNumber is null or <= 0))
            return false;
        if (tracks.Select(NumberOf).Distinct().Count() != tracks.Count)
            return false;
        return OneValue(tracks.Select(t => t.Year)) && OneValue(tracks.Select(t => t.DiscTotal))
               && OneValue(tracks.Select(t => t.TrackTotal));

        static bool OneValue(IEnumerable<int?> values) => values.Where(v => !Missing(v)).Distinct().Count() <= 1;
    }

    /// <summary>Two of the folder's albums have a track with the same number: two releases of one name.</summary>
    private static bool NumberInTwoAlbums(List<JoinTrack> tracks) => tracks
        .Where(t => t.TrackNumber is > 0)
        .GroupBy(NumberOf)
        .Any(g => g.Select(PieceOf).Distinct().Count() > 1);

    /// <summary>The most common value given (a tie goes to the highest); null when none is.</summary>
    private static int? MostCommon(IEnumerable<int?> values) => values
        .Where(v => !Missing(v))
        .GroupBy(v => v!.Value)
        .OrderByDescending(g => g.Count())
        .ThenByDescending(g => g.Key)
        .Select(g => (int?)g.Key)
        .FirstOrDefault();

    private record AlbumRow(
        Guid Id, string Name, int? ReleaseYear, int? DiscTotal, int? TrackTotal, string? GroupKey,
        string? AlbumArtistTag, bool IsCompilation, DateTime CreatedAt, Guid? LabelId, string? CatalogNumber,
        bool HasArtwork);

    private record OwnKey(string Name, int? Year, int? DiscTotal, int? TrackTotal, string? GroupKey);

    /// <summary>
    /// Puts every track of the library on the album <see cref="Plan"/> gives it: a joined album, or the album its own
    /// tags make. Track ids stay, so plays, playlists and track favourites stay. A joined album keeps the oldest added
    /// date of its pieces. An album left empty gives its favourites and artwork to the album most of its tracks went to;
    /// the caller deletes the empty albums and sets the credits, then the search text of the changed albums.
    /// </summary>
    public static async Task<AlbumJoinResult> Apply(CoralDbContext context, MusicLibrary library, ILogger logger,
        CancellationToken cancellationToken)
    {
        var rows = await context.Tracks.AsNoTracking()
            .Where(t => t.AudioFile.LibraryId == library.Id)
            .Select(t => new
            {
                t.Id, t.AlbumId, t.AudioFile.FilePath, t.ArtistTag, t.DiscNumber, t.TrackNumber,
                t.OwnAlbumName, t.OwnReleaseYear, t.OwnDiscTotal, t.OwnTrackTotal, t.OwnGroupKey, t.OwnAlbumArtistTag,
                t.OwnIsCompilation, t.OwnAlbumTagged,
                AlbumName = t.Album.Name, t.Album.ReleaseYear, t.Album.DiscTotal, t.Album.TrackTotal,
                t.Album.GroupKey, t.Album.AlbumArtistTag, t.Album.IsCompilation,
            })
            .ToListAsync(cancellationToken);
        // A track not written since its own fields came (OwnAlbumName null) is on its own album
        var tracks = rows.Select(r => r.OwnAlbumName != null
                ? new JoinTrack(r.Id, r.AlbumId, r.FilePath, r.OwnAlbumName, r.OwnReleaseYear, r.OwnDiscTotal,
                    r.OwnTrackTotal, r.OwnGroupKey, r.OwnAlbumArtistTag, r.OwnIsCompilation, r.ArtistTag, r.DiscNumber, r.TrackNumber,
                    r.OwnAlbumTagged ?? Tagged(r.FilePath, r.OwnAlbumName, r.OwnAlbumArtistTag, r.TrackNumber))
                : new JoinTrack(r.Id, r.AlbumId, r.FilePath, r.AlbumName, r.ReleaseYear, r.DiscTotal,
                    r.TrackTotal, r.GroupKey, r.AlbumArtistTag, r.IsCompilation, r.ArtistTag, r.DiscNumber, r.TrackNumber,
                    Tagged(r.FilePath, r.AlbumName, r.AlbumArtistTag, r.TrackNumber)))
            .ToList();
        var joins = Plan(tracks, library.LibraryPath, await ArtistNameRules.Load(context, cancellationToken));

        var albums = (await context.Albums.AsNoTracking()
                .Where(a => a.Tracks.Any(t => t.AudioFile.LibraryId == library.Id)
                            || (a.GroupKey != null && a.GroupKey.StartsWith(AlbumIdentity.JoinPrefix)))
                .Select(a => new AlbumRow(a.Id, a.Name, a.ReleaseYear, a.DiscTotal, a.TrackTotal, a.GroupKey,
                    a.AlbumArtistTag, a.IsCompilation, a.CreatedAt, a.LabelId, a.CatalogNumber, a.Artwork != null))
                .ToListAsync(cancellationToken))
            .ToDictionary(a => a.Id);
        var tracksPerAlbum = tracks.GroupBy(t => t.AlbumId).ToDictionary(g => g.Key, g => g.Count());
        // Old ids of albums a join or split emptied: an album made again with the same key gets its old id back
        // Not one that is an album again, in any library: a scan stopped before DeleteGivenBack leaves its redirect
        var redirects = await context.AlbumRedirects.AsNoTracking()
            .Where(r => !context.Albums.Any(a => a.Id == r.FromAlbumId))
            .OrderBy(r => r.CreatedAt).ThenBy(r => r.FromAlbumId)
            .ToListAsync(cancellationToken);
        var reused = new HashSet<Guid>();
        Guid OldIdOr(Func<AlbumRedirect, bool> sameKey)
        {
            var old = redirects.FirstOrDefault(r => !reused.Contains(r.FromAlbumId) && sameKey(r));
            if (old == null)
                return Guid.NewGuid();
            reused.Add(old.FromAlbumId);
            return old.FromAlbumId;
        }
        var repointed = new Dictionary<OwnKey, Guid>();
        var byId = tracks.ToDictionary(t => t.TrackId);
        var joinedAlbums = albums.Values.Where(a => IsJoined(a.GroupKey))
            .OrderBy(a => a.CreatedAt).ThenBy(a => a.Id)
            .ToLookup(a => (a.GroupKey, a.Name), a => a.Id);

        var target = new Dictionary<Guid, Guid>();   // track -> album it goes to
        var claimed = new HashSet<Guid>();
        var newAlbums = new List<Album>();
        var updates = new List<(Guid AlbumId, AlbumJoin Join, DateTime CreatedAt)>();
        var joinedCount = 0;

        foreach (var join in joins)
        {
            var members = join.TrackIds.Select(id => byId[id]).ToList();
            var memberIds = join.TrackIds.ToHashSet();
            var current = members.Select(t => t.AlbumId).Distinct().Where(albums.ContainsKey).ToList();
            // The album of this join from an earlier scan, else one whose tracks all join, the one with most of them
            var albumId = joinedAlbums[(join.GroupKey, join.Name)]
                              .Where(id => !claimed.Contains(id))
                              .Select(id => (Guid?)id).FirstOrDefault()
                          ?? current
                              .Where(id => !claimed.Contains(id)
                                           && tracksPerAlbum[id] == members.Count(t => t.AlbumId == id))
                              .OrderByDescending(id => members.Count(t => t.AlbumId == id))
                              .ThenBy(id => albums[id].CreatedAt).ThenBy(id => id)
                              .Select(id => (Guid?)id).FirstOrDefault();
            var oldest = current.Select(id => albums[id].CreatedAt).DefaultIfEmpty(DateTime.UtcNow).Min();
            if (albumId is { } existing)
            {
                oldest = oldest < albums[existing].CreatedAt ? oldest : albums[existing].CreatedAt;
            }
            else
            {
                var source = albums[current.OrderByDescending(id => members.Count(t => t.AlbumId == id)).ThenBy(id => id).First()];
                var oldId = OldIdOr(r => r.GroupKey == join.GroupKey && r.Name == join.Name);
                var album = NewAlbum(oldId, join.Name, join.Year, join.DiscTotal, join.TrackTotal, join.GroupKey,
                    join.AlbumArtistTag, join.IsCompilation, source, oldest);
                newAlbums.Add(album);
                albumId = album.Id;
            }
            claimed.Add(albumId.Value);
            updates.Add((albumId.Value, join, oldest));
            foreach (var id in memberIds)
                target[id] = albumId.Value;
            if (members.Any(t => t.AlbumId != albumId))
            {
                joinedCount++;
                logger.LogInformation("Joined {Count} albums into {Album}", members.Select(PieceOf).Distinct().Count(), join.Name);
            }
        }

        // Every other track: on the album its own tags make. Only tracks on a joined album can be elsewhere.
        var ownAlbums = new Dictionary<OwnKey, Guid>();
        foreach (var a in albums.Values.Where(a => !IsJoined(a.GroupKey)))
            ownAlbums.TryAdd(new OwnKey(a.Name, a.ReleaseYear, a.DiscTotal, a.TrackTotal, a.GroupKey), a.Id);
        var splitFrom = new HashSet<Guid>();
        foreach (var track in tracks.Where(t => !target.ContainsKey(t.TrackId)))
        {
            if (!albums.TryGetValue(track.AlbumId, out var now) || !IsJoined(now.GroupKey))
                continue;
            var key = new OwnKey(track.AlbumName, track.Year, track.DiscTotal, track.TrackTotal, track.GroupKey);
            if (!ownAlbums.TryGetValue(key, out var albumId))
            {
                // Possibly another library's album of the same key, as GetAlbumBulk would find it
                albumId = await context.Albums
                    .Where(a => a.Name == key.Name && a.ReleaseYear == key.Year && a.DiscTotal == key.DiscTotal
                                && a.TrackTotal == key.TrackTotal && a.GroupKey == key.GroupKey)
                    .Select(a => a.Id).FirstOrDefaultAsync(cancellationToken);
                if (albumId == Guid.Empty)
                {
                    var oldId = OldIdOr(r => new OwnKey(r.Name, r.ReleaseYear, r.DiscTotal, r.TrackTotal, r.GroupKey) == key);
                    var album = NewAlbum(oldId, key.Name, key.Year, key.DiscTotal, key.TrackTotal, key.GroupKey,
                        track.AlbumArtistTag, track.IsCompilation, now, now.CreatedAt);
                    newAlbums.Add(album);
                    albumId = album.Id;
                }
                else
                {
                    // An album of this key is there already: the old ids of this key open it
                    repointed[key] = albumId;
                }
                ownAlbums[key] = albumId;
            }
            target[track.TrackId] = albumId;
            splitFrom.Add(now.Id);
        }
        foreach (var album in splitFrom)
            logger.LogInformation("Split {Album} into {Count} albums", albums[album].Name,
                tracks.Where(t => t.AlbumId == album).Select(t => target.GetValueOrDefault(t.TrackId, album)).Distinct().Count());

        var moves = tracks.Where(t => target.TryGetValue(t.TrackId, out var to) && to != t.AlbumId).ToList();
        var changedJoins = updates.Where(u => !SameAs(albums.GetValueOrDefault(u.AlbumId), u.Join, u.CreatedAt)).ToList();
        if (moves.Count == 0 && newAlbums.Count == 0 && changedJoins.Count == 0)
            return new AlbumJoinResult([], 0, 0);

        // All of it or none: a stop or a crash in between leaves no track half moved
        await using var transaction = context.Database.CurrentTransaction == null
            ? await context.Database.BeginTransactionAsync(CancellationToken.None)
            : null;
        context.Albums.AddRange(newAlbums);
        await context.SaveChangesAsync(CancellationToken.None);
        if (reused.Count > 0)
        {
            await context.AlbumRedirects.Where(r => reused.Contains(r.FromAlbumId))
                .ExecuteDeleteAsync(CancellationToken.None);
        }
        foreach (var (key, albumId) in repointed)
        {
            await context.AlbumRedirects
                .Where(r => r.Name == key.Name && r.ReleaseYear == key.Year && r.DiscTotal == key.DiscTotal
                            && r.TrackTotal == key.TrackTotal && r.GroupKey == key.GroupKey && r.FromAlbumId != albumId)
                .ExecuteUpdateAsync(set => set.SetProperty(r => r.ToAlbumId, albumId), CancellationToken.None);
        }
        foreach (var (albumId, join, createdAt) in changedJoins)
        {
            await context.Albums.Where(a => a.Id == albumId).ExecuteUpdateAsync(set => set
                .SetProperty(a => a.Name, join.Name)
                .SetProperty(a => a.GroupKey, join.GroupKey)
                .SetProperty(a => a.ReleaseYear, join.Year)
                .SetProperty(a => a.DiscTotal, join.DiscTotal)
                .SetProperty(a => a.TrackTotal, join.TrackTotal)
                .SetProperty(a => a.AlbumArtistTag, join.AlbumArtistTag)
                .SetProperty(a => a.IsCompilation, join.IsCompilation)
                .SetProperty(a => a.CreatedAt, createdAt), CancellationToken.None);
        }
        foreach (var group in moves.GroupBy(t => target[t.TrackId]))
        {
            var ids = group.Select(t => t.TrackId).ToList();
            await context.Tracks.Where(t => ids.Contains(t.Id))
                .ExecuteUpdateAsync(set => set.SetProperty(t => t.AlbumId, group.Key), CancellationToken.None);
        }

        // An album left empty: its favourites and artwork go where most of its tracks went
        var hasArtwork = albums.Values.Where(a => a.HasArtwork).Select(a => a.Id).ToHashSet();
        foreach (var source in moves.GroupBy(t => t.AlbumId).OrderBy(g => g.Key))
        {
            if (source.Count() != tracksPerAlbum[source.Key]
                || await context.Tracks.AnyAsync(t => t.AlbumId == source.Key, CancellationToken.None))
                continue;
            var to = source.GroupBy(t => target[t.TrackId]).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First().Key;
            // Apps keep album ids (downloads): the old id opens the album most of its tracks went to
            await AlbumRedirects.Add(context, source.Key, to);
            await context.FavoriteAlbums.IgnoreQueryFilters()
                .Where(f => f.AlbumId == source.Key
                            && !context.FavoriteAlbums.IgnoreQueryFilters().Any(o => o.AlbumId == to && o.UserId == f.UserId))
                .ExecuteUpdateAsync(set => set.SetProperty(f => f.AlbumId, to), CancellationToken.None);
            if (hasArtwork.Contains(source.Key) && !hasArtwork.Contains(to))
            {
                await context.Artworks.Where(a => a.AlbumId == source.Key)
                    .ExecuteUpdateAsync(set => set.SetProperty(a => a.AlbumId, to), CancellationToken.None);
                hasArtwork.Remove(source.Key);
                hasArtwork.Add(to);
            }
        }

        // A new album with no artwork: the next scan reads its files again and picks it (see UntilSaved)
        var bare = newAlbums.Select(a => a.Id).Where(id => !hasArtwork.Contains(id)).ToHashSet();
        var reread = moves.Where(t => bare.Contains(target[t.TrackId])).Select(t => t.TrackId).ToList();
        if (reread.Count > 0)
        {
            await context.AudioFiles.Where(f => context.Tracks.Any(t => t.AudioFileId == f.Id && reread.Contains(t.Id)))
                .ExecuteUpdateAsync(set => set.SetProperty(f => f.UpdatedAt, DateTime.MinValue), CancellationToken.None);
        }

        if (transaction != null)
            await transaction.CommitAsync(CancellationToken.None);
        context.ChangeTracker.Clear();

        var changed = moves.SelectMany(t => new[] { t.AlbumId, target[t.TrackId] })
            .Concat(changedJoins.Select(u => u.AlbumId))
            .ToHashSet();
        return new AlbumJoinResult(changed, joinedCount, splitFrom.Count);
    }

    /// <summary>The joined albums with tracks in this library.</summary>
    public static Task<List<Guid>> JoinedAlbumsOf(CoralDbContext context, MusicLibrary library, CancellationToken cancellationToken) =>
        context.Albums.AsNoTracking()
            .Where(a => a.GroupKey != null && a.GroupKey.StartsWith(AlbumIdentity.JoinPrefix)
                        && a.Tracks.Any(t => t.AudioFile.LibraryId == library.Id))
            .Select(a => a.Id)
            .ToListAsync(cancellationToken);

    /// <summary>
    /// For a track scanned before OwnAlbumTagged was kept: an album named after its folder with no album artist tag
    /// and no track number is an untagged file's (as StoredSiblings reads it). A numbered track counts as tagged, so an
    /// iTunes album folder named exactly as its album still joins.
    /// </summary>
    private static bool Tagged(string path, string albumName, string? albumArtistTag, int? trackNumber) =>
        trackNumber is > 0 || albumArtistTag != null || albumName != System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(path));

    private static bool IsJoined(string? groupKey) => groupKey?.StartsWith(AlbumIdentity.JoinPrefix) == true;

    private static bool SameAs(AlbumRow? album, AlbumJoin join, DateTime createdAt) =>
        album != null && album.Name == join.Name && album.GroupKey == join.GroupKey && album.ReleaseYear == join.Year
        && album.DiscTotal == join.DiscTotal && album.TrackTotal == join.TrackTotal
        && album.AlbumArtistTag == join.AlbumArtistTag && album.IsCompilation == join.IsCompilation
        && album.CreatedAt == createdAt;

    private static Album NewAlbum(Guid id, string name, int? year, int? discTotal, int? trackTotal, string? groupKey,
        string? albumArtistTag, bool isCompilation, AlbumRow like, DateTime createdAt) => new()
    {
        Id = id,
        Name = name,
        ReleaseYear = year,
        DiscTotal = discTotal,
        TrackTotal = trackTotal,
        GroupKey = groupKey,
        AlbumArtistTag = albumArtistTag,
        IsCompilation = isCompilation,
        LabelId = like.LabelId,
        CatalogNumber = like.CatalogNumber,
        SearchText = name.ToLowerInvariant(),
        CreatedAt = createdAt,
        UpdatedAt = DateTime.UtcNow,
    };
}
