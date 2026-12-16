using System.Threading.Channels;
using Coral.Database.Models;

namespace Coral.Services.ChannelWrappers;

/// <param name="Reanalyse">A changed file: analysed even when it has an embedding, to estimate its key and mood.</param>
public record EmbeddingJob(Track Track, Guid? RequestId, bool Reanalyse = false)
{
    /// <summary>
    /// Whether a changed file should be analysed again: it has no key (its key tag is gone, or it never had a key) or
    /// no mood. Its embedding is replaced too, since its audio may have changed.
    /// </summary>
    public static bool NeedsReanalysis(Track track) =>
        track.MusicalKey == null || track.MoodAggressive == null;
}

public interface IEmbeddingChannel
{
    ChannelWriter<EmbeddingJob> GetWriter();
    ChannelReader<EmbeddingJob> GetReader();
}

public class EmbeddingChannel : IEmbeddingChannel
{
    private readonly Channel<EmbeddingJob> _channel;

    public EmbeddingChannel()
    {
        _channel = Channel.CreateUnbounded<EmbeddingJob>();
    }

    public ChannelWriter<EmbeddingJob> GetWriter() => _channel.Writer;
    public ChannelReader<EmbeddingJob> GetReader() => _channel.Reader;
}