namespace Coral.Database.Models
{
    public class MusicLibrary : BaseTable
    {
        public string LibraryPath { get; set; } = null!;
        public DateTime LastScan { get; set; }
        public bool WatchForChanges { get; set; } = true;

        /// <summary>
        /// The folder's scans wait: Coral asked whether to use the GPU and the answer, or the restart after the GPU
        /// download, hasn't come yet. Kept in the database, so a restart releases them.
        /// </summary>
        public bool ScanHeld { get; set; }
        public List<AudioFile> AudioFiles { get; set; } = null!;
    }
}
