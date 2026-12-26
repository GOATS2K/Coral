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

        /// <summary>The user removed the folder. ScanWorker takes its tracks out and then deletes this row.</summary>
        [System.Text.Json.Serialization.JsonIgnore]   // MusicFolderDto has it
        public bool Removing { get; set; }

        /// <summary>
        /// A scan wrote or deleted tracks and hasn't joined albums since (AlbumJoins). Set with the first change, cleared
        /// after the join step, so a scan stopped in between leaves it for the next one.
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]   // the scan's own state: not part of the API
        public bool AlbumJoinsPending { get; set; }

        /// <summary>
        /// The library was scanned before loose files (no album tag) with their own picture became albums of their own
        /// (LooseFiles). The next scan reads its loose files again, then clears this. Existing libraries get it from
        /// the migration; a new one has nothing to correct.
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]   // the scan's own state: not part of the API
        public bool LooseFilesPending { get; set; }

        /// <summary>How the folder's files without an album name are grouped. A change regroups them.</summary>
        public AlbumsWithoutName AlbumsWithoutName { get; set; }

        /// <summary>
        /// <see cref="AlbumsWithoutName"/> or the artist name rules changed, and the folder's files without an album
        /// name aren't regrouped yet. Set with the change, cleared once every one of them follows the current choice.
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]   // the scan's own state: not part of the API
        public bool AlbumNamesPending { get; set; }
        public List<AudioFile> AudioFiles { get; set; } = null!;
    }
}
