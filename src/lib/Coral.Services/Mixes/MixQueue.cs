using System.Threading.Channels;
using Coral.Dto.Models;

namespace Coral.Services.Mixes;

/// <summary>How far the search of a mix is.</summary>
public sealed record MixInSearch(Guid TrackId, MixProgressDto Progress);

/// <summary>Wakes the worker that searches mixes. The queue itself is the mixes' state in the database.</summary>
public class MixQueue
{
    private readonly Channel<bool> _wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    /// <summary>The search that runs. Null when none does, and until the first part of its mix is searched.</summary>
    public MixInSearch? InSearch { get; set; }

    public void Wake() => _wake.Writer.TryWrite(true);

    public async Task WaitAsync(CancellationToken cancellationToken) => await _wake.Reader.ReadAsync(cancellationToken);
}

/// <summary>Tells the apps that a mix's tracklist or state changed.</summary>
public interface IMixEvents
{
    Task Changed(Guid trackId);
    Task Moved(Guid trackId, MixProgressDto progress);
}
