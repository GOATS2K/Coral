using System.Threading.Channels;

namespace Coral.Services.Sharing;

/// <summary>Links or files changed: the audio made in advance for shared albums may be missing, or not needed any more.</summary>
public class SharedAudioSignal
{
    // One waiting signal stands for all of them
    private readonly Channel<bool> _changes = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    public void Changed() => _changes.Writer.TryWrite(true);

    public ValueTask<bool> Next(CancellationToken cancellationToken) => _changes.Reader.ReadAsync(cancellationToken);
}
