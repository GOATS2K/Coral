using ATL;

namespace Coral.Services.Indexer;

/// <summary>
/// What ATL read about a file's format, made safe to store.
/// </summary>
public static class AtlFormat
{
    /// <summary>
    /// The bitrate in kbps, or 0 when ATL found no duration. ATL 7.22 divides the audio size by the duration, so a
    /// file with none (a FLAC still being written has 0 samples in its header) gives an infinite bitrate, which its
    /// cast to int turns into int.MaxValue (shown as a 161061 GB download).
    /// </summary>
    public static int Bitrate(Track track) => track.DurationMs > 0 ? track.Bitrate : 0;
}
