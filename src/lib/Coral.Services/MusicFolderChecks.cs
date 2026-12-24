using Coral.Database.Models;
using Coral.Services.Indexer;

namespace Coral.Services;

/// <summary>A folder to add to Coral.</summary>
public record NewMusicFolder(string Path, AlbumsWithoutName AlbumsWithoutName = AlbumsWithoutName.FolderName);

/// <summary>Why a folder can't be added.</summary>
public enum FolderProblemReason
{
    NotFound,
    CantOpen,
    AlreadyAdded,
    /// <summary>Inside a music folder, or inside another folder of the same call.</summary>
    InsideMusicFolder,
    ContainsMusicFolder,
    /// <summary>Twice in the same call.</summary>
    Repeated,
}

/// <param name="Path">The folder as the client spelled it.</param>
/// <param name="Message">The reason as a sentence, to show as it is.</param>
public record FolderProblem(string Path, FolderProblemReason Reason, string Message);

/// <summary>Whether folders can be added to Coral: one problem for each folder that can't.</summary>
public static class MusicFolderChecks
{
    public const string NotFound = "That folder doesn't exist on the server.";
    public const string CantOpen = "Coral can’t open this folder.";
    public const string AlreadyAdded = "That folder has already been added.";

    /// <summary>What the disk says. It can take long on a network drive.</summary>
    public static List<FolderProblem> OnDisk(IEnumerable<NewMusicFolder> folders) =>
        folders.Select(f => OpenProblem(f.Path)).OfType<FolderProblem>().ToList();

    /// <summary>Null when the folder exists and can be opened.</summary>
    public static FolderProblem? OpenProblem(string path)
    {
        try
        {
            var folder = LibraryPaths.Normalize(path);
            if (!Directory.Exists(folder))
                return new FolderProblem(path, FolderProblemReason.NotFound, NotFound);
            using var entries = Directory.EnumerateFileSystemEntries(folder).GetEnumerator();
            entries.MoveNext();
            return null;
        }
        catch (ArgumentException)
        {
            return new FolderProblem(path, FolderProblemReason.NotFound, NotFound);   // not a path at all
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new FolderProblem(path, FolderProblemReason.CantOpen, CantOpen);
        }
    }

    /// <summary>
    /// How the folders lie to the ones in Coral and to each other. A file belongs to one music folder, so no folder can
    /// be inside another.
    /// </summary>
    public static List<FolderProblem> WithOthers(IReadOnlyList<NewMusicFolder> folders, IEnumerable<string> inCoral)
    {
        var stored = inCoral.Where(p => p.Length > 0).Select(LibraryPaths.Normalize).ToList();
        var paths = folders.Select(f => LibraryPaths.Normalize(f.Path)).ToList();
        return folders.Select((folder, i) => Problem(folder.Path, paths[i], i)).OfType<FolderProblem>().ToList();

        FolderProblem? Problem(string asked, string path, int index)
        {
            if (stored.Contains(path, LibraryPaths.Comparer))
                return new(asked, FolderProblemReason.AlreadyAdded, AlreadyAdded);
            if (stored.Find(s => LibraryPaths.IsInside(path, s)) is { } outer)
                return new(asked, FolderProblemReason.InsideMusicFolder,
                    $"This folder is inside {outer}. Coral already has that folder.");
            if (stored.Find(s => LibraryPaths.IsInside(s, path)) is { } inner)
                return new(asked, FolderProblemReason.ContainsMusicFolder,
                    $"Coral already has {inner}, which is inside this folder.");
            if (paths.Take(index).Contains(path, LibraryPaths.Comparer))
                return new(asked, FolderProblemReason.Repeated, "This folder is in the list twice.");
            if (paths.Find(p => LibraryPaths.IsInside(path, p)) is { } listed)
                return new(asked, FolderProblemReason.InsideMusicFolder,
                    $"This folder is inside {listed}, which is also in the list.");
            return null;
        }
    }
}
