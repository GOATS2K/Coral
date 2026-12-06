using System.Text.Json.Serialization;

namespace Coral.Configuration.Models;

public class PathSettings
{
    public string Data { get; set; } = string.Empty;

    // All subdirectories derived from Data directory
    [JsonIgnore]
    public string Thumbnails => Path.Combine(Data, "Thumbnails");

    [JsonIgnore]
    public string ExtractedArtwork => Path.Combine(Data, "Extracted Artwork");

    [JsonIgnore]
    public string Plugins => Path.Combine(Data, "Plugins");

    [JsonIgnore]
    public string Models => Path.Combine(Data, "Models");

    [JsonIgnore]
    public string HlsDirectory => Path.Combine(Data, "HLS");

    [JsonIgnore]
    public string TranscodeDirectory => Path.Combine(Data, "Transcodes");

    /// <summary>The keys that sign web sessions (the coral_auth cookie): kept with the data, so updating the server,
    /// recreating its container or running it as a service account doesn't sign everyone out.</summary>
    [JsonIgnore]
    public string DataProtectionKeys => Path.Combine(Data, "DataProtection-Keys");

    [JsonIgnore]
    public string SqliteDbPath => Path.Combine(Data, "coral.db");

    [JsonIgnore]
    public string DuckDbEmbeddingsPath => Path.Combine(Data, "embeddings.db");

    public static string GetDefaultDataDirectory()
    {
        // Docker: use /data, Normal: use LocalApplicationData/Coral
        return File.Exists("/.dockerenv")
            ? "/data"
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Coral");
    }
}
