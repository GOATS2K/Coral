using Coral.Desktop.Api;

namespace Coral.Desktop.Playback;

/// <summary>
/// The play this computer is playing: logs it with its own id when it starts and reports the seconds really heard
/// (PUT api/history/plays/{id}) when it reaches the threshold, on pause and when it ends. The server decides if it
/// counts. Used from the UI thread only (by <see cref="Player"/>), so it has one owner. A failed request is logged
/// and never reaches playback.
/// </summary>
public sealed class PlayReporter(Func<ICoralApi?> api)
{
    /// <summary>A play counts after this many seconds, however long the track (the server's PlayCounting.MaxSeconds).</summary>
    public const int MaxSeconds = 240;

    /// <summary>
    /// The seconds a play of a track this long needs to count: half of it (rounded up), at most 4 minutes. The same
    /// formula as the server's PlayCounting.Threshold (Coral.Services), so the report at the threshold is on time.
    /// </summary>
    public static int Threshold(int durationSeconds) => Math.Min((Math.Max(0, durationSeconds) + 1) / 2, MaxSeconds);

    /// <param name="Logged">The POST: true once the server has the play. Every PUT waits for it.</param>
    private sealed record Play(Guid Id, Guid TrackId, int Threshold, ICoralApi Api, Task<bool> Logged, ListenedTime Time)
    {
        public int Sent { get; set; }
        public bool Counted { get; set; }
    }

    private Play? _play;
    private Task _lastReport = Task.CompletedTask;

    /// <summary>The playing play's id; null when none is being reported.</summary>
    public Guid? PlayId => _play?.Id;

    /// <summary>Seconds heard in the current play.</summary>
    public int Seconds => _play?.Time.Seconds ?? 0;

    /// <summary>A track starts from its beginning: ends the play before, logs a new one with a new id.</summary>
    public void Start(QueueItem item)
    {
        End();
        if (api() is not { } a) return;
        var id = Guid.NewGuid();
        _play = new Play(id, item.Track.Id, Threshold(item.Track.DurationInSeconds), a, Log(a, item, id), new ListenedTime(0));
    }

    /// <summary>The engine reported a position while this computer plays.</summary>
    public void Heard(double position)
    {
        if (_play is not { } p) return;
        p.Time.Heard(position);
        if (p.Counted || p.Time.Seconds < p.Threshold) return;
        p.Counted = true;
        Report();
    }

    /// <summary>
    /// Repeat one: mpv loops the file itself, so the only sign is the position dropping back to the start right
    /// after it was flowing near the end. A user's seek clears <see cref="ListenedTime.Flowing"/>, so it never looks
    /// like a loop.
    /// </summary>
    public bool LoopedBack(double position, double duration) =>
        _play?.Time is { Flowing: true, Last: { } last } && duration > 0 && last >= duration - 2 && position < 2;

    /// <summary>The user seeked: nothing is added for the jump.</summary>
    public void Jumped() => _play?.Time.Jumped();

    /// <summary>Sends the seconds heard so far, when they are more than the last value sent.</summary>
    public void Report()
    {
        if (_play is not { } p) return;
        var seconds = p.Time.Seconds;
        if (seconds <= p.Sent) return;
        p.Sent = seconds;
        _lastReport = Put(p, seconds);
    }

    /// <summary>The play ends (another track, stop, the end of the queue): reports it and forgets it.</summary>
    public Task End()
    {
        Report();
        _play = null;
        return _lastReport;
    }

    /// <summary>
    /// Quitting: sends the report and waits at most <paramref name="wait"/>. The request starts here at once: run on
    /// another thread, it may not reach the request within <paramref name="wait"/> on a busy machine, and then nothing
    /// is sent. It starts with no synchronization context, so no continuation needs the UI thread blocked here.
    /// </summary>
    public void EndNow(TimeSpan wait)
    {
        if (_play is not { } p) return;
        _play = null;
        var seconds = p.Time.Seconds;
        if (seconds <= p.Sent) return;
        p.Sent = seconds;
        var context = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        Task put;
        try
        {
            put = Put(p, seconds);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(context);
        }
        put.Wait(wait);
    }

    /// <summary>
    /// The POST for a queue item: the playlist it was played from and its seed. A seed track wins over a seed playlist
    /// (the server refuses both), and a track that is its own seed (a radio's first track) sends none.
    /// </summary>
    public static LogPlayRequest Request(QueueItem item, Guid id)
    {
        var seedTrack = item.Seed is { } s && s != item.Track.Id ? s : (Guid?)null;
        return new LogPlayRequest
        {
            Id = id,
            TrackId = item.Track.Id,
            PlaylistId = item.Playlist,
            SeedTrackId = seedTrack,
            SeedPlaylistId = seedTrack is null ? item.SeedPlaylist : null,
        };
    }

    private static async Task<bool> Log(ICoralApi api, QueueItem item, Guid id)
    {
        try
        {
            await api.LogPlay(Request(item, id));
            return true;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[Coral] Play log failed for {item.Track.Id} ({e.Message})");
            return false;
        }
    }

    private static async Task Put(Play play, int seconds)
    {
        try
        {
            // The server doesn't know a play whose POST failed.
            if (!await play.Logged) return;
            await play.Api.UpdatePlay(play.Id, seconds);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[Coral] Play time report failed for {play.Id} ({e.Message})");
        }
    }
}
