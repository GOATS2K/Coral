using System.Security.Cryptography;
using Coral.Database.Models;
using Coral.Services.Helpers;

namespace Coral.Services.Indexer;

/// <summary>The albums of one folder's loose files (see <see cref="LooseFiles.Plan"/>).</summary>
/// <param name="OwnAlbum">The paths of the files that are an album of their own, with their own picture.</param>
/// <param name="UnknownAlbum">The paths of the files that go to the Unknown Album of their artist.</param>
/// <param name="FolderAlbumKeepsPicture">The folder album (the other loose files, named after the folder) takes its
/// tracks' picture. Else it shows the folder's image, or none.</param>
public record LoosePlan(IReadOnlySet<string> OwnAlbum, IReadOnlySet<string> UnknownAlbum, bool FolderAlbumKeepsPicture);

/// <summary>
/// Loose files: files without an album tag (mixes, dubs, downloads), once a release in their folder has not adopted
/// them (<see cref="IndexerService.AdoptUntaggedFiles"/>). When two or more all have the same picture, they belong
/// together: one album named after the folder, with that picture. Else a file with a picture is an album of its own,
/// named by its title. The rest is one album named after the folder that shows no track's picture, or, when the music
/// folder is set to it, the <see cref="Indexer.UnknownAlbum"/> of each artist. A single file with a picture is named
/// after its folder or, with Unknown Album, is an album of its own.
/// </summary>
public static class LooseFiles
{
    public static bool IsLoose(ATL.Track track) => string.IsNullOrWhiteSpace(track.Album);

    /// <summary>
    /// The plan for the loose files of one folder: all of them, read now. A file whose picture doesn't decode
    /// completely counts as one without a picture.
    /// </summary>
    /// <param name="looseFiles">The folder's loose files.</param>
    /// <param name="albumsWithoutName">The music folder's choice.</param>
    /// <param name="decodesCompletely">Whether a picture's bytes decode completely (ArtworkImage.DecodesCompletely).</param>
    public static LoosePlan Plan(IReadOnlyList<ATL.Track> looseFiles, AlbumsWithoutName albumsWithoutName,
        Func<byte[], bool> decodesCompletely)
    {
        var pictures = looseFiles
            .Select(t => new { t.Path, Picture = UsablePicture(t, decodesCompletely) })
            .ToList();
        var unknown = albumsWithoutName == AlbumsWithoutName.UnknownAlbum;
        var samePicture = pictures.All(p => p.Picture != null) && pictures.Select(p => p.Picture).Distinct().Count() <= 1;
        if (samePicture && !(unknown && pictures.Count == 1))
            return new LoosePlan(new HashSet<string>(), new HashSet<string>(), FolderAlbumKeepsPicture: true);
        return new LoosePlan(
            Paths(withPicture: true),
            unknown ? Paths(withPicture: false) : new HashSet<string>(),
            FolderAlbumKeepsPicture: false);

        HashSet<string> Paths(bool withPicture) => pictures
            .Where(p => (p.Picture != null) == withPicture).Select(p => p.Path).ToHashSet(StringComparer.Ordinal);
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
