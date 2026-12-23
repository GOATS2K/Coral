using System.Security.Cryptography;
using Coral.Services.Helpers;

namespace Coral.Services.Indexer;

/// <summary>Which loose files of one folder get an album of their own (see <see cref="LooseFiles.Plan"/>).</summary>
/// <param name="OwnAlbum">The paths of the files that are an album of their own, with their own picture.</param>
/// <param name="FolderAlbumKeepsPicture">The folder album (the other loose files, named after the folder) takes its
/// tracks' picture, as before. Else it shows the folder's image, or none.</param>
public record LoosePlan(IReadOnlySet<string> OwnAlbum, bool FolderAlbumKeepsPicture);

/// <summary>
/// Loose files: files without an album tag (mixes, dubs, downloads), once a release in their folder has not adopted
/// them (<see cref="IndexerService.AdoptUntaggedFiles"/>). They are one album named after the folder. A picture one of
/// them has is not the picture of the others, so a loose file with its own picture is an album of its own, named by
/// its title, and the folder album shows no track's picture. When they all have the same picture, nothing changes.
/// </summary>
public static class LooseFiles
{
    public static bool IsLoose(ATL.Track track) => string.IsNullOrWhiteSpace(track.Album);

    /// <summary>
    /// The plan for the loose files of one folder: all of them, read now. A file whose picture doesn't decode
    /// completely counts as one without a picture.
    /// </summary>
    /// <param name="looseFiles">The folder's loose files.</param>
    /// <param name="decodesCompletely">Whether a picture's bytes decode completely (ArtworkImage.DecodesCompletely).</param>
    public static LoosePlan Plan(IReadOnlyList<ATL.Track> looseFiles, Func<byte[], bool> decodesCompletely)
    {
        var pictures = looseFiles
            .Select(t => new { t.Path, Picture = UsablePicture(t, decodesCompletely) })
            .ToList();
        if (pictures.All(p => p.Picture != null) && pictures.Select(p => p.Picture).Distinct().Count() <= 1)
            return new LoosePlan(new HashSet<string>(), FolderAlbumKeepsPicture: true);
        return new LoosePlan(
            pictures.Where(p => p.Picture != null).Select(p => p.Path).ToHashSet(StringComparer.Ordinal),
            FolderAlbumKeepsPicture: false);
    }

    /// <summary>A SHA-256 of the file's picture (AlbumArtworkSource.Picture), null when it has none that decodes completely.</summary>
    private static string? UsablePicture(ATL.Track track, Func<byte[], bool> decodesCompletely)
    {
        var picture = AlbumArtworkSource.Picture(track)?.PictureData;
        if (picture == null || !decodesCompletely(picture))
            return null;
        return Convert.ToHexString(SHA256.HashData(picture));
    }

    /// <summary>The name of a loose file's own album: its title, else its file name without the extension.</summary>
    public static string AlbumName(ATL.Track track) =>
        TextSanitizer.SanitizeForUtf8(!string.IsNullOrWhiteSpace(track.Title)
            ? track.Title.Trim()
            : Path.GetFileNameWithoutExtension(track.Path))!;

    /// <summary>
    /// The group key of a loose file's own album: its path, so two loose "Intro" files (by one album artist, in one
    /// or two folders) never share an album.
    /// </summary>
    public static string GroupKey(string path) => "file:" + AlbumIdentity.Normalize(path);
}
