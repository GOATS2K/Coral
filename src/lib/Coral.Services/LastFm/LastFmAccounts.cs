using System.Text.Json;
using Coral.Database;
using Coral.Database.Models;
using Coral.Dto.Integrations;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services.LastFm;

/// <summary>A user's Last.fm account, as JSON in UserIntegration.Config. A class with no ToString: it holds the session key.</summary>
public sealed class LastFmAccount
{
    public required string Username { get; init; }
    /// <summary>Null when Last.fm no longer accepts it: the user has to connect again.</summary>
    public string? SessionKey { get; init; }
    /// <summary>Plays that started before this (UTC) are not sent.</summary>
    public required DateTime SendFrom { get; init; }
    /// <summary>The user hasn't answered yet if the plays from before the connection should be sent too.</summary>
    public bool Offer { get; init; }
}

public record ConnectedUser(Guid UserId, LastFmAccount Account);

/// <summary>The users' Last.fm accounts, and which of their plays Last.fm should get.</summary>
public class LastFmAccounts(CoralDbContext context, ScrobbleQueue queue, TimeProvider time)
{
    public const string IntegrationName = "LastFm";

    /// <summary>The one rule for how old a play may be: Last.fm takes no older ones. The offer in Settings names it too.</summary>
    public const int MaxAgeDays = 14;

    /// <summary>Last.fm wants tracks longer than this.</summary>
    public const int MinTrackSeconds = 30;

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    /// <summary>The user's plays that Last.fm should get and doesn't have: they count, by the listened time an app sent.</summary>
    public IQueryable<TrackPlay> Waiting(Guid userId, DateTime sendFrom)
    {
        var oldest = Now.AddDays(-MaxAgeDays);
        return context.TrackPlays
            .Where(p => p.UserId == userId && p.Scrobble == null && p.PlayedAt >= sendFrom && p.PlayedAt >= oldest
                && p.ListenedSeconds != null && p.Track.DurationInSeconds > MinTrackSeconds)
            .Where(PlayCounting.Counted);
    }

    public async Task<LastFmDto> Status(Guid userId, bool available)
    {
        var account = available ? await Get(userId) : null;
        var state = !available ? LastFmState.Unavailable
            : queue.SignIns.ContainsKey(userId) ? LastFmState.Waiting
            : account == null ? LastFmState.NotConnected
            : account.SessionKey == null ? LastFmState.Disconnected
            : LastFmState.Connected;
        return new LastFmDto
        {
            State = state,
            Username = account?.Username,
            RecentPlays = state == LastFmState.Connected && account!.Offer
                ? await Waiting(userId, DateTime.MinValue).CountAsync(p => p.PlayedAt < account.SendFrom)
                : null,
            RecentDays = MaxAgeDays,
        };
    }

    public async Task<List<ConnectedUser>> Connected() =>
        (await Rows().ToListAsync()).Select(r => new ConnectedUser(r.UserId, Read(r.Config))).Where(u => u.Account.SessionKey != null).ToList();

    public async Task<LastFmAccount?> Get(Guid userId) =>
        await Rows().Where(r => r.UserId == userId).Select(r => r.Config).SingleOrDefaultAsync() is { } config ? Read(config) : null;

    /// <summary>
    /// The user allowed Coral. The same account after Last.fm ended the connection goes on where it stopped. Any other
    /// starts now, and plays whose answer never came stay with the account they were sent to.
    /// </summary>
    public async Task Connect(Guid userId, LastFmSession session)
    {
        var before = await Get(userId);
        var goesOn = before is { SessionKey: null } && before.Username == session.Username;
        await using var transaction = await context.Database.BeginTransactionAsync();
        if (!goesOn)
            await context.TrackPlays.Where(p => p.UserId == userId && p.Scrobble == ScrobbleState.Sending)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.Scrobble, ScrobbleState.Done));
        await Rows().Where(r => r.UserId == userId).ExecuteDeleteAsync();
        context.UserIntegrations.Add(new UserIntegration
        {
            Id = Guid.NewGuid(), UserId = userId, IntegrationName = IntegrationName, ConfigType = nameof(LastFmAccount),
            Config = JsonSerializer.Serialize(new LastFmAccount
            {
                Username = session.Username, SessionKey = session.Key,
                SendFrom = goesOn ? before!.SendFrom : Now, Offer = !goesOn || before!.Offer,
            }),
        });
        await context.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    /// <summary>Last.fm no longer accepts this session. A newer connection stays.</summary>
    public Task SessionEnded(ConnectedUser user) => Replace(user.UserId, user.Account.SessionKey, a =>
        new LastFmAccount { Username = a.Username, SessionKey = null, SendFrom = a.SendFrom, Offer = a.Offer });

    /// <summary>The user's answer to the offer. False when there is none.</summary>
    public async Task<bool> AnswerOffer(Guid userId, bool send)
    {
        if (await Get(userId) is not { SessionKey: { } session, Offer: true }) return false;
        await Replace(userId, session, a => new LastFmAccount
        {
            Username = a.Username, SessionKey = a.SessionKey, SendFrom = send ? Now.AddDays(-MaxAgeDays) : a.SendFrom,
        });
        return true;
    }

    public Task Disconnect(Guid userId) => Rows().Where(r => r.UserId == userId).ExecuteDeleteAsync();

    /// <summary>Changes the account when it still has this session. It writes only over what it read, so no change is lost.</summary>
    private async Task Replace(Guid userId, string? session, Func<LastFmAccount, LastFmAccount> change)
    {
        while (await Rows().Where(r => r.UserId == userId).Select(r => r.Config).SingleOrDefaultAsync() is { } was && Read(was) is var account && account.SessionKey == session)
        {
            var next = JsonSerializer.Serialize(change(account));
            if (await Rows().Where(r => r.UserId == userId && r.Config == was).ExecuteUpdateAsync(s => s.SetProperty(r => r.Config, next)) == 1) return;
        }
    }

    private IQueryable<UserIntegration> Rows() => context.UserIntegrations.AsNoTracking().Where(r => r.IntegrationName == IntegrationName);

    private static LastFmAccount Read(string config) => JsonSerializer.Deserialize<LastFmAccount>(config)!;
}
