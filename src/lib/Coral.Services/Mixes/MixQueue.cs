using System.Threading.Channels;

namespace Coral.Services.Mixes;

/// <summary>Wakes the worker that searches mixes. The queue itself is the mixes' state in the database.</summary>
public class MixQueue
{
    private readonly Channel<bool> _wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    public void Wake() => _wake.Writer.TryWrite(true);

    public async Task WaitAsync(CancellationToken cancellationToken) => await _wake.Reader.ReadAsync(cancellationToken);
}

/// <summary>Tells the apps that a mix's tracklist or state changed.</summary>
public interface IMixEvents
{
    Task Changed(Guid trackId);
}
