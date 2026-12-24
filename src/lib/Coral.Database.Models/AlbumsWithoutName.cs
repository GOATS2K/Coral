namespace Coral.Database.Models;

/// <summary>How a music folder's files without an album name are grouped into albums.</summary>
public enum AlbumsWithoutName
{
    /// <summary>An album named after the folder the files are in.</summary>
    FolderName,
    /// <summary>One "Unknown Album" for each artist, in all of Coral.</summary>
    UnknownAlbum,
}
