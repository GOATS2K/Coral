namespace Coral.Services.Indexer;

/// <summary>
/// The album of loose files (<see cref="LooseFiles"/>) in a music folder set to
/// <see cref="Database.Models.AlbumsWithoutName.UnknownAlbum"/>: one for each artist, in all of Coral. Its tracks come
/// from many folders and years, so it has no year, totals, label or catalogue number, and never a cover.
/// </summary>
public static class UnknownAlbum
{
    public const string Name = "Unknown Album";
    public const string KeyPrefix = "unknown:";

    /// <summary>
    /// Who the file's Unknown Album is by: its album artist, else its artist, without a "feat." part, as the artist
    /// name rules credit it. "Ana &amp; Bo" and "Bo &amp; Ana" are the same two artists. "Various Artists" names nobody,
    /// so it counts as no artist. Without any: "Unknown Artist".
    /// </summary>
    public static string Artist(string? albumArtistTag, string? artistTag, ArtistNameRules rules)
    {
        var named = new[] { albumArtistTag, artistTag }
            .Where(tag => !string.IsNullOrWhiteSpace(tag) && !AlbumIdentity.IsVariousArtists(tag))
            .Select(tag => ArtistCredits.MainPart(tag!.Trim()))
            .FirstOrDefault(tag => tag.Length > 0);
        // Without a name, SplitNames gives "Unknown Artist"
        return string.Join(" & ", ArtistCredits.SplitNames(named ?? "", rules).Order(StringComparer.Ordinal));
    }

    /// <summary>The album's group key: its artist, and no folder, so two music folders share it.</summary>
    public static string GroupKey(string artist) => KeyPrefix + artist;

    public static bool Is(string? groupKey) => groupKey?.StartsWith(KeyPrefix, StringComparison.Ordinal) == true;
}
