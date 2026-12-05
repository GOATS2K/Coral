namespace Coral.Database.Models
{
    public class AudioFile : BaseTable
    {
        public string FilePath { get; set; } = null!;
        public decimal FileSizeInBytes { get; set; }

        /// <summary>
        /// The audio codec as ffprobe names it, normalised (flac, alac, pcm, aac, mp3, opus, vorbis…).
        /// The indexer fills it from ATL when ATL's answer is unambiguous (see AtlCodec) and refreshes it when the
        /// file changes. Otherwise it's null until the file is first streamed or synced, when ffprobe fills it.
        /// </summary>
        public string? Codec { get; set; }
        public Guid AudioMetadataId { get; set; }
        public AudioMetadata AudioMetadata { get; set; } = null!;
        public Guid LibraryId { get; set; }
        public MusicLibrary Library { get; set; } = null!;
    }
}
