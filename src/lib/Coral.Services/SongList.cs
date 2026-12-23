namespace Coral.Services;

/// <summary>
/// Songs, each once, whatever release they are on. Two tracks are the same song when they have the same title and a main
/// artist in common, ignoring case: a compilation often credits the remixer too ("Amy Steele & Lenzman").
/// </summary>
internal sealed class SongList
{
    private readonly Dictionary<string, HashSet<string>> _artistsByTitle = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Adds the song. False when it is in the list already.</summary>
    public bool TryAdd(string title, IEnumerable<string> mainArtists)
    {
        // No artist counts as one, so two tracks without any are still compared by title.
        var artists = mainArtists.DefaultIfEmpty("").ToList();
        if (!_artistsByTitle.TryGetValue(title.Trim(), out var known))
        {
            _artistsByTitle[title.Trim()] = new HashSet<string>(artists, StringComparer.OrdinalIgnoreCase);
            return true;
        }

        var isNew = !known.Overlaps(artists);
        known.UnionWith(artists);
        return isNew;
    }
}
