using Coral.Database;
using Coral.Database.Models;
using Coral.Services.LastFm;
using Microsoft.EntityFrameworkCore;

namespace Coral.Api.Workers;

/// <summary>
/// The one loop that sends plays to Last.fm: who allowed Coral, what plays now, and the plays that wait. The plays wait in
/// the database (<see cref="LastFmAccounts.Waiting"/>), so they go on after a restart.
/// A play is sent once: it is marked Sending before the request. When no answer comes, the worker asks Last.fm which plays
/// it has before it sends any again.
/// </summary>
public class ScrobbleWorker(ScrobbleQueue queue, LastFmClient client, LastFmKey key, IServiceScopeFactory scopes, TimeProvider time,
    ILogger<ScrobbleWorker> logger) : BackgroundService
{
    /// <summary>How often Last.fm is asked if a user on its page has allowed Coral.</summary>
    public static readonly TimeSpan SignInCheck = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(5);
    /// <summary>After "too many plays today".</summary>
    public static readonly TimeSpan LimitDelay = TimeSpan.FromHours(1);
    /// <summary>A play with no answer: how long Last.fm gets to show it before Coral looks for it.</summary>
    public static readonly TimeSpan SettleTime = TimeSpan.FromMinutes(1);

    /// <summary>The users whose plays wait after a failure, and until when. Only this loop uses it.</summary>
    private readonly Dictionary<Guid, DateTimeOffset> _retries = [];

    private sealed record ToSend(Guid Id, LastFmPlay Play);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!key.Exists)
        {
            logger.LogInformation("Last.fm is off: this server has no Last.fm key");
            return;
        }
        try
        {
            while (true)
            {
                try
                {
                    await RunOnce(stoppingToken);
                }
                catch (Exception e) when (!stoppingToken.IsCancellationRequested)
                {
                    logger.LogError(e, "Couldn't look for plays to send to Last.fm. Trying again in {Delay}.", RetryDelay);
                    _retries[Guid.Empty] = time.GetUtcNow() + RetryDelay;
                }
                await Wait(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    /// <summary>Until a request wakes it, the next check of a sign-in or the next retry.</summary>
    private async Task Wait(CancellationToken ct)
    {
        var next = _retries.Values.Select(at => at - time.GetUtcNow()).Append(queue.SignIns.IsEmpty ? TimeSpan.MaxValue : SignInCheck).Min();
        if (next == TimeSpan.MaxValue)
        {
            await queue.Reader.WaitToReadAsync(ct);
            return;
        }
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var delay = Task.Delay(next > TimeSpan.Zero ? next : TimeSpan.Zero, time, wait.Token);
        await Task.WhenAny(queue.Reader.WaitToReadAsync(wait.Token).AsTask(), delay);
        await wait.CancelAsync();
        ct.ThrowIfCancellationRequested();
    }

    /// <summary>Everything there is to do now. ExecuteAsync runs it again when woken or after a delay.</summary>
    public async Task RunOnce(CancellationToken ct)
    {
        // Only the newest track of each user plays now.
        var started = new Dictionary<Guid, StartedPlay>();
        while (queue.Reader.TryRead(out var play))
            if (play != null) started[play.UserId] = play;

        await using var scope = scopes.CreateAsyncScope();
        var accounts = scope.ServiceProvider.GetRequiredService<LastFmAccounts>();
        var context = scope.ServiceProvider.GetRequiredService<CoralDbContext>();

        foreach (var (userId, signIn) in queue.SignIns) await CheckSignIn(accounts, userId, signIn, ct);
        var users = await accounts.Connected();
        foreach (var user in users)
            if (started.TryGetValue(user.UserId, out var play)) await SendNowPlaying(accounts, context, user, play, ct);
        foreach (var gone in _retries.Keys.Where(id => users.All(u => u.UserId != id)).ToList()) _retries.Remove(gone);
        foreach (var user in users)
        {
            if (_retries.TryGetValue(user.UserId, out var at) && at > time.GetUtcNow()) continue;
            var failedBefore = _retries.Remove(user.UserId);
            if (await SendWaiting(accounts, context, user, failedBefore, ct) is { } delay) _retries[user.UserId] = time.GetUtcNow() + delay;
        }
    }

    private async Task CheckSignIn(LastFmAccounts accounts, Guid userId, LastFmSignIn signIn, CancellationToken ct)
    {
        var mine = KeyValuePair.Create(userId, signIn);
        if (signIn.Until <= time.GetUtcNow())
        {
            queue.SignIns.TryRemove(mine);
            return;
        }
        try
        {
            var session = await client.GetSession(signIn.Token, ct);
            // Cancelled while Last.fm answered: not connected.
            if (!queue.SignIns.TryGetValue(userId, out var now) || now != signIn) return;
            await accounts.Connect(userId, session);
            queue.SignIns.TryRemove(mine);
            _retries.Remove(userId);
            logger.LogInformation("A user connected their Last.fm account");
        }
        catch (LastFmException e) when (e.Code == LastFmException.TokenNotAllowedYet)
        {
        }
        catch (LastFmException e) when (e.Code is not (LastFmException.OperationFailed or LastFmException.TemporaryError))
        {
            logger.LogWarning("Last.fm refused a sign-in: {Error}", e.Message);
            queue.SignIns.TryRemove(mine);
        }
        catch (Exception e) when (NoAnswer(e, ct))
        {
            logger.LogDebug("Couldn't ask Last.fm about a sign-in: {Error}", e.Message);
        }
    }

    /// <summary>Tried once: a later one would be wrong.</summary>
    private async Task SendNowPlaying(LastFmAccounts accounts, CoralDbContext context, ConnectedUser user, StartedPlay started, CancellationToken ct)
    {
        var play = (await Tracks(context, [started.TrackId], ct)).GetValueOrDefault(started.TrackId);
        if (play is not { Artist.Length: > 0, Track.Length: > 0 } || started.StartedAt.AddSeconds(play.Seconds) <= time.GetUtcNow().UtcDateTime) return;
        try
        {
            await client.NowPlaying(user.Account.SessionKey!, play, ct);
        }
        catch (LastFmException e) when (e.Code == LastFmException.InvalidSession)
        {
            await SessionEnded(accounts, user);
        }
        catch (Exception e) when (e is LastFmException || NoAnswer(e, ct))
        {
            logger.LogDebug("Couldn't tell Last.fm what plays now: {Error}", e.Message);
        }
    }

    /// <summary>Sends the user's waiting plays, oldest first. Answers how long to wait when some are left, else null.</summary>
    private async Task<TimeSpan?> SendWaiting(LastFmAccounts accounts, CoralDbContext context, ConnectedUser user, bool failedBefore, CancellationToken ct)
    {
        try
        {
            if (await FindUnanswered(context, user, ct) is { } early) return early;
            var sent = 0;
            // Until all are sent, or the user disconnects in between.
            while ((await accounts.Get(user.UserId))?.SessionKey == user.Account.SessionKey)
            {
                var next = await accounts.Waiting(user.UserId, user.Account.SendFrom).OrderBy(p => p.PlayedAt).Take(LastFmClient.BatchSize)
                    .Select(p => new { p.Id, p.TrackId, p.PlayedAt }).ToListAsync(ct);
                if (next.Count == 0) break;
                var tracks = await Tracks(context, next.Select(p => p.TrackId).ToHashSet(), ct);
                var batch = next.Where(p => tracks.ContainsKey(p.TrackId)).Select(p => new ToSend(p.Id, tracks[p.TrackId] with { StartedAt = p.PlayedAt })).ToList();
                // Last.fm refuses the whole request when one play has no artist or title.
                await Mark(context, batch.Where(p => p.Play is not { Artist.Length: > 0, Track.Length: > 0 }), null, ScrobbleState.Done);
                batch = batch.Where(p => p.Play is { Artist.Length: > 0, Track.Length: > 0 }).ToList();
                if (batch.Count == 0) continue;
                var limit = await Send(context, user, batch, ct);
                sent += batch.Count - limit;
                if (limit > 0)
                {
                    logger.LogWarning("Last.fm takes no more plays from a user today. {Count} plays wait.", limit);
                    return LimitDelay;
                }
            }
            if (sent > 0) logger.LogInformation("Sent {Count} plays to Last.fm", sent);
            else if (failedBefore) logger.LogInformation("Last.fm answers again");
            return null;
        }
        catch (LastFmException e) when (e.Code == LastFmException.InvalidSession)
        {
            await SessionEnded(accounts, user);
            return null;
        }
        catch (Exception e) when (e is LastFmException || NoAnswer(e, ct))
        {
            // Once, however long Last.fm or the internet is away.
            logger.Log(failedBefore ? LogLevel.Debug : LogLevel.Warning, "Couldn't send plays to Last.fm: {Error} Trying again every {Delay}.", e.Message, RetryDelay);
            return RetryDelay;
        }
    }

    /// <summary>One request. Answers how many plays went over the day's limit and still wait.</summary>
    private async Task<int> Send(CoralDbContext context, ConnectedUser user, List<ToSend> batch, CancellationToken ct)
    {
        await Mark(context, batch, null, ScrobbleState.Sending);
        IReadOnlyList<int> codes;
        try
        {
            codes = await client.Scrobble(user.Account.SessionKey!, batch.Select(p => p.Play).ToList(), ct);
        }
        catch (LastFmException e) when (e.Code == LastFmException.InvalidParameters)
        {
            logger.LogWarning("Last.fm can't read {Count} plays and gets them only once: {Error}", batch.Count, e.Message);
            await Mark(context, batch, ScrobbleState.Sending, ScrobbleState.Done);
            return 0;
        }
        catch (Exception e) when (NotTaken(e))
        {
            await Mark(context, batch, ScrobbleState.Sending, null);
            throw;
        }
        // A play has the code of its place in the request.
        var over = batch.Where((_, i) => i < codes.Count && codes[i] == LastFmClient.DailyLimit).ToList();
        await Mark(context, over, ScrobbleState.Sending, null);
        await Mark(context, batch.Except(over), ScrobbleState.Sending, ScrobbleState.Done);
        return over.Count;
    }

    /// <summary>
    /// Plays that were sent and got no answer: Last.fm says which it has, and only the others wait again. Answers how long to
    /// wait when it is too early to ask.
    /// </summary>
    private async Task<TimeSpan?> FindUnanswered(CoralDbContext context, ConnectedUser user, CancellationToken ct)
    {
        var sent = await context.TrackPlays.AsNoTracking().Where(p => p.UserId == user.UserId && p.Scrobble == ScrobbleState.Sending)
            .Select(p => new { p.Id, p.PlayedAt, p.UpdatedAt }).ToListAsync(ct);
        if (sent.Count == 0) return null;
        var settled = sent.Max(p => p.UpdatedAt) + SettleTime - time.GetUtcNow().UtcDateTime;
        if (settled > TimeSpan.Zero) return settled;

        var plays = sent.Select(p => new ToSend(p.Id, new LastFmPlay("", "", "", null, null, 0, p.PlayedAt))).ToList();
        HashSet<long>? there = null;
        try
        {
            there = await client.StartsBetween(new LastFmSession(user.Account.Username, user.Account.SessionKey!),
                plays.Min(p => p.Play.Timestamp), plays.Max(p => p.Play.Timestamp), ct);
        }
        catch (LastFmException e) when (e.Code == LastFmException.LoginRequired)
        {
            // The user hides their plays, so nobody can say. Never twice comes first.
            logger.LogWarning("Last.fm doesn't show a user's plays. {Count} plays with no answer are not sent again.", plays.Count);
        }
        await Mark(context, plays.Where(p => there == null || there.Contains(p.Play.Timestamp)), ScrobbleState.Sending, ScrobbleState.Done);
        await Mark(context, plays.Where(p => there != null && !there.Contains(p.Play.Timestamp)), ScrobbleState.Sending, null);
        return null;
    }

    private async Task Mark(CoralDbContext context, IEnumerable<ToSend> plays, ScrobbleState? from, ScrobbleState? to)
    {
        var ids = plays.Select(p => p.Id).ToList();
        if (ids.Count == 0) return;
        var now = time.GetUtcNow().UtcDateTime;
        await context.TrackPlays.Where(p => ids.Contains(p.Id) && p.Scrobble == from)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Scrobble, to).SetProperty(p => p.UpdatedAt, now), CancellationToken.None);
    }

    private async Task SessionEnded(LastFmAccounts accounts, ConnectedUser user)
    {
        logger.LogWarning("Last.fm no longer accepts a user's connection. Their plays wait until they connect again.");
        await accounts.SessionEnded(user);
    }

    /// <summary>
    /// The tracks as Last.fm gets them. The artist is the tag as it is in the file: Last.fm has a page for each spelling
    /// ("Malaky &amp; Satl"). Without a tag, the main artists.
    /// </summary>
    private static async Task<Dictionary<Guid, LastFmPlay>> Tracks(CoralDbContext context, IReadOnlyCollection<Guid> ids, CancellationToken ct) =>
        (await context.Tracks.AsNoTracking().Where(t => ids.Contains(t.Id)).Select(t => new
        {
            t.Id, t.Title, t.ArtistTag, t.OwnAlbumArtistTag, t.TrackNumber, t.DurationInSeconds, Album = t.Album.Name,
            Main = t.ArtistLinks.Where(a => a.ArtistWithRole.Role == ArtistRole.Main).OrderBy(a => a.AppearanceOrder).Select(a => a.ArtistWithRole.Artist.Name).ToList(),
        }).ToListAsync(ct)).ToDictionary(t => t.Id, t => new LastFmPlay(
            string.IsNullOrWhiteSpace(t.ArtistTag) ? string.Join(", ", t.Main) : t.ArtistTag, t.Title, t.Album, t.OwnAlbumArtistTag, t.TrackNumber, t.DurationInSeconds, default));

    private static bool NoAnswer(Exception e, CancellationToken ct) => !ct.IsCancellationRequested && LastFmClient.NoAnswer(e);

    /// <summary>Last.fm surely didn't take the plays: it said so, or it was never reached.</summary>
    private static bool NotTaken(Exception e) => e switch
    {
        LastFmException error => error.Code is not (LastFmException.OperationFailed or LastFmException.TemporaryError),
        HttpRequestException http => http.HttpRequestError is HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError
            or HttpRequestError.SecureConnectionError or HttpRequestError.ProxyTunnelError,
        _ => false,
    };
}
