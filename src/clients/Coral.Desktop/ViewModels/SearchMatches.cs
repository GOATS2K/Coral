using Coral.Desktop.Api;

namespace Coral.Desktop.ViewModels;

/// <summary>One match: a track, an album or an artist.</summary>
public sealed record SearchMatch(Guid Id, SimpleTrackDto? Track = null, SimpleAlbumDto? Album = null, SimpleArtistDto? Artist = null)
{
    public static SearchMatch Of(SimpleTrackDto t) => new(t.Id, Track: t);
    public static SearchMatch Of(SimpleAlbumDto a) => new(a.Id, Album: a);
    public static SearchMatch Of(SimpleArtistDto a) => new(a.Id, Artist: a);

    /// <summary>One type's matches in an answer.</summary>
    public static IReadOnlyList<SearchMatch> From(SearchResult r, SearchType type) => type switch
    {
        SearchType.Tracks => r.Tracks.Select(t => Of(t.Simple())).ToList(),
        SearchType.Albums => r.Albums.Select(Of).ToList(),
        _ => r.Artists.Select(Of).ToList(),
    };

    /// <summary>How many matches of a type there are in all.</summary>
    public static int Total(SearchResult r, SearchType type) => type switch
    {
        SearchType.Tracks => Math.Max(r.TotalTracks, r.Tracks.Count),
        SearchType.Albums => Math.Max(r.TotalAlbums, r.Albums.Count),
        _ => Math.Max(r.TotalArtists, r.Artists.Count),
    };
}

/// <summary>
/// The matches of one search text and type: a place for each from the start, so the scroll bar is the whole list's, and
/// 200 at a time from the server as their rows show. A new search makes a new one, so an answer for an older text has
/// nowhere to go. A local list (Downloaded only, or offline) has all its matches and asks for nothing.
/// </summary>
public sealed class SearchMatches
{
    /// <summary>The most the server gives in one answer.</summary>
    public const int PageSize = 200;

    private readonly SearchMatch?[] _items;
    private readonly HashSet<int> _asked = [];
    private readonly HashSet<int> _loaded = [];

    private SearchMatches(string query, SearchType type, SearchMatch?[] items, bool local)
    {
        Query = query;
        Type = type;
        _items = items;
        Local = local;
    }

    public string Query { get; }
    public SearchType Type { get; }
    /// <summary>The list on this computer: a row's number is no place in the server's results.</summary>
    public bool Local { get; }
    public int Count => _items.Length;
    /// <summary>Null where nothing has loaded yet.</summary>
    public SearchMatch? this[int i] => _items[i];

    public static SearchMatches Here(string query, SearchType type, IEnumerable<SearchMatch> items) => new(query, type, [.. items], local: true);

    /// <param name="first">The first page.</param>
    /// <param name="old">The list shown until now for the same search: its later rows stay until their page loads again.</param>
    public static SearchMatches FromServer(string query, SearchType type, SearchResult first, SearchMatches? old = null)
    {
        var items = new SearchMatch?[SearchMatch.Total(first, type)];
        if (old is not null) Array.Copy(old._items, items, Math.Min(items.Length, old.Count));
        var matches = new SearchMatches(query, type, items, local: false);
        matches._asked.Add(0);
        matches.Fill(0, SearchMatch.From(first, type));
        return matches;
    }

    /// <summary>The rows that have loaded, as a list of its own (the server went away).</summary>
    public SearchMatches OnlyLoaded() => Here(Query, Type, _items.OfType<SearchMatch>().DistinctBy(m => m.Id));

    /// <summary>The page to ask for when this row shows, or null when it is here or on its way.</summary>
    public int? PageFor(int row) => !Local && row >= 0 && row < Count && _asked.Add(row / PageSize) ? row / PageSize : null;

    /// <summary>A page's answer. Returns how many rows it filled.</summary>
    public int Fill(int page, IReadOnlyList<SearchMatch> matches)
    {
        var from = page * PageSize;
        var n = Math.Min(matches.Count, Count - from);
        for (var i = 0; i < n; i++) _items[from + i] = matches[i];
        _loaded.Add(page);
        return n;
    }

    /// <summary>A page that failed: shown again, it is asked for again.</summary>
    public void Failed(int page) => _asked.Remove(page);

    /// <summary>The tracks from one row to another (not included), or null when one of them hasn't loaded.</summary>
    public IReadOnlyList<SimpleTrackDto>? Tracks(int from, int to)
    {
        if (!Local)
            for (var page = from / PageSize; page * PageSize < to; page++)
                if (!_loaded.Contains(page)) return null;
        var tracks = _items[from..to].Select(m => m?.Track).OfType<SimpleTrackDto>().ToList();
        return tracks.Count == to - from ? tracks : null;
    }
}
