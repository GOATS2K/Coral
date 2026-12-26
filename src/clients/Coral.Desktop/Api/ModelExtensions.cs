namespace Coral.Desktop.Api;

/// <summary>What the views compute from the API's models (ported from the iOS Models.swift).</summary>
public static class ModelExtensions
{
    /// <summary>The main artists (or everyone, when none is marked main): "DJ Marky, Pola & Bryson".</summary>
    public static string ArtistLine(IEnumerable<string> names)
    {
        var list = names.ToList();
        return list.Count switch
        {
            0 => "",
            1 => list[0],
            _ => string.Join(", ", list.Take(list.Count - 1)) + " & " + list[^1],
        };
    }

    /// <summary>"Artist · 2023": the parts with a dot between, without the empty ones.</summary>
    public static string DotLine(params string[] parts) => string.Join(" · ", parts.Where(p => p.Length > 0));

    /// <summary>"Artist · 2023", or only the one it has.</summary>
    public static string ArtistAndYear(this SimpleAlbumDto a) => DotLine(a.ArtistLine(), a.ReleaseYear > 0 ? $"{a.ReleaseYear}" : "");

    /// <summary>The year a release sorts by: a date that can't exist leaves ReleaseYear 0, and ReleaseDate has the year.</summary>
    private static int SortYear(SimpleAlbumDto a) =>
        a.ReleaseYear > 0 ? a.ReleaseYear : a.ReleaseDate is { Length: >= 4 } d && int.TryParse(d[..4], out var year) ? year : 0;

    /// <summary>In a year, the full dates first ("2021-05-14", then "2021-05", then "2021").</summary>
    private static int DatePrecision(SimpleAlbumDto a) => a.ReleaseDate?.Length ?? 0;

    /// <summary>Releases newest first: by year, then by date, the full dates first. Add the name (or more) with ThenBy.</summary>
    public static IOrderedEnumerable<SimpleAlbumDto> NewestFirst(this IEnumerable<SimpleAlbumDto> releases) =>
        releases.OrderByDescending(SortYear).ThenByDescending(DatePrecision).ThenByDescending(a => a.ReleaseDate, StringComparer.Ordinal);

    /// <summary>The same as <see cref="NewestFirst"/> after an earlier key (the artist).</summary>
    public static IOrderedEnumerable<SimpleAlbumDto> ThenNewestFirst(this IOrderedEnumerable<SimpleAlbumDto> releases) =>
        releases.ThenByDescending(SortYear).ThenByDescending(DatePrecision).ThenByDescending(a => a.ReleaseDate, StringComparer.Ordinal);

    /// <summary>Releases oldest first: by year, then by date, the full dates first.</summary>
    public static IOrderedEnumerable<SimpleAlbumDto> OldestFirst(this IEnumerable<SimpleAlbumDto> releases) =>
        releases.OrderBy(SortYear).ThenByDescending(DatePrecision).ThenBy(a => a.ReleaseDate, StringComparer.Ordinal);

    public static string ArtistLine(this SimpleTrackDto t) => TrackArtists(t.Artists);

    public static string ArtistLine(this TrackDto t) => TrackArtists(t.Artists);

    // MARK: A mix's tunes

    public static bool HasName(this MixTuneDto t) => !string.IsNullOrEmpty(t.Title);
    public static string Name(this MixTuneDto t) => t.Track?.Title ?? (t.HasName() ? t.Title! : "ID - ID");
    public static string By(this MixTuneDto t) => t.Track?.ArtistLine() ?? t.Artist ?? "";

    /// <summary>The tune at a position. One played over it ("w/") doesn't take its place.</summary>
    public static MixTuneDto? TuneAt(this MixDto mix, double position) => mix.Tunes.LastOrDefault(t => !t.Over && t.Start <= position);

    /// <summary>Where the tunes begin. One played over another ("w/") is no step of its own.</summary>
    public static List<int> Starts(this MixDto mix) => mix.Tunes.Where(t => !t.Over).Select(t => t.Start).ToList();

    /// <summary>A time in a tracklist: 04:15, and 1:04:15 past the hour.</summary>
    public static string Clock(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, Math.Floor(seconds)));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes:00}:{t.Seconds:00}";
    }

    private static string TrackArtists(IReadOnlyList<ArtistWithRoleDto> artists)
    {
        var main = artists.Where(a => a.Role == ArtistRole.Main).ToList();
        return ArtistLine((main.Count > 0 ? main : artists).Select(a => a.Name));
    }

    /// <summary>"Various Artists" isn't an artist; nothing offers or opens it.</summary>
    public static bool IsVariousArtists(this SimpleArtistDto a) => string.Equals(a.Name.Trim(), "Various Artists", StringComparison.OrdinalIgnoreCase);

    public static bool IsVariousArtists(this ArtistWithRoleDto a) => string.Equals(a.Name.Trim(), "Various Artists", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// As on web: a compilation is type Compilation or has more than 3 album artists. It reads
    /// "Various Artists", its artist line isn't a link and its album menu has no Go to artist.
    /// </summary>
    public static bool IsCompilation(AlbumType? type, int albumArtists) => type == AlbumType.Compilation || albumArtists > 3;

    public static bool IsCompilation(this SimpleAlbumDto a) => IsCompilation(a.Type, a.Artists.Count);

    public static bool IsCompilation(this AlbumDto a) => IsCompilation(a.Type, a.Artists.Count);

    /// <summary>Compilations read "Various Artists"; otherwise the album's artists.</summary>
    public static string ArtistLine(this SimpleAlbumDto a) =>
        a.IsCompilation() ? "Various Artists" : ArtistLine(a.Artists.Select(x => x.Name));

    public static string ArtistLine(this AlbumDto a) =>
        a.IsCompilation() ? "Various Artists" : ArtistLine(a.Artists.Select(x => x.Name));

    public static SimpleAlbumDto Simple(this AlbumDto a) => new()
    {
        Id = a.Id, Name = a.Name, Artists = a.Artists, Type = a.Type, ReleaseYear = a.ReleaseYear,
        Artworks = a.Artworks, CreatedAt = a.CreatedAt, Favorited = a.Favorited, TrackCount = a.TrackCount,
    };

    /// <summary>Search returns full TrackDtos; the lists show every track as a SimpleTrackDto.</summary>
    public static SimpleTrackDto Simple(this TrackDto t) => new()
    {
        Id = t.Id, Title = t.Title, DurationInSeconds = t.DurationInSeconds, TrackNumber = t.TrackNumber,
        DiscNumber = t.DiscNumber, SortIndex = t.SortIndex, Album = new SimpleTrackAlbumDto { Id = t.Album.Id, Name = t.Album.Name },
        Artists = t.Artists, Genre = t.Genre, Genres = t.Genres, Favorited = t.Favorited, Format = t.Format,
        Key = t.Key, Bpm = t.Bpm, BpmSource = t.BpmSource, Mood = t.Mood, Valence = t.Valence, Energy = t.Energy,
    };

    /// <summary>"EP · 2021", "Album · 2019".</summary>
    public static string TypeAndYear(this SimpleAlbumDto a)
    {
        var type = a.Type switch
        {
            AlbumType.EP => "EP",
            AlbumType.MiniAlbum => "EP", // as iOS typeLabel: mini albums sit under EPs
            AlbumType.Single => "Single",
            AlbumType.Compilation => "Compilation",
            _ => "Album",
        };
        return a.ReleaseYear > 0 ? $"{type} · {a.ReleaseYear}" : type;
    }

    /// <summary>"4:14", or "1:02:03" past an hour; <paramref name="hours"/> gives "0:04:14" (a long track's clock).</summary>
    public static string Time(double seconds, bool hours = false)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, Math.Floor(seconds)));
        return t.TotalHours >= 1 || hours ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }

    /// <summary>
    /// A total length: "24 sec" under a minute, "39 min" under an hour, else
    /// "1 h 15 min" or "2 h"; minutes round down. Never "0 min" or "2 h 0 min".
    /// </summary>
    public static string Length(int totalSeconds)
    {
        if (totalSeconds < 60) return $"{Math.Max(totalSeconds, 0)} sec";
        var minutes = totalSeconds / 60;
        if (minutes < 60) return $"{minutes} min";
        return minutes % 60 == 0 ? $"{minutes / 60} h" : $"{minutes / 60} h {minutes % 60} min";
    }

    /// <summary>A track that isn't in Coral now, for a row: its name and length, and nothing to play.</summary>
    public static SimpleTrackDto AsTrack(this GonePlaylistTrackDto g) => new()
    {
        Id = g.TrackId, Title = g.Title, DurationInSeconds = g.DurationInSeconds, TrackNumber = 0, DiscNumber = 0, Favorited = false,
        Album = new SimpleTrackAlbumDto { Id = Guid.Empty, Name = "" }, Artists = [], Genres = [], Format = new AudioFormatDto { SampleRate = 0, Bitrate = 0 },
    };

    public static string Count(int n, string one) => n == 1 ? $"1 {one}" : $"{n:N0} {one}s";

    public static string FoundSoFar(this MixProgressDto p) => $"{Count(p.Found, "track")} found so far.";
    public static string Searched(this MixProgressDto p) => $"{p.Percent}% of the mix searched.";
}

/// <summary>More like this rules, as the iOS app ranks them.</summary>
public static class Recommend
{
    private static string Key(SimpleTrackDto t) => t.Title.Trim().ToLowerInvariant() + "|" + t.ArtistLine().ToLowerInvariant();

    /// <summary>A track's recommendations without the track itself, anything from its album, or the same title by the same artists twice.</summary>
    public static IReadOnlyList<SimpleTrackDto> MoreLikeThis(IEnumerable<SimpleTrackDto> recs, SimpleTrackDto current)
    {
        var seen = new HashSet<string>();
        return recs.Where(t => t.Id != current.Id && t.Album.Id != current.Album.Id && seen.Add(Key(t))).ToList();
    }

    /// <summary>The tracks two or more lists share, most shared first (unless there is one list or nothing is shared).</summary>
    public static IReadOnlyList<SimpleTrackDto> Shared(IReadOnlyList<IReadOnlyList<SimpleTrackDto>> lists) => Ranked(lists, sharedOnly: true);

    /// <summary>Every list's tracks: by how many lists have one, then by summed rank.</summary>
    public static IReadOnlyList<SimpleTrackDto> Ranked(IReadOnlyList<IReadOnlyList<SimpleTrackDto>> lists, bool sharedOnly = false)
    {
        var stats = new Dictionary<Guid, TrackStat>();
        foreach (var list in lists)
            for (var i = 0; i < list.Count; i++)
            {
                var t = list[i];
                stats[t.Id] = stats.TryGetValue(t.Id, out var s) ? s with { Count = s.Count + 1, Rank = s.Rank + i } : new TrackStat(t, 1, i);
            }
        var all = stats.Values.ToList();
        if (sharedOnly && lists.Count(l => l.Count > 0) > 1 && all.Any(s => s.Count > 1)) all = all.Where(s => s.Count > 1).ToList();
        var seen = new HashSet<string>();
        return all.OrderByDescending(s => s.Count).ThenBy(s => s.Rank).ThenBy(s => s.Track.Id)
            .Select(s => s.Track).Where(t => seen.Add(Key(t))).ToList();
    }

    private sealed record TrackStat(SimpleTrackDto Track, int Count, int Rank);

    /// <summary>
    /// Album order: disc, then track number; an untagged track (0) uses its index in the album.
    /// Servers since b3c97a9 send it as sortIndex; older servers don’t, so this sorts the same way itself.
    /// Queues built from an album use the same order.
    /// </summary>
    public static IReadOnlyList<SimpleTrackDto> AlbumOrder(this IEnumerable<SimpleTrackDto> tracks)
    {
        var list = tracks.ToList();
        if (list.All(t => t.SortIndex is not null)) return list.OrderBy(t => t.SortIndex).ToList();
        return list.Select((track, index) => new { track, index })
            .OrderBy(x => Math.Max(x.track.DiscNumber, 1)) // no disc tag (0) counts as disc 1, as on the server
            .ThenBy(x => x.track.TrackNumber > 0 ? x.track.TrackNumber : x.index + 1)
            .ThenBy(x => x.index)
            .Select(x => x.track)
            .ToList();
    }
}
