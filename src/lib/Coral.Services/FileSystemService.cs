using Coral.Configuration;
using Coral.Services.Helpers;
using Coral.Services.Indexer;

namespace Coral.Services
{

    public interface IFileSystemService
    {
        /// <summary>The folders in this folder, by name, or why there is no list: it doesn't exist or can't be opened.</summary>
        public Task<FolderListing> GetDirectoriesInPath(string path, CancellationToken cancellationToken = default);
        public List<string> GetRootDirectories();
    }

    /// <param name="Problem">Null when the folder was listed.</param>
    public record FolderListing(List<string> Folders, FolderProblem? Problem);

    public class FileSystemService : IFileSystemService
    {
        public Task<FolderListing> GetDirectoriesInPath(string path, CancellationToken cancellationToken = default) =>
            SlowDisk.Read(() => List(path), cancellationToken);

        private static FolderListing List(string path)
        {
            if (MusicFolderChecks.OpenProblem(path) is { } problem)
                return new FolderListing([], problem);
            try
            {
                var folders = new DirectoryInfo(LibraryPaths.Normalize(path)).EnumerateDirectories()
                    .OrderBy(d => d.Name, SystemCulture.Names)
                    .Select(d => d.FullName)
                    .ToList();
                return new FolderListing(folders, null);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return new FolderListing([], new FolderProblem(path, FolderProblemReason.CantOpen, MusicFolderChecks.CantOpen));
            }
        }

        public List<string> GetRootDirectories()
        {
            if (OperatingSystem.IsWindows())
            {
                // Return all logical drives on Windows (C:\, D:\, etc.)
                // Trim trailing backslash for cleaner display
                return DriveInfo.GetDrives()
                    .Where(d => d.IsReady)
                    .Select(d => d.RootDirectory.FullName.TrimEnd(Path.DirectorySeparatorChar))
                    .ToList();
            }

            // Unix-like systems: return root directory
            return ["/"];
        }
    }
}
