using System.Globalization;
using System.Threading.Channels;

namespace Coral.Desktop.Playback;

/// <summary>
/// Audio-only libmpv, set up like the iOS app and the Electron client (gapless, prefetching the next entry). mpv's
/// playlist holds at most the playing entry and the next one.
/// A dedicated thread waits on mpv's events and writes them to an unbounded channel. <see cref="Run"/> reads them on the
/// UI thread, which also sends the commands, so what is loaded has one owner.
/// </summary>
public sealed class MpvEngine : IAudioEngine
{
    /// <summary>An entry in mpv's playlist, with mpv's id for it.</summary>
    private sealed record InPlaylist(AudioEntry Entry, long Id);

    private readonly Mpv _mpv;
    private readonly Channel<MpvEvent> _events = Channel.CreateUnbounded<MpvEvent>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
    private readonly Thread _thread;
    private volatile bool _disposed;

    private InPlaylist? _playing;
    private InPlaylist? _next;
    /// <summary>The entry mpv started last, as far as its events have been read. Right after Play it is still the one before.</summary>
    private long _started;
    /// <summary>The playing entry's file is open.</summary>
    private bool _open;
    /// <summary>The playing entry has ended.</summary>
    private bool _ended;
    /// <summary>Where the playing entry goes once its file is open; null: it just plays from its start.</summary>
    private double? _startAt;
    private bool _paused;

    public MpvEngine()
    {
        try
        {
            _mpv = Mpv.Create() ?? throw StartFailed(null);
        }
        catch (EntryPointNotFoundException e)
        {
            // Found and loaded, but without a function Coral calls: an older libmpv.
            Console.Error.WriteLine($"[Coral] libmpv is missing a function: {e.Message}");
            throw new AudioEngineException(new AudioEngineFailure(AudioEngineProblem.LoadFailed, LibMpv.FileName, [],
                Reason: LoadFailureReason.OlderVersion), e.Message, e);
        }

        Option("vo", "null");
        Option("vid", "no");
        Option("audio-display", "no");
        Option("gapless-audio", "yes");
        Option("prefetch-playlist", "yes");
        Option("audio-buffer", "1.0");
        Option("idle", "yes");
        Option("keep-open", "no");
        Option("cache", "yes");
        Option("demuxer-max-bytes", "64MiB");
        Option("network-timeout", "20");
        Option("user-agent", "Coral Desktop");
        Option("input-default-bindings", "no");
        Option("terminal", "no");
        Option("audio-client-name", "Coral");
        // No user config and no scripts: an audio engine needs none of mpv's Lua/JS extras, and loading LuaJIT
        // inside the .NET process can crash mpv_initialize (seen in the test host).
        Option("config", "no");
        // These exist only in mpv builds with Lua/JS scripting (Homebrew's); Coral's own audio-only build has none.
        ScriptingOption("load-scripts", "no");
        ScriptingOption("ytdl", "no");
        ScriptingOption("osc", "no");
        Option("input-terminal", "no");
        foreach (var builtin in new[] { "auto-profiles", "console", "stats-overlay", "select", "commands", "positioning" })
            ScriptingOption($"load-{builtin}", "no");
        // Linux: Coral's own libmpv does TLS with a bundled mbedTLS that doesn't read the system store, and tls-verify
        // defaults to yes, so without a CA file every https stream is refused. Windows and macOS use the OS store.
        if (OperatingSystem.IsLinux() && CaFile() is { } ca) Option("tls-ca-file", ca);
        if (Environment.GetEnvironmentVariable("CORAL_MPV_AO") is { Length: > 0 } ao) Option("ao", ao);
        Check(_mpv.RequestLog(Environment.GetEnvironmentVariable("CORAL_MPV_LOG") ?? "warn"), "log");
        if (_mpv.Initialize() is var status and < 0)
        {
            var error = LibMpv.Error(status);
            _mpv.Dispose();
            throw StartFailed(error);
        }

        _mpv.ObserveFlag("pause");
        _mpv.ObserveDouble("time-pos");
        _mpv.ObserveDouble("duration");
        _mpv.ObserveFlag("idle-active");
        _mpv.ObserveFlag("paused-for-cache");

        _thread = new Thread(Loop) { Name = "mpv-events", IsBackground = true };
        _thread.Start();
    }

    /// <summary>The distribution's CA bundle: Debian/Ubuntu/Arch/Gentoo, Fedora/RHEL, openSUSE, Alpine and others.</summary>
    internal static string? CaFile() => new[]
    {
        "/etc/ssl/certs/ca-certificates.crt",
        "/etc/pki/tls/certs/ca-bundle.crt",
        "/etc/ssl/ca-bundle.pem",
        "/etc/ssl/cert.pem",
    }.FirstOrDefault(File.Exists);

    private void Option(string name, string value) => Check(_mpv.SetOption(name, value), $"option {name}");

    /// <summary>MPV_ERROR_OPTION_NOT_FOUND: the build doesn't have the feature, so there's nothing to turn off.</summary>
    private const int OptionNotFound = -5;

    private void ScriptingOption(string name, string value)
    {
        var status = _mpv.SetOption(name, value);
        if (status != OptionNotFound) Check(status, $"option {name}");
    }

    /// <summary>Libmpv loaded but didn't start; <paramref name="error"/> is mpv's own error string, if it gave one.</summary>
    private static AudioEngineException StartFailed(string? error) =>
        new(new AudioEngineFailure(AudioEngineProblem.StartFailed, LibMpv.FileName, [], Detail: error),
            $"libmpv didn’t start: {error ?? "mpv_create returned nothing"}");

    private static void Check(int status, string what)
    {
        if (status < 0) Console.Error.WriteLine($"[Coral] mpv {what} failed: {LibMpv.Error(status)}");
    }

    private void Command(params string[] args)
    {
        if (_disposed) return;
        Check(_mpv.Command(args), $"command {args[0]}");
    }

    private void Property(string name, string value)
    {
        if (_disposed) return;
        Check(_mpv.SetProperty(name, value), $"set {name}");
    }

    private static string Text(double number) => number.ToString(CultureInfo.InvariantCulture);

    public void Play(AudioEntry entry, double startAt = 0, bool paused = false)
    {
        _startAt = startAt > 0 ? startAt : null;
        _paused = paused;
        _open = false;
        _ended = false;
        _next = null;
        var hold = paused || _startAt is not null;
        if (hold) PauseMpv(true);
        Command("loadfile", entry.Url.AbsoluteUri, "replace");
        _playing = Added(entry);
        if (!hold) PauseMpv(false);
    }

    public void SetNext(AudioEntry? entry)
    {
        _next = null;
        // Leaves only the playing entry.
        Command("playlist-clear");
        if (entry is null) return;
        Command("loadfile", entry.Url.AbsoluteUri, "append");
        _next = Added(entry);
    }

    /// <summary>The entry that was just loaded: the last one in mpv's playlist.</summary>
    private InPlaylist? Added(AudioEntry entry)
    {
        if (_disposed) return null;
        var last = _mpv.GetInt64("playlist-count") - 1;
        return _mpv.GetInt64($"playlist/{last}/id") is { } id ? new InPlaylist(entry, id) : null;
    }

    public void Stop()
    {
        _playing = null;
        _next = null;
        _open = false;
        Command("stop");
    }

    public void SetPause(bool paused)
    {
        _paused = paused;
        // Playing on waits until it is there (GoToStart)
        if (paused || _startAt is null) PauseMpv(paused);
    }

    private void PauseMpv(bool paused) => Property("pause", paused ? "yes" : "no");

    public void Seek(double seconds)
    {
        if (_open) Command("seek", Text(seconds), "absolute");
        else if (!_ended) _startAt = seconds;
    }

    public void SetRepeatOne(bool repeat) => Property("loop-file", repeat ? "inf" : "no");
    public void SetVolume(double volume) => Property("volume", Text(Math.Clamp(volume, 0, 100)));

    public async Task Run(Action<EngineEvent> report)
    {
        await foreach (var e in _events.Reader.ReadAllAsync())
            if (Read(e) is { } news) report(news);
    }

    /// <summary>What an mpv event means for the entries the player knows; null for nothing.</summary>
    private EngineEvent? Read(MpvEvent e)
    {
        switch (e)
        {
            case MpvEvent.StartFile start:
                _started = start.Entry;
                if (_next?.Id == start.Entry) MoveOn(_next);
                // mpv had already gone on to the next one when the player took it away. The one it set instead plays, or
                // mpv stops and says that it is idle.
                else if (_ended && _next is { } other) Play(other.Entry, paused: _paused);
                else if (_ended) Command("stop");
                return _playing?.Id == start.Entry ? new EngineEvent.Started(_playing.Entry) : null;
            case MpvEvent.FileLoaded when _playing?.Id == _started:
                _open = true;
                GoToStart();
                return new EngineEvent.Loaded(_playing.Entry);
            case MpvEvent.EndFile end when _playing?.Id == end.Entry:
                _open = false;
                _ended = true;
                return end.Error is { } error ? new EngineEvent.Failed(_playing.Entry, error) : new EngineEvent.Ended(_playing.Entry);
            case MpvEvent.EndFile { Error: { } stale }:
                Console.Error.WriteLine($"[Coral] ignored an error from a replaced track: {stale}");
                return null;
            case MpvEvent.Property { Name: "idle-active", Value: true } when _ended && _playing is not null:
                if (_next is null) return new EngineEvent.RanOut(_playing.Entry);
                // The next entry came just after mpv had run out of music.
                Play(_next.Entry, paused: _paused);
                return null;
            // At the end of a track mpv may have no position before it says that the track ended. As 0 it looked like a
            // track cut off at its start, and the player loaded it again.
            case MpvEvent.Property { Name: "time-pos", Value: double seconds } when _open:
                return new EngineEvent.Position(seconds);
            case MpvEvent.Property { Name: "duration", Value: double seconds } when _playing?.Id == _started:
                return new EngineEvent.Duration(seconds);
            case MpvEvent.Property { Name: "pause", Value: bool paused }:
                return new EngineEvent.Paused(paused);
            case MpvEvent.Property { Name: "paused-for-cache", Value: bool waits }:
                return new EngineEvent.Buffering(waits);
            default:
                return null;
        }
    }

    private void MoveOn(InPlaylist next)
    {
        _playing = next;
        _next = null;
        _open = false;
        _ended = false;
        _startAt = null;
        // The entry that ended.
        Command("playlist-remove", "0");
    }

    private void GoToStart()
    {
        if (_startAt is not { } at) return;
        _startAt = null;
        Seek(at);
        PauseMpv(_paused);
    }

    /// <summary>Never waits for the UI thread, which waits for it in <see cref="Dispose"/>.</summary>
    private void Loop()
    {
        while (!_disposed)
        {
            var e = _mpv.WaitEvent();
            if (e is MpvEvent.Shutdown) break;
            if (e is MpvEvent.Log log) Console.Error.WriteLine($"[Coral] mpv[{log.Prefix}] {log.Text}");
            else if (e is not null) _events.Writer.TryWrite(e);
        }
        _events.Writer.TryComplete();
    }

    /// <summary>Longest wait for each step of <see cref="Dispose"/>: an audio device that doesn't answer mustn't keep Coral open.</summary>
    private static readonly TimeSpan StepLimit = TimeSpan.FromSeconds(3);

    /// <summary>
    /// The loop leaves mpv first, and only then the handle goes. mpv frees it without a look at who waits on it: destroyed
    /// under mpv_wait_event, macOS crashed there and Linux hung for good (glibc waits for the condition's last waiter).
    /// </summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        // Also when the loop isn't waiting right now: its next wait then returns at once.
        _mpv.Wakeup();
        if (!_thread.Join(StepLimit))
        {
            Console.Error.WriteLine("[Coral] mpv's event loop didn’t stop: leaving mpv as it is");
            return;
        }
        var destroy = new Thread(_mpv.Dispose) { Name = "mpv-destroy", IsBackground = true };
        destroy.Start();
        if (!destroy.Join(StepLimit)) Console.Error.WriteLine("[Coral] mpv didn’t stop in time");
    }
}
