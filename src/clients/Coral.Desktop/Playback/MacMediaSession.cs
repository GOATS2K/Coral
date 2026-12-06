using System.Runtime.InteropServices;
using Avalonia.Threading;

namespace Coral.Desktop.Playback;

/// <summary>
/// macOS Now Playing (Control Center, the lock screen, media keys, AirPods and headphone buttons) through
/// MPRemoteCommandCenter and MPNowPlayingInfoCenter, called over the Objective-C runtime. All calls come from the UI
/// (main) thread, whose run loop has an autorelease pool.
/// </summary>
public sealed unsafe class MacMediaSession : IMediaSession
{
    private const string ObjC = "/usr/lib/libobjc.A.dylib";
    private const string MediaPlayerPath = "/System/Library/Frameworks/MediaPlayer.framework/MediaPlayer";

    [DllImport(ObjC)] private static extern IntPtr objc_getClass(string name);
    [DllImport(ObjC)] private static extern IntPtr sel_registerName(string name);
    [DllImport(ObjC)] private static extern IntPtr objc_allocateClassPair(IntPtr superclass, string name, nint extraBytes);
    [DllImport(ObjC)] private static extern void objc_registerClassPair(IntPtr cls);
    [DllImport(ObjC)] private static extern bool class_addMethod(IntPtr cls, IntPtr sel, IntPtr imp, string types);

    private static readonly IntPtr MsgSend = NativeLibrary.GetExport(NativeLibrary.Load(ObjC), "objc_msgSend");
    private static IntPtr Id(IntPtr o, IntPtr s) => ((delegate* unmanaged<IntPtr, IntPtr, IntPtr>)MsgSend)(o, s);
    private static IntPtr Id(IntPtr o, IntPtr s, IntPtr a) => ((delegate* unmanaged<IntPtr, IntPtr, IntPtr, IntPtr>)MsgSend)(o, s, a);
    private static void Void(IntPtr o, IntPtr s, IntPtr a) => ((delegate* unmanaged<IntPtr, IntPtr, IntPtr, void>)MsgSend)(o, s, a);
    private static void VoidN(IntPtr o, IntPtr s, nint a) => ((delegate* unmanaged<IntPtr, IntPtr, nint, void>)MsgSend)(o, s, a);
    private static void VoidB(IntPtr o, IntPtr s, byte a) => ((delegate* unmanaged<IntPtr, IntPtr, byte, void>)MsgSend)(o, s, a);
    private static double Dbl(IntPtr o, IntPtr s) => ((delegate* unmanaged<IntPtr, IntPtr, double>)MsgSend)(o, s);
    private static IntPtr Sel(string name) => sel_registerName(name);

    private static IntPtr Str(string s)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(s + "\0");
        fixed (byte* p = bytes) return Id(objc_getClass("NSString"), Sel("stringWithUTF8String:"), (IntPtr)p);
    }

    private static IntPtr Num(double d) =>
        ((delegate* unmanaged<IntPtr, IntPtr, double, IntPtr>)MsgSend)(objc_getClass("NSNumber"), Sel("numberWithDouble:"), d);

    private static IntPtr Key(IntPtr lib, string name) => Marshal.ReadIntPtr(NativeLibrary.GetExport(lib, name));

    [StructLayout(LayoutKind.Sequential)] private struct CGSize { public double Width, Height; }
    [StructLayout(LayoutKind.Sequential)] private struct BlockDescriptor { public nuint Reserved, Size; }
    [StructLayout(LayoutKind.Sequential)] private struct BlockLiteral { public IntPtr Isa; public int Flags, Reserved; public IntPtr Invoke, Descriptor; }

    private static MacMediaSession? _current;
    private static IntPtr _image;  // the NSImage the artwork block returns (retained)
    private static IntPtr _artworkBlock;

    private readonly IntPtr _center;
    private readonly IntPtr _target;
    private readonly Dictionary<IntPtr, MediaCommandKind> _actions = [];
    private sealed record Binding(string Property, MediaCommandKind Kind);
    private readonly List<IntPtr> _registered = [];
    private readonly IntPtr _title, _artist, _album, _albumArtist, _trackNumber, _duration, _artwork, _elapsed, _rate, _mediaType;
    private IntPtr _nextCommand;
    private NowPlayingInfo? _track;
    private IntPtr _artworkObject;
    private bool _playing;
    private double _position, _length;

    public event Action<MediaCommand>? Command;

    public MacMediaSession()
    {
        var mp = NativeLibrary.Load(MediaPlayerPath);
        _title = Key(mp, "MPMediaItemPropertyTitle");
        _artist = Key(mp, "MPMediaItemPropertyArtist");
        _album = Key(mp, "MPMediaItemPropertyAlbumTitle");
        _albumArtist = Key(mp, "MPMediaItemPropertyAlbumArtist");
        _trackNumber = Key(mp, "MPMediaItemPropertyAlbumTrackNumber");
        _duration = Key(mp, "MPMediaItemPropertyPlaybackDuration");
        _artwork = Key(mp, "MPMediaItemPropertyArtwork");
        _elapsed = Key(mp, "MPNowPlayingInfoPropertyElapsedPlaybackTime");
        _rate = Key(mp, "MPNowPlayingInfoPropertyPlaybackRate");
        _mediaType = Key(mp, "MPNowPlayingInfoPropertyMediaType");

        _center = Id(objc_getClass("MPNowPlayingInfoCenter"), Sel("defaultCenter"));
        _target = Id(Id(TargetClass(), Sel("alloc")), Sel("init"));
        _current = this;

        var commands = Id(objc_getClass("MPRemoteCommandCenter"), Sel("sharedCommandCenter"));
        Binding[] map =
        [
            new("playCommand", MediaCommandKind.Play), new("pauseCommand", MediaCommandKind.Pause),
            new("togglePlayPauseCommand", MediaCommandKind.Toggle), new("nextTrackCommand", MediaCommandKind.Next),
            new("previousTrackCommand", MediaCommandKind.Previous), new("stopCommand", MediaCommandKind.Stop),
            new("changePlaybackPositionCommand", MediaCommandKind.Seek),
        ];
        foreach (var b in map)
        {
            var command = Id(commands, Sel(b.Property));
            var action = Sel($"coral{b.Kind}:");
            _actions[action] = b.Kind;
            ((delegate* unmanaged<IntPtr, IntPtr, IntPtr, IntPtr, void>)MsgSend)(command, Sel("addTarget:action:"), _target, action);
            VoidB(command, Sel("setEnabled:"), 1);
            _registered.Add(command);
            if (b.Kind == MediaCommandKind.Next) _nextCommand = command;
        }
    }

    /// <summary>An NSObject subclass whose coral…: methods all land in <see cref="OnCommand"/>.</summary>
    private static IntPtr TargetClass()
    {
        var cls = objc_getClass("CoralMediaTarget");
        if (cls != IntPtr.Zero) return cls;
        cls = objc_allocateClassPair(objc_getClass("NSObject"), "CoralMediaTarget", 0);
        var imp = (IntPtr)(delegate* unmanaged<IntPtr, IntPtr, IntPtr, nint>)&OnCommand;
        foreach (var kind in Enum.GetValues<MediaCommandKind>())
            class_addMethod(cls, Sel($"coral{kind}:"), imp, "q@:@");
        objc_registerClassPair(cls);
        return cls;
    }

    [UnmanagedCallersOnly]
    private static nint OnCommand(IntPtr self, IntPtr sel, IntPtr evt)
    {
        if (_current is not { } session || !session._actions.TryGetValue(sel, out var kind)) return 200; // CommandFailed
        var position = kind == MediaCommandKind.Seek ? Dbl(evt, Sel("positionTime")) : 0;
        Dispatcher.UIThread.Post(() => session.Command?.Invoke(new MediaCommand(kind, position)));
        return 0; // MPRemoteCommandHandlerStatusSuccess
    }

    [UnmanagedCallersOnly]
    private static IntPtr ArtworkImage(IntPtr block, CGSize size) => _image;

    /// <summary>A global block (no captures) returning <see cref="_image"/>: MPMediaItemArtwork's request handler.</summary>
    private static IntPtr ArtworkBlock()
    {
        if (_artworkBlock != IntPtr.Zero) return _artworkBlock;
        var descriptor = (BlockDescriptor*)NativeMemory.Alloc((nuint)sizeof(BlockDescriptor));
        *descriptor = new BlockDescriptor { Reserved = 0, Size = (nuint)sizeof(BlockLiteral) };
        var block = (BlockLiteral*)NativeMemory.Alloc((nuint)sizeof(BlockLiteral));
        *block = new BlockLiteral
        {
            Isa = NativeLibrary.GetExport(NativeLibrary.Load("/usr/lib/libSystem.B.dylib"), "_NSConcreteGlobalBlock"),
            Flags = 1 << 28, // BLOCK_IS_GLOBAL
            Invoke = (IntPtr)(delegate* unmanaged<IntPtr, CGSize, IntPtr>)&ArtworkImage,
            Descriptor = (IntPtr)descriptor,
        };
        return _artworkBlock = (IntPtr)block;
    }

    public void SetTrack(NowPlayingInfo? track, byte[]? artwork)
    {
        _track = track;
        if (_artworkObject != IntPtr.Zero)
        {
            Id(_artworkObject, Sel("release"));
            _artworkObject = IntPtr.Zero;
        }
        if (track is not null && artwork is { Length: > 0 }) SetImage(artwork);
        if (track is null)
        {
            Void(_center, Sel("setNowPlayingInfo:"), IntPtr.Zero);
            VoidN(_center, Sel("setPlaybackState:"), 3); // Stopped
            return;
        }
        _length = track.Duration;
        Publish();
    }

    private void SetImage(byte[] bytes)
    {
        IntPtr data;
        fixed (byte* p = bytes)
            data = ((delegate* unmanaged<IntPtr, IntPtr, IntPtr, nuint, IntPtr>)MsgSend)(objc_getClass("NSData"), Sel("dataWithBytes:length:"), (IntPtr)p, (nuint)bytes.Length);
        var image = Id(Id(objc_getClass("NSImage"), Sel("alloc")), Sel("initWithData:"), data);
        if (image == IntPtr.Zero) return;
        if (_image != IntPtr.Zero) Id(_image, Sel("release"));
        _image = image;
        var bounds = new CGSize { Width = 600, Height = 600 };
        _artworkObject = ((delegate* unmanaged<IntPtr, IntPtr, CGSize, IntPtr, IntPtr>)MsgSend)(
            Id(objc_getClass("MPMediaItemArtwork"), Sel("alloc")), Sel("initWithBoundsSize:requestHandler:"), bounds, ArtworkBlock());
    }

    public void SetState(bool playing, double position, double duration, bool canNext)
    {
        VoidB(_nextCommand, Sel("setEnabled:"), canNext ? (byte)1 : (byte)0);
        _playing = playing;
        _position = position;
        if (duration > 0) _length = duration;
        if (_track is not null) Publish();
    }

    private void Publish()
    {
        if (_track is not { } t) return;
        var keys = new List<IntPtr> { _title, _artist, _album, _duration, _elapsed, _rate, _mediaType };
        var values = new List<IntPtr> { Str(t.Title), Str(t.Artist), Str(t.Album), Num(_length), Num(_position), Num(_playing ? 1 : 0), Num(1) /* audio */ };
        if (t.AlbumArtist is { } albumArtist)
        {
            keys.Add(_albumArtist);
            values.Add(Str(albumArtist));
        }
        if (t.TrackNumber > 0)
        {
            keys.Add(_trackNumber);
            values.Add(Num(t.TrackNumber));
        }
        if (_artworkObject != IntPtr.Zero)
        {
            keys.Add(_artwork);
            values.Add(_artworkObject);
        }
        var k = keys.ToArray();
        var v = values.ToArray();
        IntPtr dict;
        fixed (IntPtr* kp = k)
        fixed (IntPtr* vp = v)
            dict = ((delegate* unmanaged<IntPtr, IntPtr, IntPtr*, IntPtr*, nuint, IntPtr>)MsgSend)(
                objc_getClass("NSDictionary"), Sel("dictionaryWithObjects:forKeys:count:"), vp, kp, (nuint)k.Length);
        Void(_center, Sel("setNowPlayingInfo:"), dict);
        VoidN(_center, Sel("setPlaybackState:"), _playing ? 1 : 2); // Playing, Paused
    }

    /// <summary>Tests: the title MPNowPlayingInfoCenter holds, whether artwork is set, and its playback state.</summary>
    internal sealed record ShownInfo(string? Title, bool HasArtwork, nint State, string? AlbumArtist = null, bool NextEnabled = false);

    internal ShownInfo Shown()
    {
        var info = Id(_center, Sel("nowPlayingInfo"));
        var state = ((delegate* unmanaged<IntPtr, IntPtr, nint>)MsgSend)(_center, Sel("playbackState"));
        var nextEnabled = ((delegate* unmanaged<IntPtr, IntPtr, byte>)MsgSend)(_nextCommand, Sel("isEnabled")) != 0;
        if (info == IntPtr.Zero) return new ShownInfo(null, false, state, null, nextEnabled);
        var title = Id(info, Sel("objectForKey:"), _title);
        var utf8 = title == IntPtr.Zero ? IntPtr.Zero : Id(title, Sel("UTF8String"));
        var artwork = Id(info, Sel("objectForKey:"), _artwork);
        var image = artwork == IntPtr.Zero ? IntPtr.Zero
            : ((delegate* unmanaged<IntPtr, IntPtr, CGSize, IntPtr>)MsgSend)(artwork, Sel("imageWithSize:"), new CGSize { Width = 100, Height = 100 });
        return new ShownInfo(Marshal.PtrToStringUTF8(utf8), image != IntPtr.Zero, state, Text(Id(info, Sel("objectForKey:"), _albumArtist)), nextEnabled);
    }

    private static string? Text(IntPtr nsString) => nsString == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(Id(nsString, Sel("UTF8String")));

    /// <summary>Tests: what the command centre does on a press, by sending the action to the registered target.</summary>
    internal nint Press(MediaCommandKind kind) => Id(_target, Sel($"coral{kind}:"), IntPtr.Zero);

    public void Dispose()
    {
        foreach (var command in _registered)
            Void(command, Sel("removeTarget:"), _target);
        Void(_center, Sel("setNowPlayingInfo:"), IntPtr.Zero);
        if (_current == this) _current = null;
    }
}
