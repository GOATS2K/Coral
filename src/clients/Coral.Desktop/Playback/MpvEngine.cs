using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading.Channels;

namespace Coral.Desktop.Playback;

/// <summary>
/// Audio-only libmpv, set up like the iOS app and the Electron client (gapless, prefetching the next entry).
/// A dedicated thread waits on mpv's events and writes them to an unbounded channel; the player reads them on the
/// UI thread.
/// </summary>
public sealed unsafe class MpvEngine : IAudioEngine
{
    private readonly IntPtr _ctx;
    private readonly Channel<EngineEvent> _events = Channel.CreateUnbounded<EngineEvent>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
    private readonly Thread _thread;
    private volatile bool _disposed;
    /// <summary>The entry the last Replace loaded (mpv's playlist entry ids only grow).</summary>
    private long _replacedId;

    public bool IsReplaced(long entry) => entry > 0 && entry < Interlocked.Read(ref _replacedId);

    public ChannelReader<EngineEvent> Events => _events.Reader;

    public MpvEngine()
    {
        LibMpv.UseResolver();
        try
        {
            _ctx = LibMpv.Create();
        }
        catch (EntryPointNotFoundException e)
        {
            // Found and loaded, but without a function Coral calls: an older libmpv.
            Console.Error.WriteLine($"[Coral] libmpv is missing a function: {e.Message}");
            throw new AudioEngineException(new AudioEngineFailure(AudioEngineProblem.LoadFailed, LibMpv.FileName, [],
                Reason: LoadFailureReason.OlderVersion), e.Message, e);
        }
        if (_ctx == IntPtr.Zero) throw StartFailed(null);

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
        Check(LibMpv.RequestLogMessages(_ctx, Environment.GetEnvironmentVariable("CORAL_MPV_LOG") ?? "warn"), "log");
        if (LibMpv.Initialize(_ctx) is var status and < 0)
        {
            var error = LibMpv.Error(status);
            LibMpv.TerminateDestroy(_ctx);
            throw StartFailed(error);
        }

        LibMpv.ObserveProperty(_ctx, 1, "pause", LibMpv.FormatFlag);
        LibMpv.ObserveProperty(_ctx, 2, "time-pos", LibMpv.FormatDouble);
        LibMpv.ObserveProperty(_ctx, 3, "duration", LibMpv.FormatDouble);
        LibMpv.ObserveProperty(_ctx, 4, "playlist-pos", LibMpv.FormatInt64);
        LibMpv.ObserveProperty(_ctx, 5, "idle-active", LibMpv.FormatFlag);
        LibMpv.ObserveProperty(_ctx, 6, "paused-for-cache", LibMpv.FormatFlag);
        // Only says that it changed. The loop reads it then, so a value from the last file can't wait in mpv's queue.
        LibMpv.ObserveProperty(_ctx, 7, CacheState, LibMpv.FormatNone);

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

    private void Option(string name, string value) => Check(LibMpv.SetOptionString(_ctx, name, value), $"option {name}");

    /// <summary>MPV_ERROR_OPTION_NOT_FOUND: the build doesn't have the feature, so there's nothing to turn off.</summary>
    private const int OptionNotFound = -5;

    private void ScriptingOption(string name, string value)
    {
        var status = LibMpv.SetOptionString(_ctx, name, value);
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
        Check(LibMpv.Command(_ctx, args), $"command {args[0]}");
    }

    public void Replace(Uri url)
    {
        Command("loadfile", url.AbsoluteUri, "replace");
        if (_disposed) return;
        long id = 0;
        if (LibMpv.GetProperty(_ctx, "playlist/0/id", LibMpv.FormatInt64, &id) >= 0) Interlocked.Exchange(ref _replacedId, id);
    }
    public void Append(Uri url) => Command("loadfile", url.AbsoluteUri, "append");
    public void ClearUpcoming() => Command("playlist-clear");
    public void RemoveEntry(int index) => Command("playlist-remove", index.ToString(CultureInfo.InvariantCulture));
    public void Stop() => Command("stop");
    public void Seek(double seconds) => Command("seek", seconds.ToString(CultureInfo.InvariantCulture), "absolute");
    public void SetLoopFile(bool loop) => Property("loop-file", loop ? "inf" : "no");
    public void SetVolume(double volume) => Property("volume", Math.Clamp(volume, 0, 100).ToString(CultureInfo.InvariantCulture));

    public void SetPause(bool paused)
    {
        if (_disposed) return;
        var flag = paused ? 1 : 0;
        Check(LibMpv.SetProperty(_ctx, "pause", LibMpv.FormatFlag, &flag), "set pause");
    }

    private void Property(string name, string value)
    {
        if (_disposed) return;
        Check(LibMpv.SetPropertyString(_ctx, name, value), $"set {name}");
    }

    private const string CacheState = "demuxer-cache-state";

    /// <summary>Never waits for the UI thread, which waits for it in <see cref="Dispose"/>.</summary>
    private void Loop()
    {
        var w = _events.Writer;
        var cached = new CachedRanges();
        while (!_disposed)
        {
            var ev = LibMpv.WaitEvent(_ctx, -1);
            if (ev == null) continue;
            switch (ev->EventId)
            {
                case LibMpv.EventShutdown:
                    w.TryComplete();
                    return;
                case LibMpv.IdLogMessage:
                    var log = (LibMpv.EventLogMessage*)ev->Data;
                    Console.Error.WriteLine($"[Coral] mpv[{Marshal.PtrToStringUTF8(log->Prefix)}] {Marshal.PtrToStringUTF8(log->Text)?.TrimEnd()}");
                    break;
                case LibMpv.EventFileLoaded:
                    w.TryWrite(new EngineEvent.FileLoaded());
                    if (cached.Next(LibMpv.GetString(_ctx, CacheState), newFile: true) is { } first) w.TryWrite(first);
                    break;
                case LibMpv.IdEndFile:
                    var end = (LibMpv.EventEndFile*)ev->Data;
                    w.TryWrite(new EngineEvent.EndFile(end->Reason == LibMpv.EndFileReasonError ? LibMpv.Error(end->Error) : null, end->PlaylistEntryId));
                    break;
                case LibMpv.EventPropertyChange:
                    var p = (LibMpv.EventProperty*)ev->Data;
                    var has = p->Format != LibMpv.FormatNone && p->Data != IntPtr.Zero;
                    EngineEvent? e = ev->ReplyUserdata switch
                    {
                        1 when has => new EngineEvent.Pause(*(int*)p->Data != 0),
                        // At the end of a track mpv may have no position before it says that the track ended. As 0 it
                        // looked like a track cut off at its start, and the player loaded it again.
                        2 when has => new EngineEvent.TimePos(*(double*)p->Data),
                        3 => new EngineEvent.Duration(has ? *(double*)p->Data : 0),
                        4 => new EngineEvent.PlaylistPos(has ? (int)*(long*)p->Data : -1),
                        5 when has => new EngineEvent.Idle(*(int*)p->Data != 0),
                        6 when has => new EngineEvent.Buffering(*(int*)p->Data != 0),
                        7 => cached.Next(LibMpv.GetString(_ctx, CacheState)),
                        _ => null,
                    };
                    if (e is not null) w.TryWrite(e);
                    break;
            }
        }
        w.TryComplete();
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
        LibMpv.Wakeup(_ctx);
        if (!_thread.Join(StepLimit))
        {
            Console.Error.WriteLine("[Coral] mpv's event loop didn’t stop: leaving mpv as it is");
            return;
        }
        var destroy = new Thread(() => LibMpv.TerminateDestroy(_ctx)) { Name = "mpv-destroy", IsBackground = true };
        destroy.Start();
        if (!destroy.Join(StepLimit)) Console.Error.WriteLine("[Coral] mpv didn’t stop in time");
    }
}
