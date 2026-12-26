using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Coral.Services.LastFm;

/// <summary>An error Last.fm answered (last.fm/api/errorcodes).</summary>
public class LastFmException(int code, string message) : Exception($"Last.fm error {code}: {message}")
{
    public const int InvalidParameters = 6;
    public const int OperationFailed = 8;
    public const int InvalidSession = 9;
    public const int TemporaryError = 16;
    public const int LoginRequired = 17;
    public const int TokenNotAllowedYet = 14;

    public int Code => code;
}

/// <summary>A play as Last.fm gets it. StartedAt is UTC.</summary>
public record LastFmPlay(string Artist, string Track, string Album, string? AlbumArtist, int? TrackNumber, int Seconds, DateTime StartedAt)
{
    /// <summary>Last.fm keeps whole seconds.</summary>
    public long Timestamp => new DateTimeOffset(DateTime.SpecifyKind(StartedAt, DateTimeKind.Utc)).ToUnixTimeSeconds();
}

public sealed class LastFmSession(string username, string key)
{
    public string Username => username;
    public string Key => key;
}

/// <summary>
/// Last.fm's API. Everything goes in the body of a POST: the key and the session are in no address, so in no log.
/// </summary>
/// <param name="http">A client for each request, from the server's IHttpClientFactory.</param>
public class LastFmClient(Func<HttpClient> http, LastFmKey key)
{
    /// <summary>The most plays in one request.</summary>
    public const int BatchSize = 50;
    /// <summary>The code of a play Last.fm ignored because the user has sent too many today.</summary>
    public const int DailyLimit = 5;

    private static readonly Uri Address = new("https://ws.audioscrobbler.com/2.0/");

    /// <summary>The request may have reached Last.fm, or not: no connection, a timeout, or an answer that isn't Last.fm's.</summary>
    public static bool NoAnswer(Exception e) =>
        e is HttpRequestException or OperationCanceledException;

    public Task<string> GetToken(CancellationToken ct) =>
        Call("auth.getToken", null, [], answer => answer.GetProperty("token").GetString()!, ct);

    /// <summary>The page where the user allows Coral.</summary>
    public string PageFor(string token) => $"https://www.last.fm/api/auth/?api_key={key.ApiKey}&token={Uri.EscapeDataString(token)}";

    public Task<LastFmSession> GetSession(string token, CancellationToken ct) =>
        Call("auth.getSession", null, new() { ["token"] = token }, answer =>
        {
            var session = answer.GetProperty("session");
            return new LastFmSession(session.GetProperty("name").GetString()!, session.GetProperty("key").GetString()!);
        }, ct);

    public Task NowPlaying(string session, LastFmPlay play, CancellationToken ct) =>
        Call("track.updateNowPlaying", session, Fields(play, ""), _ => true, ct);

    /// <summary>Sends up to <see cref="BatchSize"/> plays. The answer has a code for each: 0 accepted, else why Last.fm ignored it.</summary>
    public Task<List<int>> Scrobble(string session, IReadOnlyList<LastFmPlay> plays, CancellationToken ct)
    {
        var fields = new Dictionary<string, string>();
        for (var i = 0; i < plays.Count; i++)
        {
            foreach (var (name, value) in Fields(plays[i], $"[{i}]")) fields[name] = value;
            fields[$"timestamp[{i}]"] = plays[i].Timestamp.ToString(CultureInfo.InvariantCulture);
        }
        return Call("track.scrobble", session, fields, answer => Items(answer.GetProperty("scrobbles").GetProperty("scrobble"))
            .Select(s => Number(s.GetProperty("ignoredMessage").GetProperty("code"))).ToList(), ct);
    }

    /// <summary>When the plays Last.fm has from that time started, as <see cref="LastFmPlay.Timestamp"/>s.</summary>
    public async Task<HashSet<long>> StartsBetween(LastFmSession session, long first, long last, CancellationToken ct)
    {
        var starts = new HashSet<long>();
        for (int page = 1, pages = 1; page <= pages; page++)
        {
            pages = await Call("user.getRecentTracks", session.Key, new()
            {
                ["user"] = session.Username, ["limit"] = "200", ["page"] = $"{page}", ["from"] = $"{first - 1}", ["to"] = $"{last + 1}",
            }, answer =>
            {
                var recent = answer.GetProperty("recenttracks");
                // The track that plays now has no date.
                foreach (var track in Items(recent.GetProperty("track")))
                    if (track.TryGetProperty("date", out var date)) starts.Add(long.Parse(date.GetProperty("uts").GetString()!, CultureInfo.InvariantCulture));
                return Number(recent.GetProperty("@attr").GetProperty("totalPages"));
            }, ct);
        }
        return starts;
    }

    private static Dictionary<string, string> Fields(LastFmPlay play, string index)
    {
        var fields = new Dictionary<string, string>
        {
            [$"artist{index}"] = play.Artist, [$"track{index}"] = play.Track, [$"album{index}"] = play.Album, [$"duration{index}"] = $"{play.Seconds}",
        };
        if (!string.IsNullOrWhiteSpace(play.AlbumArtist) && play.AlbumArtist != play.Artist) fields[$"albumArtist{index}"] = play.AlbumArtist;
        if (play.TrackNumber > 0) fields[$"trackNumber{index}"] = $"{play.TrackNumber}";
        return fields;
    }

    /// <summary>Last.fm's JSON has one item as an object and several as a list. Numbers are text.</summary>
    private static IEnumerable<JsonElement> Items(JsonElement value) => value.ValueKind == JsonValueKind.Array ? value.EnumerateArray() : [value];

    private static int Number(JsonElement value) =>
        value.ValueKind == JsonValueKind.Number ? value.GetInt32() : int.Parse(value.GetString()!, CultureInfo.InvariantCulture);

    /// <summary>Throws what Last.fm answered as an error. An answer <paramref name="read"/> can't read counts as no answer.</summary>
    private async Task<T> Call<T>(string method, string? session, Dictionary<string, string> fields, Func<JsonElement, T> read, CancellationToken ct)
    {
        fields["method"] = method;
        fields["api_key"] = key.ApiKey;
        if (session != null) fields["sk"] = session;
        fields["api_sig"] = Signature(fields, key.SharedSecret);
        fields["format"] = "json";
        using var response = await http().PostAsync(Address, new FormUrlEncodedContent(fields), ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        try
        {
            var answer = JsonSerializer.Deserialize<JsonElement>(body);
            if (answer.TryGetProperty("error", out var error))
                throw new LastFmException(Number(error), answer.TryGetProperty("message", out var message) ? message.ToString() : "");
            return read(answer);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new HttpRequestException($"Last.fm answered {(int)response.StatusCode} with something else.");
        }
    }

    /// <summary>The MD5 of every field, by name in ASCII order ("artist[10]" before "artist[1]"), and the secret.</summary>
    internal static string Signature(IReadOnlyDictionary<string, string> fields, string secret)
    {
        var text = string.Concat(fields.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => f.Key + f.Value)) + secret;
        return Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(text)));
    }
}
