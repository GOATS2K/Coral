using System.Text.Json;
using System.Text.Json.Nodes;
using Coral.Desktop.Api;

namespace Coral.Desktop.Tests;

/// <summary>The app's decoder reads a track's key and mood, and a track from an older server that has neither.</summary>
public class TrackKeyAndMoodDecodeTests
{
    private const string OlderServerTrack = """
        {"id":"51a9f5b9-6e97-4494-b137-e073ac044652","title":"I Wonder","durationInSeconds":261,"trackNumber":23,
         "discNumber":1,"sortIndex":21,"album":{"id":"f68476a5-4d26-448d-9b36-e9700f3541ac","name":"H25PITAL"},
         "artists":[{"role":"Main","id":"8c6d1f3b-5c66-4bde-82ee-24578c2bfc8c","name":"Keeno","favorited":false}],
         "genres":[],"favorited":false,
         "format":{"codec":"flac","bitDepth":16,"sampleRate":44100,"bitrate":995,"channels":2}}
        """;

    [Fact]
    public void OlderServer_HasNoKeyOrMood()
    {
        var track = JsonSerializer.Deserialize<SimpleTrackDto>(OlderServerTrack, CoralApi.Json)!;

        Assert.Null(track.Key);
        Assert.Null(track.Mood);
        Assert.Null(track.Bpm);
        Assert.Null(track.BpmSource);
        Assert.Null(track.Valence);
        Assert.Null(track.Energy);
    }

    [Fact]
    public void KeyAndMood_AreRead()
    {
        var json = JsonNode.Parse(OlderServerTrack)!;
        json["key"] = JsonNode.Parse("""{"camelot":"8A","name":"A minor","source":"Tag"}""");
        json["mood"] = JsonNode.Parse("""{"aggressive":0.75,"relaxed":0.25,"happy":0.5}""");

        var track = JsonSerializer.Deserialize<SimpleTrackDto>(json.ToJsonString(), CoralApi.Json)!;

        Assert.Equal(new TrackKeyDto { Camelot = "8A", Name = "A minor", Source = MusicalKeySource.Tag }, track.Key);
        Assert.Equal(new TrackMoodDto { Aggressive = 0.75, Relaxed = 0.25, Happy = 0.5 }, track.Mood);
    }

    [Fact]
    public void NullKeyAndMood_AreRead()
    {
        var json = JsonNode.Parse(OlderServerTrack)!;
        json["key"] = null;
        json["mood"] = null;

        var track = JsonSerializer.Deserialize<SimpleTrackDto>(json.ToJsonString(), CoralApi.Json)!;

        Assert.Null(track.Key);
        Assert.Null(track.Mood);
    }
}
