using System.Text.RegularExpressions;
using Coral.Services.Helpers;

namespace Coral.Services.Indexer;

/// <summary>
/// What makes tracks one album: its name (with year and totals, as before) plus a group key, so two artists'
/// "Greatest Hits" stay apart. The key, in order of preference:
/// <list type="bullet">
/// <item>the album artist tag ("aa:"), which is also who the album is by;</item>
/// <item>a compilation without one: "Various Artists";</item>
/// <item>else the album's folder ("dir:"), so a folder's album stays whole even when its tracks are by different
/// artists, tagged with an album name or not (named after the folder then: a folder of untagged bootlegs is one
/// album). Disc folders like "CD1" count as their parent.</item>
/// </list>
/// </summary>
public static partial class AlbumIdentity
{
    public const string VariousArtists = "Various Artists";

    // Where taggers keep the compilation flag: ID3 (TCMP), Vorbis/FLAC (COMPILATION), MP4 (cpil)
    private static readonly string[] CompilationFields = ["TCMP", "COMPILATION", "cpil", "itunescompilation"];

    [GeneratedRegex(@"^(cd|disc|disk)\s*(\d+)$", RegexOptions.IgnoreCase)]
    private static partial Regex DiscFolder();

    public static bool IsCompilation(ATL.Track track) =>
        IsVariousArtists(track.AlbumArtist)
        || track.AdditionalFields.Any(f =>
            CompilationFields.Contains(f.Key, StringComparer.OrdinalIgnoreCase) && f.Value.Trim() is "1" or "true" or "True");

    public static bool IsVariousArtists(string? name) =>
        name?.Trim().ToLowerInvariant() is "various artists" or "various" or "va";

    /// <summary>Who the album is by, as written: its album artist tag, or "Various Artists" for an untagged
    /// compilation. Null when the tracks' own main artists stand in for it.</summary>
    public static string? AlbumArtistName(ATL.Track track)
    {
        if (!string.IsNullOrWhiteSpace(track.AlbumArtist))
            return IsVariousArtists(track.AlbumArtist) ? VariousArtists : TextSanitizer.SanitizeForUtf8(track.AlbumArtist.Trim());
        return IsCompilation(track) ? VariousArtists : null;
    }

    public static string GroupKey(ATL.Track track)
    {
        if (AlbumArtistName(track) is { } albumArtist)
            return "aa:" + Normalize(albumArtist);
        return "dir:" + Normalize(AlbumDirectory(track.Path));
    }

    /// <summary>The same key for an album already in the database, from what it stored (see AlbumGroupingUpgrade).</summary>
    public static string GroupKey(string? albumArtistTag, string? firstTrackPath)
    {
        if (!string.IsNullOrWhiteSpace(albumArtistTag))
            return "aa:" + Normalize(IsVariousArtists(albumArtistTag) ? VariousArtists : albumArtistTag.Trim());
        return "dir:" + Normalize(firstTrackPath == null ? "" : AlbumDirectory(firstTrackPath));
    }

    /// <summary>The folder an album lives in: a disc folder (CD1, Disc 2) counts as its parent.</summary>
    public static string AlbumDirectory(string trackPath)
    {
        var directory = Path.GetDirectoryName(trackPath) ?? "";
        return DiscFolder().IsMatch(Path.GetFileName(directory)) ? Path.GetDirectoryName(directory) ?? directory : directory;
    }

    /// <summary>The disc a disc folder (CD2, Disc 2) names; null for any other folder.</summary>
    public static int? DiscFolderNumber(string directory) =>
        DiscFolder().Match(Path.GetFileName(directory.TrimEnd(Path.DirectorySeparatorChar))) is { Success: true } match
            ? int.Parse(match.Groups[2].Value)
            : null;

    private static string Normalize(string? value) =>
        TextSanitizer.SanitizeForUtf8(value?.Trim().ToLowerInvariant()) ?? "";
}
