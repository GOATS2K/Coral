using Coral.Desktop.Playback;
using Tmds.DBus.Protocol;

namespace Coral.Desktop.Tests;

/// <summary>MPRIS (Linux media controls): what's published for a track and what each Player method asks of Coral.</summary>
public class LinuxMediaSessionTests
{
    [Fact]
    public void ATrackPublishesTheSameFieldsAsMacAndWindows()
    {
        var info = new NowPlayingInfo("Lil Souljah", "Lenzman, Slay", "Earth Tones", 245.5, "Lenzman", 7);
        var m = LinuxMediaSession.Metadata(info, "/org/coral/track/3", "file:///tmp/cover-3.jpg");
        Assert.Equal("/org/coral/track/3", m["mpris:trackid"].GetObjectPathAsString());
        Assert.Equal(245_500_000, m["mpris:length"].GetInt64());
        Assert.Equal("Lil Souljah", m["xesam:title"].GetString());
        Assert.Equal(["Lenzman, Slay"], m["xesam:artist"].GetArray<string>());
        Assert.Equal("Earth Tones", m["xesam:album"].GetString());
        Assert.Equal(["Lenzman"], m["xesam:albumArtist"].GetArray<string>());
        Assert.Equal(7, m["xesam:trackNumber"].GetInt32());
        Assert.Equal("file:///tmp/cover-3.jpg", m["mpris:artUrl"].GetString());
        // As the Metadata property's a{sv}: every value fits the dictionary's signature.
        Assert.Equal(8, LinuxMediaSession.MetadataValue(info, "/org/coral/track/3", "file:///tmp/cover-3.jpg").Count);
    }

    [Fact]
    public void NothingLoadedIsTheNoTrackId()
    {
        var m = LinuxMediaSession.Metadata(null, "/org/coral/track/1", null);
        Assert.Equal("/org/mpris/MediaPlayer2/TrackList/NoTrack", Assert.Single(m).Value.GetObjectPathAsString());
        // Not loaded yet: no album artist, no number, no cover.
        var bare = LinuxMediaSession.Metadata(new NowPlayingInfo("A", "B", "C", 10), "/org/coral/track/1", null);
        Assert.DoesNotContain("xesam:albumArtist", bare.Keys);
        Assert.DoesNotContain("xesam:trackNumber", bare.Keys);
        Assert.DoesNotContain("mpris:artUrl", bare.Keys);
    }

    [Theory]
    [InlineData("Play", MediaCommandKind.Play)]
    [InlineData("Pause", MediaCommandKind.Pause)]
    [InlineData("PlayPause", MediaCommandKind.Toggle)]
    [InlineData("Stop", MediaCommandKind.Stop)]
    [InlineData("Next", MediaCommandKind.Next)]
    [InlineData("Previous", MediaCommandKind.Previous)]
    public void PlayerMethodsAreCommands(string member, MediaCommandKind kind) =>
        Assert.Equal(new MediaCommand(kind), LinuxMediaSession.CommandFor(member, 30));

    [Fact]
    public void SeekIsRelativeAndSetPositionAbsoluteInMicroseconds()
    {
        Assert.Equal(new MediaCommand(MediaCommandKind.Seek, 40), LinuxMediaSession.CommandFor("Seek", 30, 10_000_000));
        Assert.Equal(new MediaCommand(MediaCommandKind.Seek, 0), LinuxMediaSession.CommandFor("Seek", 3, -10_000_000));
        Assert.Equal(new MediaCommand(MediaCommandKind.Seek, 12.5), LinuxMediaSession.CommandFor("SetPosition", 30, 12_500_000));
        Assert.Null(LinuxMediaSession.CommandFor("OpenUri", 30));
    }
}
