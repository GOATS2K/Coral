using System.Threading.Channels;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>Records what the player asks the engine to do; the tests feed it events through Player.Handle.</summary>
internal sealed class FakeEngine : IAudioEngine
{
    private readonly Channel<EngineEvent> _events = Channel.CreateUnbounded<EngineEvent>();
    public List<string> Calls { get; } = [];
    public List<Uri> Playlist { get; } = [];

    public ChannelReader<EngineEvent> Events => _events.Reader;

    /// <summary>Report loaded files and pause changes, like mpv does (read by <see cref="Player.Run"/>).</summary>
    public bool LoadsFiles { get; init; }

    public void Replace(Uri url)
    {
        Calls.Add($"replace {url.AbsolutePath}");
        Playlist.Clear();
        Playlist.Add(url);
        if (LoadsFiles) _events.Writer.TryWrite(new EngineEvent.FileLoaded());
    }

    public void Append(Uri url)
    {
        Calls.Add($"append {url.AbsolutePath}");
        Playlist.Add(url);
    }

    public void ClearUpcoming()
    {
        Calls.Add("clear-upcoming");
        if (Playlist.Count > 1) Playlist.RemoveRange(1, Playlist.Count - 1);
    }

    public void RemoveEntry(int index)
    {
        Calls.Add($"remove {index}");
        Playlist.RemoveAt(index);
    }

    public void Stop() => Calls.Add("stop");
    public void SetPause(bool paused)
    {
        Calls.Add(paused ? "pause" : "play");
        if (LoadsFiles) _events.Writer.TryWrite(new EngineEvent.Pause(paused));
    }
    public void Seek(double seconds) => Calls.Add($"seek {seconds}");
    public void SetLoopFile(bool loop) => Calls.Add($"loop {loop}");
    public void SetVolume(double volume) => Calls.Add($"volume {volume}");
    public void Dispose() { }
}

internal static class Make
{
    public static SimpleTrackDto Track(string title, Guid? album = null, string artist = "Artist", int seconds = 200, string? genre = null) => new()
    {
        Id = Guid.NewGuid(),
        Title = title,
        DurationInSeconds = seconds,
        TrackNumber = 1,
        DiscNumber = 1,
        Album = new SimpleTrackAlbumDto { Id = album ?? Guid.NewGuid(), Name = "Album" },
        Artists = [new ArtistWithRoleDto { Id = Guid.NewGuid(), Name = artist, Favorited = false, Role = ArtistRole.Main }],
        Genre = genre is null ? null : new GenreDto { Id = Guid.NewGuid(), Name = genre },
        Genres = [],
        Favorited = false,
        Format = new AudioFormatDto { SampleRate = 44100, Bitrate = 1000 },
    };

    /// <summary>An API whose stream links are /hls/{trackId}, and whose recommendations are empty.</summary>
    public static ICoralApi Api()
    {
        var api = Substitute.For<ICoralApi>();
        api.Base.Returns(new Uri("http://127.0.0.1:5036/"));
        api.Stream(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(ci => Task.FromResult(new StreamDto
            {
                Link = $"http://localhost:9999/stream/{ci.ArgAt<Guid>(0)}", Delivery = "original", Container = "flac",
                Codec = "flac", SourceCodec = "flac", Transcoded = false,
            }));
        api.RecommendationsForTrack(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<SimpleTrackDto>>([]));
        return api;
    }
}
