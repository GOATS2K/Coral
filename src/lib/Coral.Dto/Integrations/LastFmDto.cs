using System.Text.Json.Serialization;

namespace Coral.Dto.Integrations;

[JsonConverter(typeof(JsonStringEnumConverter<LastFmState>))]
public enum LastFmState
{
    /// <summary>The server has no Last.fm key.</summary>
    Unavailable,
    NotConnected,
    /// <summary>The user has Last.fm's page open and hasn't allowed Coral yet.</summary>
    Waiting,
    Connected,
    /// <summary>Last.fm no longer accepts the connection.</summary>
    Disconnected,
}

public record LastFmDto
{
    public required LastFmState State { get; init; }
    /// <summary>The connected Last.fm account.</summary>
    public string? Username { get; init; }
    /// <summary>The plays from before the connection that Last.fm still takes, until the user answers the offer to send them.</summary>
    public int? RecentPlays { get; init; }
    /// <summary>How many days back Last.fm takes plays.</summary>
    public required int RecentDays { get; init; }
}

public record LastFmConnectDto
{
    /// <summary>Last.fm's page, where the user allows Coral.</summary>
    public required string Url { get; init; }
}

public record LastFmRecentPlaysRequest
{
    public required bool Send { get; init; }
}
