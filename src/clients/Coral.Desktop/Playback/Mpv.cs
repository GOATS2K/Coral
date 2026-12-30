using System.Runtime.InteropServices;

namespace Coral.Desktop.Playback;

/// <summary>The mpv events Coral uses. Entry is mpv's id for a playlist entry; the ids only grow.</summary>
internal abstract record MpvEvent
{
    public sealed record Shutdown : MpvEvent;
    public sealed record Log(string Prefix, string Text) : MpvEvent;
    public sealed record StartFile(long Entry) : MpvEvent;
    public sealed record FileLoaded : MpvEvent;
    /// <summary><see cref="Error"/> is set when the file couldn't be played.</summary>
    public sealed record EndFile(string? Error, long Entry) : MpvEvent;
    /// <summary><see cref="Value"/> is a bool, long or double; null when mpv has none now.</summary>
    public sealed record Property(string Name, object? Value) : MpvEvent;
}

/// <summary>
/// One mpv instance in normal C#. The calls give mpv's status: below 0 is an error (<see cref="LibMpv.Error"/>).
/// Any thread may call it, but only one <see cref="WaitEvent"/>.
/// </summary>
internal sealed class Mpv : IDisposable
{
    private readonly MpvSafeHandle _handle;

    private Mpv(MpvSafeHandle handle) => _handle = handle;

    /// <summary>Null when mpv_create gives nothing.</summary>
    public static Mpv? Create()
    {
        LibMpv.UseResolver();
        var handle = LibMpv.Create();
        return handle.IsInvalid ? null : new Mpv(handle);
    }

    public int Initialize() => LibMpv.Initialize(_handle);
    public int SetOption(string name, string value) => LibMpv.SetOptionString(_handle, name, value);
    public int SetProperty(string name, string value) => LibMpv.SetPropertyString(_handle, name, value);
    public int RequestLog(string minLevel) => LibMpv.RequestLogMessages(_handle, minLevel);
    public long? GetInt64(string name) => LibMpv.GetProperty(_handle, name, LibMpv.FormatInt64, out var value) >= 0 ? value : null;

    public int ObserveFlag(string name) => LibMpv.ObserveProperty(_handle, 0, name, LibMpv.FormatFlag);
    public int ObserveDouble(string name) => LibMpv.ObserveProperty(_handle, 0, name, LibMpv.FormatDouble);

    /// <summary>Runs a command such as "loadfile", url, "append".</summary>
    public int Command(params string[] args) => LibMpv.Command(_handle, [.. args, null]);

    /// <summary>Makes a waiting <see cref="WaitEvent"/>, or else the next one, return at once.</summary>
    public void Wakeup() => LibMpv.Wakeup(_handle);

    /// <summary>Waits for the next event; null after the timeout, a <see cref="Wakeup"/> or an event Coral doesn't use.</summary>
    public MpvEvent? WaitEvent(double timeout = -1)
    {
        // mpv's event lives until the next wait, so everything is copied here.
        var e = Marshal.PtrToStructure<LibMpv.Event>(LibMpv.WaitEvent(_handle, timeout));
        return e.EventId switch
        {
            LibMpv.EventShutdown => new MpvEvent.Shutdown(),
            LibMpv.IdLogMessage => ReadLog(e.Data),
            LibMpv.IdStartFile => new MpvEvent.StartFile(Marshal.PtrToStructure<LibMpv.EventStartFile>(e.Data).PlaylistEntryId),
            LibMpv.EventFileLoaded => new MpvEvent.FileLoaded(),
            LibMpv.IdEndFile => ReadEndFile(e.Data),
            LibMpv.EventPropertyChange => ReadProperty(e.Data),
            _ => null,
        };
    }

    private static MpvEvent.Log ReadLog(IntPtr data)
    {
        var log = Marshal.PtrToStructure<LibMpv.EventLogMessage>(data);
        return new MpvEvent.Log(Marshal.PtrToStringUTF8(log.Prefix) ?? "", Marshal.PtrToStringUTF8(log.Text)?.TrimEnd() ?? "");
    }

    private static MpvEvent.EndFile ReadEndFile(IntPtr data)
    {
        var end = Marshal.PtrToStructure<LibMpv.EventEndFile>(data);
        return new MpvEvent.EndFile(end.Reason == LibMpv.EndFileReasonError ? LibMpv.Error(end.Error) : null, end.PlaylistEntryId);
    }

    private static MpvEvent.Property ReadProperty(IntPtr data)
    {
        var property = Marshal.PtrToStructure<LibMpv.EventProperty>(data);
        object? value = property.Format switch
        {
            LibMpv.FormatFlag => Marshal.ReadInt32(property.Data) != 0,
            LibMpv.FormatInt64 => Marshal.ReadInt64(property.Data),
            LibMpv.FormatDouble => BitConverter.Int64BitsToDouble(Marshal.ReadInt64(property.Data)),
            _ => null,
        };
        return new MpvEvent.Property(Marshal.PtrToStringUTF8(property.Name) ?? "", value);
    }

    /// <summary>Stops mpv, which can take a while. No <see cref="WaitEvent"/> may be waiting (see <see cref="MpvEngine.Dispose"/>).</summary>
    public void Dispose() => _handle.Dispose();
}
