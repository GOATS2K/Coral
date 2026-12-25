using System.Threading.Channels;
using Coral.Database;
using Coral.Dto.RemoteControl;
using Coral.Services.RemoteControl;
using Microsoft.AspNetCore.SignalR;

namespace Coral.Api.RemoteControl;

/// <summary>
/// Runs <see cref="PlaybackSessions"/> one call at a time, from a channel, and sends each call's messages before
/// taking the next, so every user's pushes arrive in order. A tick every second expires transfers and offline players.
/// </summary>
public class PlaybackCoordinator : BackgroundService
{
    private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(1);

    private readonly Channel<Func<Task>> _work = Channel.CreateUnbounded<Func<Task>>(
        new UnboundedChannelOptions { SingleReader = true });
    private readonly PlaybackSessions _sessions = new();
    private readonly IHubContext<PlaybackHub> _hub;
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<PlaybackCoordinator> _logger;
    private readonly TimeProvider _time;
    private readonly PlayingTracks _playing;

    public PlaybackCoordinator(IHubContext<PlaybackHub> hub, IServiceScopeFactory scopes,
        ILogger<PlaybackCoordinator> logger, TimeProvider time, PlayingTracks playing)
    {
        _playing = playing;
        _hub = hub;
        _scopes = scopes;
        _logger = logger;
        _time = time;
    }

    public static string UserGroup(Guid userId) => $"playback-user:{userId}";
    public static string DeviceGroup(Guid deviceId) => $"playback-device:{deviceId}";

    /// <summary>A device of any user plays. Work that can wait leaves the computer to it.</summary>
    public bool AnyPlaying { get; private set; }

    /// <summary>Runs `change` in turn, sends the messages it returns, and returns its result.</summary>
    public async Task<T> Run<T>(Func<DateTimeOffset, PlaybackSessions, T> change, Func<T, List<PlaybackMessage>> messagesOf)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        await _work.Writer.WriteAsync(async () =>
        {
            T result;
            try
            {
                result = change(_time.GetUtcNow(), _sessions);
            }
            catch (Exception e)
            {
                done.SetException(e);
                return;
            }
            await Send(messagesOf(result));
            done.SetResult(result);
        });
        return await done.Task;
    }

    public Task Run(Func<DateTimeOffset, PlaybackSessions, List<PlaybackMessage>> change) =>
        Run(change, messages => messages);

    /// <summary>The user's devices changed in the database: renamed, removed or signed out.</summary>
    public async Task DevicesChanged(Guid userId)
    {
        var known = await KnownDevices(userId);
        await Run((now, sessions) => sessions.UpdateKnownDevices(userId, known, now));
    }

    public async Task<List<KnownPlaybackDevice>> KnownDevices(Guid userId)
    {
        await using var scope = _scopes.CreateAsyncScope();
        return await PlaybackDevices.Known(scope.ServiceProvider.GetRequiredService<CoralDbContext>(), userId);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var ticks = Tick(stoppingToken);
        await foreach (var work in _work.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                await work();
                // The tag editor writes a waiting file as soon as no device has it open
                _playing.Update(_sessions.OpenTrackIds());
                AnyPlaying = _sessions.AnyPlaying;
            }
            catch (Exception e)
            {
                _logger.LogError(e, "Remote control: a change failed");
            }
        }
        await ticks;
    }

    private async Task Tick(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TickInterval, _time);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
                await _work.Writer.WriteAsync(() => Send(_sessions.Tick(_time.GetUtcNow())), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            // shutting down
        }
    }

    private async Task Send(List<PlaybackMessage> messages)
    {
        foreach (var message in messages)
        {
            var group = message.DeviceId is { } deviceId ? DeviceGroup(deviceId) : UserGroup(message.UserId);
            var clients = _hub.Clients.Group(group);
            try
            {
                if (message.Argument == null)
                    await clients.SendAsync(message.Method);
                else
                    await clients.SendAsync(message.Method, message.Argument);
            }
            catch (Exception e)
            {
                _logger.LogWarning(e, "Remote control: couldn't send {Method}", message.Method);
            }
        }
    }
}
