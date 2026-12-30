namespace Coral.Desktop.Playback;

/// <summary>One time a track is loaded. The same track twice in the queue gives two of these.</summary>
public sealed class AudioEntry(Uri url)
{
    public Uri Url { get; } = url;
}

/// <summary>What the audio engine reports to <see cref="IAudioEngine.Run"/>, in order.</summary>
public abstract record EngineEvent
{
    /// <summary>It's this entry's turn, after Play or because the one before it ended. Comes before its other events.</summary>
    public sealed record Started(AudioEntry Entry) : EngineEvent;
    /// <summary>The entry's file is open: it can be heard now.</summary>
    public sealed record Loaded(AudioEntry Entry) : EngineEvent;
    /// <summary>
    /// The entry's file ended, or its stream was cut off. Its last second or so can still be playing: pausing now would
    /// cut it off.
    /// </summary>
    public sealed record Ended(AudioEntry Entry) : EngineEvent;
    /// <summary>The entry has been heard to its end, and nothing follows it.</summary>
    public sealed record RanOut(AudioEntry Entry) : EngineEvent;
    /// <summary>The entry couldn't be played.</summary>
    public sealed record Failed(AudioEntry Entry, string Error) : EngineEvent;

    public sealed record Position(double Seconds) : EngineEvent;
    public sealed record Duration(double Seconds) : EngineEvent;
    public sealed record Paused(bool IsPaused) : EngineEvent;
    public sealed record Buffering(bool IsBuffering) : EngineEvent;
}

/// <summary>
/// The player's audio backend: the entry that plays, and the one that follows it without a gap. Commands are sent from
/// the thread that called <see cref="Run"/> (the UI thread). An entry that Play, SetNext or Stop took away is never
/// reported again.
/// </summary>
public interface IAudioEngine : IDisposable
{
    /// <summary>Reports events on the calling thread until the engine shuts down.</summary>
    Task Run(Action<EngineEvent> report);
    /// <summary>
    /// Plays this now, in place of everything loaded. With <paramref name="startAt"/> it is paused until the file is
    /// open and the engine has gone there.
    /// </summary>
    void Play(AudioEntry entry, double startAt = 0, bool paused = false);
    /// <summary>What follows the playing entry; null for nothing. Takes the place of the one set before.</summary>
    void SetNext(AudioEntry? entry);
    void Stop();
    void SetPause(bool paused);
    /// <summary>Before the file is open: it starts there.</summary>
    void Seek(double seconds);
    void SetRepeatOne(bool repeat);
    /// <summary>0...100.</summary>
    void SetVolume(double volume);
}

/// <summary>
/// Stands in when libmpv can't be loaded (none installed, or the wrong architecture), so the app still opens:
/// the library can be browsed and another device can be played on, but nothing plays here.
/// </summary>
public sealed class NoAudioEngine(AudioEngineFailure? failure = null) : IAudioEngine
{
    /// <summary>Why (the audio engine dialog and the can't-play banner say so); null when that isn't known.</summary>
    public AudioEngineFailure? Failure { get; } = failure;

    public Task Run(Action<EngineEvent> report) => Task.CompletedTask;
    public void Play(AudioEntry entry, double startAt = 0, bool paused = false) { }
    public void SetNext(AudioEntry? entry) { }
    public void Stop() { }
    public void SetPause(bool paused) { }
    public void Seek(double seconds) { }
    public void SetRepeatOne(bool repeat) { }
    public void SetVolume(double volume) { }
    public void Dispose() { }
}
