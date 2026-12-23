using Coral.Desktop.Api;
using Coral.Desktop.Services;

namespace Coral.Desktop.ViewModels;

/// <summary>
/// Recent searches (iOS RecentSearches): what was opened from search, newest first, ten at most. Kept in prefs.json
/// per server and user, so another user never sees them. Used on the UI thread only; each change swaps the whole
/// list in the preferences record and saves it.
/// </summary>
public sealed class RecentSearches(ShellViewModel shell)
{
    public const int Limit = 10;

    /// <summary>The server and user the list belongs to (the hash the API cache uses); null when signed out.</summary>
    public string? Key => shell.Api is { } api && shell.Username.Length > 0 ? ShellViewModel.Hash($"{api.Base}\n{shell.Username}") : null;

    public IReadOnlyList<RecentSearch> Items =>
        Key is { } key && shell.Prefs.RecentSearches?.TryGetValue(key, out var items) == true ? items : [];

    /// <summary>Adds an item at the top; one already in the list moves there.</summary>
    public void Add(RecentSearch item) =>
        Save([item, .. Items.Where(i => !Same(i, item))]);

    public void Remove(RecentSearch item) => Save(Items.Where(i => !Same(i, item)).ToList());

    public void Clear() => Save([]);

    public static RecentSearch Artist(Guid id, string name) => new(RecentSearchKind.Artist, id, name, "Artist");

    public static RecentSearch Album(SimpleAlbumDto a) => new(RecentSearchKind.Album, a.Id, a.Name, ModelExtensions.DotLine("Album", a.ArtistLine()), a.Id, Album: a);

    public static RecentSearch Track(SimpleTrackDto t) => new(RecentSearchKind.Track, t.Id, t.Title, $"Track · {t.ArtistLine()}", t.Album.Id, t);

    private static bool Same(RecentSearch a, RecentSearch b) => a.Kind == b.Kind && a.Id == b.Id;

    private void Save(IReadOnlyList<RecentSearch> items)
    {
        if (Key is not { } key) return;
        var all = new Dictionary<string, IReadOnlyList<RecentSearch>>(shell.Prefs.RecentSearches ?? new Dictionary<string, IReadOnlyList<RecentSearch>>());
        if (items.Count == 0) all.Remove(key);
        else all[key] = items.Take(Limit).ToList();
        shell.SavePrefs(shell.Prefs with { RecentSearches = all });
    }
}
