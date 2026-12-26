using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Coral.Services.LastFm;

namespace Coral.Api.Tests;

/// <summary>Last.fm in memory. It keeps the plays it gets, and refuses a wrong signature. No test reaches the real one.</summary>
public class FakeLastFm : HttpMessageHandler
{
    public const string Secret = "shared-secret-shh";
    public static readonly LastFmKey Key = new("api-key-0123", Secret);

    public enum Trouble
    {
        None,
        /// <summary>No connection: the request never leaves.</summary>
        Offline,
        /// <summary>The request arrives and its plays are kept, but the answer is lost.</summary>
        AnswerLost,
        /// <summary>The request is lost on the way, and Coral can't tell.</summary>
        RequestLost,
        /// <summary>A gateway answers with a web page.</summary>
        WebPage,
    }

    public record Received(string User, string Artist, string Track, long Timestamp, IReadOnlyDictionary<string, string> Fields);

    public Trouble Now { get; set; }
    public int? Error { get; set; }
    /// <summary>The plays each user may still send today.</summary>
    public int Limit { get; set; } = int.MaxValue;
    public bool HidesPlays { get; set; }
    /// <summary>The token's user, once they allowed Coral.</summary>
    public string? Allowed { get; set; }
    public HashSet<string> Revoked { get; } = [];
    public List<Received> Plays { get; } = [];
    public List<Received> NowPlaying { get; } = [];
    public List<string> Methods { get; } = [];
    /// <summary>Runs before the answer to a scrobble.</summary>
    public Func<Task>? OnScrobble { get; set; }
    /// <summary>Set: every request waits for it.</summary>
    public Task? Hold { get; set; }

    public LastFmClient Client => new(() => new HttpClient(this, disposeHandler: false), Key);

    public static string SessionOf(string user) => $"session-of-{user}";

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.Method != HttpMethod.Post || request.RequestUri!.ToString() != "https://ws.audioscrobbler.com/2.0/")
            throw new InvalidOperationException($"A key could be in this address: {request.Method} {request.RequestUri}");
        if (Hold != null) await Hold.WaitAsync(cancellationToken);
        var form = (await request.Content!.ReadAsStringAsync(cancellationToken)).Split('&').Select(p => p.Split('='))
            .ToDictionary(p => WebUtility.UrlDecode(p[0]), p => WebUtility.UrlDecode(p[1]));
        Methods.Add(form["method"]);
        if (Now == Trouble.Offline) throw new HttpRequestException(HttpRequestError.ConnectionError, "No route to host");
        if (Now == Trouble.RequestLost) throw new TaskCanceledException("Timeout");
        if (Now == Trouble.WebPage) return new(HttpStatusCode.BadGateway) { Content = new StringContent("<html>Bad gateway</html>") };

        var text = string.Concat(form.Where(f => f.Key is not ("format" or "api_sig")).OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => f.Key + f.Value)) + Secret;
        if (form["api_sig"] != Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant()) return Fail(13);
        if (Error is { } code) return Fail(code);
        var user = form.TryGetValue("sk", out var session) ? session["session-of-".Length..] : "";
        if (Revoked.Contains(user)) return Fail(9);

        var answer = form["method"] switch
        {
            "auth.getToken" => new JsonObject { ["token"] = "token-1" },
            "auth.getSession" => Allowed is { } name
                ? new JsonObject { ["session"] = new JsonObject { ["name"] = name, ["key"] = SessionOf(name), ["subscriber"] = 0 } } : null,
            "track.updateNowPlaying" => Playing(user, form),
            "track.scrobble" => Scrobble(user, form),
            "user.getRecentTracks" => HidesPlays ? null : Recent(user, form),
            _ => throw new InvalidOperationException(form["method"]),
        };
        if (Now == Trouble.AnswerLost) throw new TaskCanceledException("Timeout");
        if (form["method"] == "track.scrobble" && OnScrobble != null) await OnScrobble();
        if (answer == null) return Fail(form["method"] == "auth.getSession" ? 14 : 17);
        return new(HttpStatusCode.OK) { Content = new StringContent(answer.ToJsonString()) };
    }

    private static HttpResponseMessage Fail(int code) => new(HttpStatusCode.Forbidden)
    {
        Content = new StringContent(JsonSerializer.Serialize(new { message = "No", error = code })),
    };

    private JsonObject Playing(string user, Dictionary<string, string> form)
    {
        NowPlaying.Add(new Received(user, form["artist"], form["track"], 0, form));
        return new JsonObject { ["nowplaying"] = new JsonObject() };
    }

    private JsonObject Scrobble(string user, Dictionary<string, string> form)
    {
        var items = new List<JsonNode?>();
        for (var i = 0; form.ContainsKey($"artist[{i}]"); i++)
        {
            var taken = Limit > 0;
            if (taken)
            {
                Limit--;
                Plays.Add(new Received(user, form[$"artist[{i}]"], form[$"track[{i}]"], long.Parse(form[$"timestamp[{i}]"]),
                    form.Where(f => f.Key.EndsWith($"[{i}]")).ToDictionary(f => f.Key.Split('[')[0], f => f.Value)));
            }
            items.Add(new JsonObject { ["ignoredMessage"] = new JsonObject { ["code"] = taken ? "0" : "5", ["#text"] = "" } });
        }
        return new JsonObject { ["scrobbles"] = new JsonObject { ["scrobble"] = List(items) } };
    }

    /// <summary>Two plays on a page, and the track that plays now on the first, as Last.fm does it.</summary>
    private JsonObject Recent(string user, Dictionary<string, string> form)
    {
        var plays = Plays.Where(p => p.User == form["user"] && p.User == user && p.Timestamp > long.Parse(form["from"]) && p.Timestamp < long.Parse(form["to"])).ToList();
        var page = int.Parse(form["page"]);
        var items = plays.Skip((page - 1) * 2).Take(2).Select(JsonNode? (p) => new JsonObject { ["date"] = new JsonObject { ["uts"] = $"{p.Timestamp}" } }).ToList();
        if (page == 1) items.Insert(0, new JsonObject { ["@attr"] = new JsonObject { ["nowplaying"] = "true" } });
        return new JsonObject { ["recenttracks"] = new JsonObject { ["track"] = List(items), ["@attr"] = new JsonObject { ["totalPages"] = $"{(plays.Count + 1) / 2}" } } };
    }

    private static JsonNode? List(List<JsonNode?> items) => items.Count == 1 ? items[0] : new JsonArray(items.ToArray());
}
