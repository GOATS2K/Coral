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
    public const string KeyPrefix = "file:";

    public static bool IsLoose(ATL.Track track) => string.IsNullOrWhiteSpace(track.Album);

    /// <summary>A loose file as the plan sees it.</summary>
    /// <param name="Picture">Which picture it has: the same text for the same picture. Null: none that decodes completely.</param>
    /// <param name="HasAudio">False: a stored file that holds no audio any more. A first scan would skip it, so it doesn't
    /// decide about the others. It goes with the files that have no picture, or with the folder's one album.</param>
    public record File(string Path, string? Picture, bool HasAudio = true);

    /// <summary>
    /// The plan for the loose files of one folder: all of them, read now. A file whose picture doesn't decode
    /// completely counts as one without a picture.
    /// </summary>
    /// <param name="files">The folder's loose files.</param>
    /// <param name="albumsWithoutName">The music folder's choice.</param>
    public static LoosePlan Plan(IReadOnlyList<File> files, AlbumsWithoutName albumsWithoutName)
    {
        var unknown = albumsWithoutName == AlbumsWithoutName.UnknownAlbum;
        var read = files.Where(f => f.HasAudio).ToList();
        var samePicture = read.Count > 0 && read.All(f => f.Picture != null) && read.Select(f => f.Picture).Distinct().Count() == 1;
        if (samePicture && !(unknown && read.Count == 1))
            return new LoosePlan(new HashSet<string>(), new HashSet<string>(), FolderAlbumKeepsPicture: true);
        var ownAlbum = Paths(read.Where(f => f.Picture != null));
        return new LoosePlan(
            ownAlbum,
            unknown ? Paths(files.Where(f => !ownAlbum.Contains(f.Path))) : new HashSet<string>(),
            FolderAlbumKeepsPicture: false);

        static HashSet<string> Paths(IEnumerable<File> of) => of.Select(f => f.Path).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>The file as read now, with its picture.</summary>
    public static File Read(ATL.Track track) => new(track.Path, UsablePicture(track, ArtworkImage.DecodesCompletely));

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
    public static string GroupKey(string path) => KeyPrefix + AlbumIdentity.Normalize(path);
}
