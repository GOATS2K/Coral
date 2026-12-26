using System.Collections.Concurrent;
using System.Threading.Channels;

namespace Coral.Services.LastFm;

/// <summary>A track that starts now. StartedAt is UTC.</summary>
public record StartedPlay(Guid UserId, Guid TrackId, DateTime StartedAt);

/// <summary>A user on Last.fm's page.</summary>
public sealed class LastFmSignIn(string token, DateTimeOffset until)
{
    public string Token => token;
    public DateTimeOffset Until => until;
}

/// <summary>
/// What the requests tell the ScrobbleWorker. Nothing here waits for Last.fm. The plays to send are in the database
/// (<see cref="LastFmAccounts.Waiting"/>), so <see cref="Wake"/> only says to look.
/// </summary>
public class ScrobbleQueue(LastFmKey key)
{
    private readonly Channel<StartedPlay?> _channel = Channel.CreateUnbounded<StartedPlay?>(new() { SingleReader = true });

    public ChannelReader<StartedPlay?> Reader => _channel.Reader;

    /// <summary>The users on Last.fm's page. The worker asks Last.fm about each until it answers or the time is over.</summary>
    public ConcurrentDictionary<Guid, LastFmSignIn> SignIns { get; } = new();

    public void Started(StartedPlay play) => Write(play);
    public void Wake() => Write(null);

    // Without a key the worker doesn't run, and nobody would read.
    private void Write(StartedPlay? play)
    {
        if (key.Exists) _channel.Writer.TryWrite(play);
    }
}
