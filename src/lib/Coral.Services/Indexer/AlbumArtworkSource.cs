using ATL;

namespace Coral.Services.Indexer;

/// <summary>
/// Which picture an album shows. The tracks' own art comes first: the first track, in album order, with an embedded
/// picture. A loose image in the folder (cover.jpg and the like) is used only when no track has art, and only for a
/// folder that holds one album: in a folder of single files (Downloads) it belongs to none of them.
/// </summary>
public static class AlbumArtworkSource
{
    public static readonly string[] ImageExtensions = [".jpg", ".jpeg", ".png", ".webp"];

    // Tried in this order, then any other image by name, so the choice doesn't depend on directory listing order
    private static readonly string[] PreferredNames = ["cover", "folder", "front", "album"];

    /// <summary>The track's front cover if it has one, else its first picture; null when it has none.</summary>
    public static PictureInfo? Picture(Track track)
    {
        // ATL reads the pictures when they are first asked for, and opens the file again to do so
        var pictures = track.EmbeddedPictures;
        AtlFile.Release(track);
        return pictures
            .OrderBy(p => p.PicType == PictureInfo.PIC_TYPE.Front ? 0 : 1)
            .FirstOrDefault(p => p.PictureData is { Length: > 0 });
    }

    /// <summary>The tracks, in the order given, with a picture of their own.</summary>
    public static IEnumerable<Track> WithPicture(IEnumerable<Track> tracksInAlbumOrder) =>
        tracksInAlbumOrder.Where(t => Picture(t) != null);

    public static bool IsImage(string path) => ImageExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    /// <summary>The folder's album image, if any: cover, folder, front or album first, then the rest by name.</summary>
    public static string? FolderImage(string? directory)
    {
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
            return null;

        return Directory.EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly)
            .Where(IsImage)
            .OrderBy(f => Rank(Path.GetFileNameWithoutExtension(f)))
            .ThenBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
    }

    private static int Rank(string name)
    {
        var index = Array.IndexOf(PreferredNames, name.ToLowerInvariant());
        return index < 0 ? PreferredNames.Length : index;
    }
}
