using System.Threading.Channels;

namespace Coral.Desktop.Playback;

/// <summary>What the audio engine reports. Read in order from <see cref="IAudioEngine.Events"/>.</summary>
public abstract record EngineEvent
{
    public sealed record Pause(bool Paused) : EngineEvent;
    public sealed record TimePos(double Seconds) : EngineEvent;
    public sealed record Duration(double Seconds) : EngineEvent;
    /// <summary>The engine's playlist moved to this entry (-1: none).</summary>
    public sealed record PlaylistPos(int Index) : EngineEvent;
    public sealed record Idle(bool IsIdle) : EngineEvent;
    public sealed record Buffering(bool IsBuffering) : EngineEvent;
    public sealed record FileLoaded : EngineEvent;
    /// <summary>The parts of the file that are loaded, by start. <see cref="ToEnd"/>: the last one reaches the file's end.</summary>
    public sealed record Cached(IReadOnlyList<LoadedRange> Ranges, bool ToEnd) : EngineEvent;
    /// <summary>A file ended; <see cref="Error"/> is set when it couldn't be played. <see cref="Entry"/>: the engine's id for it.</summary>
    public sealed record EndFile(string? Error, long Entry = 0) : EngineEvent;
}

/// <summary>
/// The player's audio backend: a playlist the player keeps at most two entries long (the playing track and the
/// next one, for gapless playback). Commands may be sent from any thread.
/// </summary>
public interface IAudioEngine : IDisposable
{
    ChannelReader<EngineEvent> Events { get; }
    /// <summary>Plays the URL now, replacing the playlist.</summary>
    void Replace(Uri url);
    /// <summary>Adds the URL after the playing entry.</summary>
    void Append(Uri url);
    /// <summary>Removes every entry but the playing one.</summary>
    void ClearUpcoming();
    void RemoveEntry(int index);
    void Stop();
    void SetPause(bool paused);
    void Seek(double seconds);
    void SetLoopFile(bool loop);
    /// <summary>0...100.</summary>
    void SetVolume(double volume);

    /// <summary>
    /// True for an entry a later <see cref="Replace"/> took the place of. Its end (an error, say) can still be queued
    /// after Replace, but it's about a track the player has left.
    /// </summary>
    bool IsReplaced(long entry) => false;
}

/// <summary>
/// Stands in when libmpv can't be loaded (none installed, or the wrong architecture), so the app still opens:
/// the library can be browsed and another device can be played on, but nothing plays here.
/// </summary>
public sealed class NoAudioEngine(AudioEngineFailure? failure = null) : IAudioEngine
{
    /// <summary>Why (the audio engine dialog and the can't-play banner say so); null when that isn't known.</summary>
    public AudioEngineFailure? Failure { get; } = failure;

    private readonly Channel<EngineEvent> _events = Channel.CreateUnbounded<EngineEvent>();

    public ChannelReader<EngineEvent> Events => _events.Reader;
    public void Replace(Uri url) { }
    public void Append(Uri url) { }
    public void ClearUpcoming() { }
    public void RemoveEntry(int index) { }
    public void Stop() { }
    public void SetPause(bool paused) { }
    public void Seek(double seconds) { }
    public void SetLoopFile(bool loop) { }
    public void SetVolume(double volume) { }
    public void Dispose() => _events.Writer.TryComplete();
}
