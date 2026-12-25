using Coral.Database.Models;
using Coral.Services.Indexer;

namespace Coral.Services;

/// <summary>A folder to add to Coral.</summary>
/// <param name="CombineWith">The folders of Coral inside it that its first scan takes in, as <see cref="FolderProblem.Folders"/> named them.</param>
public record NewMusicFolder(string Path, AlbumsWithoutName AlbumsWithoutName = AlbumsWithoutName.FolderName,
    IReadOnlyList<string>? CombineWith = null);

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
/// <param name="Folders">Of ContainsMusicFolder: the folders inside, when it can be combined with them. Add it again with them as combineWith.</param>
public record FolderProblem(string Path, FolderProblemReason Reason, string Message, IReadOnlyList<string>? Folders = null);

/// <summary>Whether folders can be added to Coral: one problem for each folder that can't.</summary>
public static class MusicFolderChecks
{
    public const string NotFound = "That folder doesn't exist on the server.";
    public const string CantOpen = "Coral can’t open this folder.";
    public const string AlreadyAdded = "That folder has already been added.";

    /// <summary>Null when the folder exists and can be opened. It can take long on a network drive.</summary>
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
    /// The problems of these folders, in their order: what the disk said, else how they lie to the ones in Coral and to
    /// each other. A file belongs to one music folder, so no folder can be inside another.
    /// </summary>
    /// <param name="onDisk"><see cref="OpenProblem"/> of each folder.</param>
    public static List<FolderProblem> Check(IReadOnlyList<NewMusicFolder> folders, IReadOnlyList<FolderProblem?> onDisk,
        IEnumerable<string> inCoral)
    {
        var stored = inCoral.Where(p => p.Length > 0).Select(LibraryPaths.Normalize).ToList();
        // One that can't be opened may be no path at all, and says nothing about the others
        var paths = folders.Select((f, i) => onDisk[i] == null ? LibraryPaths.Normalize(f.Path) : null).ToList();
        return folders.Select((f, i) => paths[i] is { } path ? Problem(f.Path, path, i) : onDisk[i])
            .OfType<FolderProblem>().ToList();

        FolderProblem? Problem(string asked, string path, int index)
        {
            if (stored.Contains(path, LibraryPaths.Comparer))
                return new(asked, FolderProblemReason.AlreadyAdded, AlreadyAdded);
            if (stored.Find(s => LibraryPaths.IsInside(path, s)) is { } outer)
                return new(asked, FolderProblemReason.InsideMusicFolder,
                    $"This folder is inside {outer}. Coral already has that folder.");
            var inside = stored.FindAll(s => LibraryPaths.IsInside(s, path));
            var overlap = LibraryPaths.Overlap(inside);
            if (overlap || inside.Except(folders[index].CombineWith ?? [], LibraryPaths.Comparer).Any())
                return new(asked, FolderProblemReason.ContainsMusicFolder, overlap || inside.Count == 1
                    ? $"Coral already has {inside[0]}, which is inside this folder."
                    : $"Coral already has {inside.Count} folders inside this folder.", overlap ? null : inside);
            if (paths.Take(index).Contains(path, LibraryPaths.Comparer))
                return new(asked, FolderProblemReason.Repeated, "This folder is in the list twice.");
            if (paths.Find(p => p != null && LibraryPaths.IsInside(path, p)) is { } listed)
                return new(asked, FolderProblemReason.InsideMusicFolder,
                    $"This folder is inside {listed}, which is also in the list.");
            return null;
        }
    }
}
