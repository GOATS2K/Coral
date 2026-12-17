using Coral.Database.Models;
using Coral.Dto.Mapping;
using Coral.Dto.Models;
using Coral.TestProviders;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Coral.Dto.Tests;

public class TrackKeyAndMoodTests(DatabaseFixture fixture) : TransactionTestBase(fixture)
{
    private static readonly TrackKeyDto TagKey = new() { Camelot = "8A", Name = "A minor", Source = MusicalKeySource.Tag };
    private static readonly TrackKeyDto EstimatedKey = new() { Camelot = "3B", Name = "Db major", Source = MusicalKeySource.Estimated };
    private static readonly TrackMoodDto Mood = new() { Aggressive = 0.75f, Relaxed = 0.25f, Happy = 0.5f };

    /// <summary>Three tracks: a tag key, mood and BPM, an estimated key and BPM and no mood, and none of them.</summary>
    private async Task<(Track Tagged, Track Estimated, Track Unknown)> Arrange()
    {
        var tagged = TestDatabase.Believe;
        tagged.MusicalKey = "8A";
        tagged.MusicalKeySource = MusicalKeySource.Tag;
        tagged.MoodAggressive = 0.75f;
        tagged.MoodRelaxed = 0.25f;
        tagged.MoodHappy = 0.5f;
        tagged.Bpm = 174.0;
        tagged.BpmSource = BpmSource.Tag;

        var estimated = TestDatabase.LilSouljah;
        estimated.MusicalKey = "3B";
        estimated.MusicalKeySource = MusicalKeySource.Estimated;
        estimated.Bpm = 128.0;
        estimated.BpmSource = BpmSource.Estimated;

        var unknown = TestDatabase.Fuwarin;
        await TestDatabase.Context.SaveChangesAsync();
        return (tagged, estimated, unknown);
    }

    /// <summary>The track with everything the in-memory mapping reads.</summary>
    private Track Loaded(Guid id) => TestDatabase.Context.Tracks
        .Include(t => t.ArtistLinks).ThenInclude(l => l.ArtistWithRole).ThenInclude(a => a.Artist)
        .Include(t => t.GenreLinks).ThenInclude(l => l.Genre)
        .Include(t => t.AudioFile).ThenInclude(f => f.AudioMetadata)
        .Include(t => t.Album).ThenInclude(a => a.ArtistLinks).ThenInclude(l => l.ArtistWithRole).ThenInclude(a => a.Artist)
        .Include(t => t.Album).ThenInclude(a => a.Favorites)
        .AsSplitQuery()
        .Single(t => t.Id == id);

    [Fact]
    public async Task SimpleTrackDto_ProjectedAndInMemory_GiveTheSameKeyMoodAndBpm()
    {
        var (tagged, estimated, unknown) = await Arrange();
        var ids = new[] { tagged.Id, estimated.Id, unknown.Id };

        var projected = TestDatabase.Context.Tracks.Where(t => ids.Contains(t.Id)).ProjectToSimpleTrackDto()
            .ToDictionary(t => t.Id);

        foreach (var (track, key, mood, bpm, bpmSource) in new[]
                 {
                     (tagged, TagKey, Mood, (double?)174.0, (BpmSource?)BpmSource.Tag),
                     (estimated, EstimatedKey, null, 128.0, BpmSource.Estimated),
                     (unknown, null, null, null, null),
                 })
        {
            var inMemory = DtoMapper.ToSimpleTrackDto(Loaded(track.Id));
            Assert.Equal(key, projected[track.Id].Key);
            Assert.Equal(mood, projected[track.Id].Mood);
            Assert.Equal(key, inMemory.Key);
            Assert.Equal(mood, inMemory.Mood);
            Assert.Equal(bpm, projected[track.Id].Bpm);
            Assert.Equal(bpm, inMemory.Bpm);
            Assert.Equal(bpmSource, projected[track.Id].BpmSource);
            Assert.Equal(bpmSource, inMemory.BpmSource);
        }
    }

    [Fact]
    public async Task TrackDto_ProjectedAndInMemory_GiveTheSameKeyMoodAndBpm()
    {
        var (tagged, estimated, unknown) = await Arrange();
        var ids = new[] { tagged.Id, estimated.Id, unknown.Id };

        var projected = TestDatabase.Context.Tracks.Where(t => ids.Contains(t.Id)).ProjectToTrackDto()
            .ToDictionary(t => t.Id);

        foreach (var (track, key, mood, bpm, bpmSource) in new[]
                 {
                     (tagged, TagKey, Mood, (double?)174.0, (BpmSource?)BpmSource.Tag),
                     (estimated, EstimatedKey, null, 128.0, BpmSource.Estimated),
                     (unknown, null, null, null, null),
                 })
        {
            var inMemory = DtoMapper.ToTrackDto(Loaded(track.Id));
            Assert.Equal(key, projected[track.Id].Key);
            Assert.Equal(mood, projected[track.Id].Mood);
            Assert.Equal(key, inMemory.Key);
            Assert.Equal(mood, inMemory.Mood);
            Assert.Equal(bpm, projected[track.Id].Bpm);
            Assert.Equal(bpm, inMemory.Bpm);
            Assert.Equal(bpmSource, projected[track.Id].BpmSource);
            Assert.Equal(bpmSource, inMemory.BpmSource);
        }
    }

    [Fact]
    public async Task ValenceAndEnergy_ProjectedAndInMemory_InBothDtos()
    {
        var rated = TestDatabase.Believe;
        rated.Valence = 6.4f;
        rated.Energy = 3.1f;
        var unrated = TestDatabase.Fuwarin;
        await TestDatabase.Context.SaveChangesAsync();
        var ids = new[] { rated.Id, unrated.Id };

        var simple = TestDatabase.Context.Tracks.Where(t => ids.Contains(t.Id)).ProjectToSimpleTrackDto()
            .ToDictionary(t => t.Id);
        var full = TestDatabase.Context.Tracks.Where(t => ids.Contains(t.Id)).ProjectToTrackDto()
            .ToDictionary(t => t.Id);

        foreach (var (track, valence, energy) in new[] { (rated, (float?)6.4f, (float?)3.1f), (unrated, null, null) })
        {
            var simpleInMemory = DtoMapper.ToSimpleTrackDto(Loaded(track.Id));
            var fullInMemory = DtoMapper.ToTrackDto(Loaded(track.Id));
            Assert.Equal(valence, simple[track.Id].Valence);
            Assert.Equal(energy, simple[track.Id].Energy);
            Assert.Equal(valence, full[track.Id].Valence);
            Assert.Equal(energy, full[track.Id].Energy);
            Assert.Equal(valence, simpleInMemory.Valence);
            Assert.Equal(energy, simpleInMemory.Energy);
            Assert.Equal(valence, fullInMemory.Valence);
            Assert.Equal(energy, fullInMemory.Energy);
        }
    }

    [Fact]
    public void KeyNames_All24Keys()
    {
        var expected = new Dictionary<string, string>
        {
            ["1A"] = "G# minor", ["2A"] = "Eb minor", ["3A"] = "Bb minor", ["4A"] = "F minor",
            ["5A"] = "C minor", ["6A"] = "G minor", ["7A"] = "D minor", ["8A"] = "A minor",
            ["9A"] = "E minor", ["10A"] = "B minor", ["11A"] = "F# minor", ["12A"] = "C# minor",
            ["1B"] = "B major", ["2B"] = "F# major", ["3B"] = "Db major", ["4B"] = "Ab major",
            ["5B"] = "Eb major", ["6B"] = "Bb major", ["7B"] = "F major", ["8B"] = "C major",
            ["9B"] = "G major", ["10B"] = "D major", ["11B"] = "A major", ["12B"] = "E major",
        };

        Assert.Equal(24, MusicalKeyNames.ByCamelot.Count);
        foreach (var (camelot, name) in expected)
            Assert.Equal(name, MusicalKeyNames.Name(camelot));
    }
}
