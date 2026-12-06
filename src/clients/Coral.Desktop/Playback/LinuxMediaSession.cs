using System.Diagnostics;
using System.Text;
using Avalonia.Threading;
using Tmds.DBus.Protocol;

namespace Coral.Desktop.Playback;

/// <summary>
/// Linux media controls through MPRIS (org.mpris.MediaPlayer2 on the session bus): media keys, the desktop's media
/// widget, playerctl. Shows what macOS and Windows show: title, artist, album, album artist, track number, cover and
/// position; takes play/pause/next/previous/seek. Connecting runs in the background: with no session bus (a bare
/// server, a container), the controls are simply missing and startup never waits for them.
/// </summary>
public sealed class LinuxMediaSession : IMediaSession, IMethodHandler
{
    private const string ObjectPath = "/org/mpris/MediaPlayer2";
    private const string RootInterface = "org.mpris.MediaPlayer2";
    private const string PlayerInterface = "org.mpris.MediaPlayer2.Player";
    private const string PropertiesInterface = "org.freedesktop.DBus.Properties";

    private readonly object _gate = new();
    private readonly string _artFolder;
    private Connection? _connection;
    private bool _disposed;

    // What the controls show (under _gate: set from the UI thread, read on the bus's thread).
    private NowPlayingInfo? _track;
    private string? _artUrl;
    private int _trackNumber;
    private bool _playing;
    private bool _canNext;
    private double _position;
    private long _positionAt = Stopwatch.GetTimestamp();

    public event Action<MediaCommand>? Command;

    public LinuxMediaSession(string artFolder)
    {
        _artFolder = artFolder;
        // Off the UI thread: without DBUS_SESSION_BUS_ADDRESS, finding the bus asks the X server (XOpenDisplay).
        _ = Task.Run(Connect);
    }

    private async Task Connect()
    {
        try
        {
            if (SessionBus() is not { } address)
            {
                Console.Error.WriteLine("[Coral] system media controls unavailable (MPRIS): no session bus");
                return;
            }
            var connection = new Connection(address);
            await connection.ConnectAsync();
            connection.AddMethodHandler(this);
            // One Coral per user, but a second (CORAL_DESKTOP_DATA) instance gets its own name rather than failing.
            var name = await RequestName(connection, "org.mpris.MediaPlayer2.coral")
                ? "org.mpris.MediaPlayer2.coral"
                : $"org.mpris.MediaPlayer2.coral.instance{Environment.ProcessId}";
            if (name != "org.mpris.MediaPlayer2.coral") await RequestName(connection, name);
            lock (_gate)
            {
                if (_disposed)
                {
                    connection.Dispose();
                    return;
                }
                _connection = connection;
            }
            Console.Error.WriteLine($"[Coral] system media controls: MPRIS as {name}");
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[Coral] system media controls unavailable (MPRIS): {e.GetType().Name}: {e.Message}");
        }
    }

    /// <summary>
    /// The session bus's address: DBUS_SESSION_BUS_ADDRESS, else systemd's socket in XDG_RUNTIME_DIR, else none. Not
    /// the library's own lookup, which falls back to X11 autolaunch (and fails on libX11 where there's no X).
    /// </summary>
    internal static string? SessionBus(Func<string, string?>? env = null, Func<string, bool>? exists = null)
    {
        env ??= Environment.GetEnvironmentVariable;
        exists ??= File.Exists;
        if (env("DBUS_SESSION_BUS_ADDRESS") is { Length: > 0 } address) return address;
        // A Linux path: "/" on any system (Path.Combine gave "\bus" when the tests ran on Windows).
        if (env("XDG_RUNTIME_DIR") is { Length: > 0 } runtime && exists($"{runtime.TrimEnd('/')}/bus"))
            return $"unix:path={runtime.TrimEnd('/')}/bus";
        return null;
    }

    /// <summary>True when the name is ours (primary owner).</summary>
    private static async Task<bool> RequestName(Connection connection, string name)
    {
        MessageBuffer message;
        {
            using var writer = connection.GetMessageWriter();
            writer.WriteMethodCallHeader(Connection.DBusServiceName, Connection.DBusObjectPath, Connection.DBusInterface, "RequestName", "su");
            writer.WriteString(name);
            writer.WriteUInt32(4); // DBUS_NAME_FLAG_DO_NOT_QUEUE
            message = writer.CreateMessage();
        }
        var reply = await connection.CallMethodAsync(message, (m, _) => m.GetBodyReader().ReadUInt32());
        return reply == 1; // DBUS_REQUEST_NAME_REPLY_PRIMARY_OWNER
    }

    // MARK: IMediaSession (UI thread)

    public void SetTrack(NowPlayingInfo? track, byte[]? artwork)
    {
        VariantValue metadata;
        string status;
        lock (_gate)
        {
            if (track?.Title != _track?.Title || track?.Album != _track?.Album) _trackNumber++;
            _track = track;
            _artUrl = artwork is null ? null : SaveArt(artwork, _trackNumber);
            metadata = MetadataValue(_track, TrackId(), _artUrl);
            status = Status();
        }
        var loaded = track is not null;
        Changed(PlayerInterface, ("Metadata", metadata), ("PlaybackStatus", status), ("CanPlay", loaded), ("CanPause", loaded),
            ("CanSeek", loaded), ("CanGoPrevious", loaded));
    }

    public void SetState(bool playing, double position, double duration, bool canNext)
    {
        bool jumped, statusChanged, nextChanged;
        lock (_gate)
        {
            // A seek (not the clock running on): players listen for Seeked, not for Position.
            jumped = Math.Abs(PositionNow() - position) > 1.5;
            statusChanged = playing != _playing;
            nextChanged = canNext != _canNext;
            _playing = playing;
            _canNext = canNext;
            _position = position;
            _positionAt = Stopwatch.GetTimestamp();
        }
        if (statusChanged)
        {
            string status;
            lock (_gate) status = Status();
            Changed(PlayerInterface, ("PlaybackStatus", status));
        }
        if (nextChanged) Changed(PlayerInterface, ("CanGoNext", canNext));
        if (jumped) Seeked(position);
    }

    // MARK: State as MPRIS reads it

    private double PositionNow() => _playing ? _position + Stopwatch.GetElapsedTime(_positionAt).TotalSeconds : _position;

    private string Status() => _track is null ? "Stopped" : _playing ? "Playing" : "Paused";

    private string TrackId() => $"/org/coral/track/{_trackNumber}";

    /// <summary>Metadata as the a{sv} the Metadata property holds.</summary>
    internal static VariantValue MetadataValue(NowPlayingInfo? track, string trackId, string? artUrl) =>
        new Dict<string, VariantValue>(Metadata(track, trackId, artUrl)).AsVariantValue();

    /// <summary>The xesam/mpris metadata for a track (empty when nothing is loaded).</summary>
    internal static Dictionary<string, VariantValue> Metadata(NowPlayingInfo? track, string trackId, string? artUrl)
    {
        var m = new Dictionary<string, VariantValue>();
        if (track is null)
        {
            m["mpris:trackid"] = VariantValue.ObjectPath(new ObjectPath("/org/mpris/MediaPlayer2/TrackList/NoTrack"));
            return m;
        }
        m["mpris:trackid"] = VariantValue.ObjectPath(new ObjectPath(trackId));
        m["mpris:length"] = (long)(track.Duration * 1_000_000);
        m["xesam:title"] = track.Title;
        m["xesam:artist"] = VariantValue.Array(new[] { track.Artist });
        m["xesam:album"] = track.Album;
        if (track.AlbumArtist is { } albumArtist) m["xesam:albumArtist"] = VariantValue.Array(new[] { albumArtist });
        if (track.TrackNumber > 0) m["xesam:trackNumber"] = track.TrackNumber;
        if (artUrl is not null) m["mpris:artUrl"] = artUrl;
        return m;
    }

    /// <summary>
    /// The command a Player method asks for, or null for one Coral doesn't take (OpenUri). <paramref name="micros"/> is
    /// Seek's offset or SetPosition's position, in microseconds.
    /// </summary>
    internal static MediaCommand? CommandFor(string member, double now, long micros = 0) => member switch
    {
        "Play" => new MediaCommand(MediaCommandKind.Play),
        "Pause" => new MediaCommand(MediaCommandKind.Pause),
        "PlayPause" => new MediaCommand(MediaCommandKind.Toggle),
        "Stop" => new MediaCommand(MediaCommandKind.Stop),
        "Next" => new MediaCommand(MediaCommandKind.Next),
        "Previous" => new MediaCommand(MediaCommandKind.Previous),
        "Seek" => new MediaCommand(MediaCommandKind.Seek, Math.Max(0, now + micros / 1_000_000.0)),
        "SetPosition" => new MediaCommand(MediaCommandKind.Seek, Math.Max(0, micros / 1_000_000.0)),
        _ => null,
    };

    /// <summary>MPRIS wants the cover as a URL: written to the cache, replacing the previous track's.</summary>
    private string? SaveArt(byte[] bytes, int number)
    {
        try
        {
            Directory.CreateDirectory(_artFolder);
            foreach (var old in Directory.EnumerateFiles(_artFolder, "cover-*")) File.Delete(old);
            var png = bytes.Length > 4 && bytes[0] == 0x89 && bytes[1] == 0x50;
            var path = Path.Combine(_artFolder, $"cover-{number}.{(png ? "png" : "jpg")}");
            File.WriteAllBytes(path, bytes);
            return new Uri(path).AbsoluteUri;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"[Coral] system media controls artwork: {e.Message}");
            return null;
        }
    }

    // MARK: D-Bus (the connection's thread)

    string IMethodHandler.Path => ObjectPath;

    public bool RunMethodHandlerSynchronously(Message message) => true;

    public ValueTask HandleMethodAsync(MethodContext context)
    {
        try
        {
            Handle(context);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[Coral] system media controls (MPRIS) {context.Request.MemberAsString}: {e.GetType().Name}: {e.Message}");
            if (!context.ReplySent && !context.NoReplyExpected) context.ReplyError("org.freedesktop.DBus.Error.Failed", e.Message);
        }
        return ValueTask.CompletedTask;
    }

    private void Handle(MethodContext context)
    {
        var request = context.Request;
        if (context.IsDBusIntrospectRequest)
        {
            context.ReplyIntrospectXml([Encoding.UTF8.GetBytes(RootXml), Encoding.UTF8.GetBytes(PlayerXml), Encoding.UTF8.GetBytes(PropertiesXml)]);
            return;
        }
        var iface = request.InterfaceAsString;
        var member = request.MemberAsString ?? "";
        if (iface == PropertiesInterface)
        {
            var reader = request.GetBodyReader();
            var target = reader.ReadString();
            switch (member)
            {
                case "Get":
                {
                    var props = Properties(target);
                    var name = reader.ReadString();
                    if (!props.TryGetValue(name, out var value))
                    {
                        context.ReplyError("org.freedesktop.DBus.Error.UnknownProperty", $"No property {name} on {target}");
                        return;
                    }
                    using var writer = context.CreateReplyWriter("v");
                    writer.WriteVariant(value);
                    context.Reply(writer.CreateMessage());
                    return;
                }
                case "GetAll":
                {
                    using var writer = context.CreateReplyWriter("a{sv}");
                    writer.WriteDictionary(Properties(target));
                    context.Reply(writer.CreateMessage());
                    return;
                }
                case "Set":
                {
                    // Volume, Rate, Shuffle, LoopStatus: Coral's own controls set those. Accepted and ignored.
                    using var writer = context.CreateReplyWriter(null);
                    context.Reply(writer.CreateMessage());
                    return;
                }
            }
            return; // unknown: the library answers UnknownMethod
        }
        if (iface == RootInterface)
        {
            // Raise and Quit: CanRaise and CanQuit are false.
            using var writer = context.CreateReplyWriter(null);
            context.Reply(writer.CreateMessage());
            return;
        }
        if (iface != PlayerInterface) return;

        double now;
        lock (_gate) now = PositionNow();
        // The message is only valid during the call: read the arguments now.
        long micros = 0;
        var body = request.GetBodyReader();
        if (member == "Seek") micros = body.ReadInt64();
        else if (member == "SetPosition")
        {
            body.ReadObjectPathAsString();
            micros = body.ReadInt64();
        }
        var command = CommandFor(member, now, micros);
        using (var writer = context.CreateReplyWriter(null)) context.Reply(writer.CreateMessage());
        if (command is not null) Dispatcher.UIThread.Post(() => Command?.Invoke(command));
    }

    private Dictionary<string, VariantValue> Properties(string iface)
    {
        if (iface == RootInterface)
            return new()
            {
                ["CanQuit"] = false,
                ["CanRaise"] = false,
                ["HasTrackList"] = false,
                ["Identity"] = "Coral",
                ["DesktopEntry"] = "coral",
                ["SupportedUriSchemes"] = VariantValue.Array(System.Array.Empty<string>()),
                ["SupportedMimeTypes"] = VariantValue.Array(System.Array.Empty<string>()),
            };
        if (iface != PlayerInterface) return [];
        lock (_gate)
        {
            var loaded = _track is not null;
            return new()
            {
                ["PlaybackStatus"] = Status(),
                ["Rate"] = 1.0,
                ["MinimumRate"] = 1.0,
                ["MaximumRate"] = 1.0,
                ["Volume"] = 1.0,
                ["Position"] = (long)(PositionNow() * 1_000_000),
                ["Metadata"] = MetadataValue(_track, TrackId(), _artUrl),
                ["CanGoNext"] = _canNext,
                ["CanGoPrevious"] = loaded,
                ["CanPlay"] = loaded,
                ["CanPause"] = loaded,
                ["CanSeek"] = loaded,
                ["CanControl"] = true,
            };
        }
    }

    /// <summary>org.freedesktop.DBus.Properties.PropertiesChanged for the given values.</summary>
    private void Changed(string iface, params (string Name, VariantValue Value)[] values)
    {
        Connection? connection;
        lock (_gate) connection = _connection;
        if (connection is null) return;
        try
        {
            using var writer = connection.GetMessageWriter();
            writer.WriteSignalHeader(null, ObjectPath, PropertiesInterface, "PropertiesChanged", "sa{sv}as");
            writer.WriteString(iface);
            writer.WriteDictionary(values.Select(v => KeyValuePair.Create(v.Name, v.Value)));
            writer.WriteArray(System.Array.Empty<string>());
            connection.TrySendMessage(writer.CreateMessage());
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[Coral] system media controls (MPRIS) signal: {e.GetType().Name}: {e.Message}");
        }
    }

    private void Seeked(double position)
    {
        Connection? connection;
        lock (_gate) connection = _connection;
        if (connection is null) return;
        try
        {
            using var writer = connection.GetMessageWriter();
            writer.WriteSignalHeader(null, ObjectPath, PlayerInterface, "Seeked", "x");
            writer.WriteInt64((long)(position * 1_000_000));
            connection.TrySendMessage(writer.CreateMessage());
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[Coral] system media controls (MPRIS) seeked: {e.GetType().Name}: {e.Message}");
        }
    }

    public void Dispose()
    {
        Connection? connection;
        lock (_gate)
        {
            _disposed = true;
            connection = _connection;
            _connection = null;
        }
        connection?.Dispose();
    }

    private const string RootXml = """
        <interface name="org.mpris.MediaPlayer2">
          <method name="Raise"/>
          <method name="Quit"/>
          <property name="CanQuit" type="b" access="read"/>
          <property name="CanRaise" type="b" access="read"/>
          <property name="HasTrackList" type="b" access="read"/>
          <property name="Identity" type="s" access="read"/>
          <property name="DesktopEntry" type="s" access="read"/>
          <property name="SupportedUriSchemes" type="as" access="read"/>
          <property name="SupportedMimeTypes" type="as" access="read"/>
        </interface>
        """;

    private const string PlayerXml = """
        <interface name="org.mpris.MediaPlayer2.Player">
          <method name="Next"/>
          <method name="Previous"/>
          <method name="Pause"/>
          <method name="PlayPause"/>
          <method name="Stop"/>
          <method name="Play"/>
          <method name="Seek"><arg direction="in" name="Offset" type="x"/></method>
          <method name="SetPosition"><arg direction="in" name="TrackId" type="o"/><arg direction="in" name="Position" type="x"/></method>
          <method name="OpenUri"><arg direction="in" name="Uri" type="s"/></method>
          <signal name="Seeked"><arg name="Position" type="x"/></signal>
          <property name="PlaybackStatus" type="s" access="read"/>
          <property name="Rate" type="d" access="readwrite"/>
          <property name="Metadata" type="a{sv}" access="read"/>
          <property name="Volume" type="d" access="readwrite"/>
          <property name="Position" type="x" access="read"/>
          <property name="MinimumRate" type="d" access="read"/>
          <property name="MaximumRate" type="d" access="read"/>
          <property name="CanGoNext" type="b" access="read"/>
          <property name="CanGoPrevious" type="b" access="read"/>
          <property name="CanPlay" type="b" access="read"/>
          <property name="CanPause" type="b" access="read"/>
          <property name="CanSeek" type="b" access="read"/>
          <property name="CanControl" type="b" access="read"/>
        </interface>
        """;

    private const string PropertiesXml = """
        <interface name="org.freedesktop.DBus.Properties">
          <method name="Get"><arg direction="in" type="s"/><arg direction="in" type="s"/><arg direction="out" type="v"/></method>
          <method name="GetAll"><arg direction="in" type="s"/><arg direction="out" type="a{sv}"/></method>
          <method name="Set"><arg direction="in" type="s"/><arg direction="in" type="s"/><arg direction="in" type="v"/></method>
          <signal name="PropertiesChanged"><arg type="s"/><arg type="a{sv}"/><arg type="as"/></signal>
        </interface>
        """;
}
