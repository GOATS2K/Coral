using Coral.Services.Indexer;
using Xunit;

namespace Coral.Services.Tests;

public class AlbumJoinsTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "joins-library");

    private static string At(params string[] parts) => Path.Combine([Root, .. parts]);

    /// <summary>A track as the indexer stores it: its own album key from its tags (see AlbumIdentity.GroupKey).</summary>
    private static JoinTrack T(string path, string album, string artist, int? track, string? albumArtist = null,
        int? year = null, int? trackTotal = null, int? disc = null, bool compilation = false, bool tagged = true)
    {
        var groupKey = albumArtist != null
            ? "aa:" + albumArtist.ToLowerInvariant()
            : compilation ? "aa:various artists" : "dir:" + AlbumIdentity.AlbumDirectory(path).ToLowerInvariant();
        var key = $"{album}|{year}|{trackTotal}|{groupKey}";
        return new JoinTrack(Guid.NewGuid(), AlbumIds.GetOrAdd(key, _ => Guid.NewGuid()), path, album, year, null,
            trackTotal, groupKey, albumArtist, compilation, artist, disc, track, tagged);
    }

    // One album per key, as GetAlbumBulk makes them
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Guid> AlbumIds = new();

    private static List<AlbumJoin> Plan(params JoinTrack[] tracks) => AlbumJoins.Plan(tracks, Root);

    [Fact]
    public void OneFolder_AnAlbumArtistPerTrack_IsOneCompilation()
    {
        var folder = At("VA - Summer Hits (2004)");
        var tracks = new[]
        {
            T(Path.Combine(folder, "01.flac"), "Summer Hits", "Ana", 1, albumArtist: "Ana"),
            T(Path.Combine(folder, "02.flac"), "Summer Hits", "Bo", 2, albumArtist: "Bo"),
            T(Path.Combine(folder, "03.flac"), "Summer Hits", "Cy", 3, albumArtist: "Cy"),
        };

        var join = Assert.Single(Plan(tracks));

        Assert.Equal(tracks.Select(t => t.TrackId), join.TrackIds);
        Assert.Null(join.AlbumArtistTag);
        Assert.True(join.IsCompilation);
        Assert.StartsWith("join:dir:", join.GroupKey);
    }

    [Fact]
    public void OneFolder_YearsThatDiffer_TakeTheMostCommon()
    {
        var folder = At("Lumen", "Night Drive");
        var join = Assert.Single(Plan(
            T(Path.Combine(folder, "01.flac"), "Night Drive", "Lumen", 1, albumArtist: "Lumen", year: 2001),
            T(Path.Combine(folder, "02.flac"), "Night Drive", "Lumen", 2, albumArtist: "Lumen", year: 2001),
            T(Path.Combine(folder, "03.flac"), "Night Drive", "Lumen", 3, albumArtist: "Lumen", year: 2003)));

        Assert.Equal(2001, join.Year);
        Assert.Equal("Lumen", join.AlbumArtistTag);
        Assert.False(join.IsCompilation);
    }

    [Fact]
    public void OneFolder_TwoGreatestHitsWithTheSameNumbers_StaySplit()
    {
        var folder = At("Greatest Hits");
        Assert.Empty(Plan(
            T(Path.Combine(folder, "a1.flac"), "Greatest Hits", "Ana", 1, albumArtist: "Ana"),
            T(Path.Combine(folder, "a2.flac"), "Greatest Hits", "Ana", 2, albumArtist: "Ana"),
            T(Path.Combine(folder, "b1.flac"), "Greatest Hits", "Bo", 1, albumArtist: "Bo"),
            T(Path.Combine(folder, "b2.flac"), "Greatest Hits", "Bo", 2, albumArtist: "Bo")));
    }

    [Fact]
    public void Downloads_TwoAlbumArtistsWithOneName_StaySplit()
    {
        var folder = At("Downloads");
        Assert.Empty(Plan(
            T(Path.Combine(folder, "x.flac"), "Greatest Hits", "Ana", 1, albumArtist: "Ana"),
            T(Path.Combine(folder, "y.flac"), "Greatest Hits", "Bo", 2, albumArtist: "Bo")));
    }

    [Fact]
    public void Downloads_SeveralAlbumNames_NothingJoins()
    {
        var folder = At("Downloads");
        Assert.Empty(Plan(
            T(Path.Combine(folder, "a.flac"), "Alpha", "Ana", 1, year: 2001),
            T(Path.Combine(folder, "b.flac"), "Alpha", "Ana", 2, year: 2002),
            T(Path.Combine(folder, "c.flac"), "Beta", "Bo", 1)));
    }

    [Fact]
    public void Downloads_NoAlbumNames_NothingJoins()
    {
        // Untagged files take the folder's name as their album, and their years split them: they stay as they are
        var folder = At("Downloads");
        Assert.Empty(Plan(
            T(Path.Combine(folder, "a.flac"), "Downloads", "Ana", null, year: 2001, tagged: false),
            T(Path.Combine(folder, "b.flac"), "Downloads", "Bo", null, year: 2002, tagged: false),
            T(Path.Combine(folder, "c.flac"), "Downloads", "Cy", null, tagged: false)));
        // The same with album tags is one release (rule 1)
        Assert.Single(Plan(
            T(Path.Combine(folder, "a.flac"), "Downloads", "Ana", null, year: 2001),
            T(Path.Combine(folder, "b.flac"), "Downloads", "Bo", null, year: 2002)));
    }

    private static JoinTrack[] Itunes(string album = "Hits Mix", int?[]? numbers = null, int?[]? years = null,
        string?[]? albumArtists = null, string root = "Music")
    {
        string[] artists = ["Ana", "Bo", "Cy"];
        return artists.Select((artist, i) => T(At(root, artist, album, $"{i + 1:00} Song.mp3"), album, artist,
            numbers != null ? numbers[i] : i + 1, albumArtist: albumArtists?[i], year: years?[i])).ToArray();
    }

    [Fact]
    public void Itunes_ArtistFolders_AreOneCompilation()
    {
        var tracks = Itunes(years: [2005, null, 2005]);

        var join = Assert.Single(Plan(tracks));

        Assert.Equal(3, join.TrackIds.Count);
        Assert.Equal(2005, join.Year);
        Assert.True(join.IsCompilation);
        Assert.StartsWith("join:itunes:", join.GroupKey);
    }

    [Theory]
    [InlineData("duplicate")]
    [InlineData("missing")]
    [InlineData("years")]
    [InlineData("album artist")]
    public void Itunes_WithAContradiction_StaysSplit(string contradiction)
    {
        var tracks = contradiction switch
        {
            "duplicate" => Itunes(numbers: [1, 2, 2]),
            "missing" => Itunes(numbers: [1, null, 3]),
            "years" => Itunes(years: [2005, 2006, null]),
            _ => Itunes(albumArtists: [null, "Bo", null]),
        };

        Assert.Empty(Plan(tracks));
    }

    [Fact]
    public void Itunes_TwoRoots_StaySplit()
    {
        var tracks = new[]
        {
            T(At("Music", "Ana", "Hits Mix", "01.mp3"), "Hits Mix", "Ana", 1),
            T(At("Other", "Bo", "Hits Mix", "02.mp3"), "Hits Mix", "Bo", 2),
        };

        Assert.Empty(Plan(tracks));
    }

    [Fact]
    public void Itunes_AlbumFoldersAtTheLibraryRoot_StaySplit()
    {
        // <library>/Hits Mix and <library>/../x: the root is outside the library
        var tracks = new[]
        {
            T(At("Hits Mix", "01.mp3"), "Hits Mix", "Ana", 1),
            T(At("Hits Mix 2", "02.mp3"), "Hits Mix", "Bo", 2),
        };

        Assert.Empty(Plan(tracks));
    }

    [Fact]
    public void Itunes_TwoArtistsGreatestHits_StaySplit()
    {
        var tracks = Enumerable.Range(1, 10)
            .SelectMany(n => new[]
            {
                T(At("Music", "Ana", "Greatest Hits", $"{n:00}.mp3"), "Greatest Hits", "Ana", n),
                T(At("Music", "Bo", "Greatest Hits", $"{n:00}.mp3"), "Greatest Hits", "Bo", n),
            })
            .ToArray();

        Assert.Empty(Plan(tracks));
    }

    private static JoinTrack[] Ipod(string?[] albumArtists, int?[] years, int?[] trackTotals) =>
        new[] { "F01", "F17", "F33" }.Select((folder, i) => T(At("iPod_Control", "Music", folder, $"ABC{i}.mp3"),
            "Road Songs", "Ana", i + 1, albumArtist: albumArtists[i], year: years[i], trackTotal: trackTotals[i])).ToArray();

    [Fact]
    public void Ipod_OneAlbumArtist_OneTrackWithoutAYear_IsOneAlbum()
    {
        var tracks = Ipod(["Ana", "Ana", "Ana"], [2010, null, 2010], [12, 12, 12]);
        // Another album in the same folders stays its own
        var other = T(At("iPod_Control", "Music", "F17", "XYZ.mp3"), "Other", "Bo", 4, albumArtist: "Bo");

        var join = Assert.Single(Plan([.. tracks, other]));

        Assert.Equal(tracks.Select(t => t.TrackId).Order(), join.TrackIds.Order());
        Assert.Equal(2010, join.Year);
        Assert.Equal("Ana", join.AlbumArtistTag);
        Assert.StartsWith("join:ipod:", join.GroupKey);
    }

    [Fact]
    public void Ipod_DifferentAlbumArtists_OrTwoTrackTotals_StaySplit()
    {
        Assert.Empty(Plan(Ipod(["Ana", "Bo", "Ana"], [2010, null, 2010], [12, 12, 12])));
        Assert.Empty(Plan(Ipod(["Ana", "Ana", "Ana"], [2010, null, 2010], [12, 14, 12])));
        // No album artist tag on some of them: they may be different albums
        Assert.Empty(Plan(Ipod([null, "Ana", null], [2010, null, 2010], [12, 12, 12])));
        // None of them has one, but two years
        Assert.Empty(Plan(Ipod([null, null, null], [2010, 2011, 2010], [12, 12, 12])));
    }

    [Fact]
    public void Ipod_AlbumArtistSpelledTwoWays_IsOneAlbum()
    {
        var tracks = Ipod(["Ana", "ana", "Ana"], [2010, null, 2010], [12, 12, 12]);

        var join = Assert.Single(Plan(tracks));

        Assert.Equal(3, join.TrackIds.Count);
        Assert.Equal("Ana", join.AlbumArtistTag);
    }

    [Theory]
    [InlineData(new[] { "Eve", "Eve", "Eve Featuring Gus", "Eve" }, null, "Eve")]
    [InlineData(new[] { "Ana", "Ana feat. Bo", "Ana", "Ana" }, null, "Ana")]
    [InlineData(new[] { "Ana & Bo", "Ana & Bo", "Ana & Bo", "Ana" }, null, "Ana & Bo")]
    [InlineData(new[] { "Ana", "Ana", "Ana", "Bo" }, new[] { "Ana", "Ana", "Ana", "Various Artists" }, "Ana")]
    [InlineData(new[] { "Ana", "Ana", "Bo", "Bo" }, null, null)]
    public void Join_IsByTheArtistOfMostTracks(string[] artists, string[]? albumArtists, string? expected)
    {
        var folder = At("Ana - Night Drive");
        var tracks = artists.Select((artist, i) => T(Path.Combine(folder, $"{i + 1:00}.flac"), "Night Drive", artist, i + 1,
            albumArtist: albumArtists?[i] ?? artist, year: i == 0 ? 2001 : 2002)).ToArray();

        var join = Assert.Single(Plan(tracks));

        Assert.Equal(expected, join.AlbumArtistTag);
        Assert.Equal(expected == null, join.IsCompilation);
    }

    [Fact]
    public void Ipod_NoAlbumArtistTagOnAny_IsOneAlbum()
    {
        var tracks = Ipod([null, null, null], [2010, null, 2010], [12, 12, 12]);

        var join = Assert.Single(Plan(tracks));

        Assert.Equal(tracks.Select(t => t.TrackId).Order(), join.TrackIds.Order());
        Assert.Equal("Ana", join.AlbumArtistTag);   // one artist: the album is by Ana
        Assert.False(join.IsCompilation);
        Assert.Equal(2010, join.Year);
    }

    private static JoinTrack[] NightDrive(string folder, int? year = 2019, int? trackTotal = 9) =>
        Enumerable.Range(1, 3).Select(i => T(At(folder, $"{i:00}.flac"), "Night Drive", "Lumen", i,
            albumArtist: "Lumen", year: year, trackTotal: trackTotal)).ToArray();

    private static JoinTrack Loose(int? year = 2019, int? trackTotal = null, string? albumArtist = "Lumen",
        string folder = "Downloads") =>
        T(At(folder, "03 - Lumen.flac"), "Night Drive", "Lumen", 3, albumArtist: albumArtist, year: year, trackTotal: trackTotal);

    private static JoinTrack Other(string folder = "Downloads") => T(At(folder, "x.flac"), "Alpha", "Ana", 1, albumArtist: "Ana");

    [Theory]
    [InlineData(2019)]
    [InlineData(null)]
    public void LooseFile_WithoutTotals_JoinsItsAlbum(int? year)
    {
        var album = NightDrive("Lumen - Night Drive (2019)");
        var file = Loose(year);

        var join = Assert.Single(Plan([.. album, file, Other()]));

        Assert.Equal(album.Append(file).Select(t => t.TrackId).Order(), join.TrackIds.Order());
        Assert.StartsWith("join:loose:", join.GroupKey);
        Assert.Equal(2019, join.Year);
        Assert.Equal(9, join.TrackTotal);
        Assert.Equal("Lumen", join.AlbumArtistTag);
    }

    [Fact]
    public void LooseFile_OfAnotherReleaseOrArtist_StaysApart()
    {
        var album = NightDrive("Lumen - Night Drive (2019)");

        Assert.Empty(Plan([.. album, Loose(year: 2020), Other()]));
        Assert.Empty(Plan([.. album, Loose(trackTotal: 4), Other()]));
        Assert.Empty(Plan([.. album, Loose(albumArtist: "Bo"), Other()]));
        Assert.Empty(Plan([.. album, Loose(albumArtist: null), Other()]));
    }

    [Fact]
    public void LooseFile_ThatFitsTwoEditions_StaysApart()
    {
        Assert.Empty(Plan([.. NightDrive("Night Drive"), .. NightDrive("Night Drive (Deluxe)", trackTotal: 14), Loose(), Other()]));
    }

    [Fact]
    public void ACopyOfTheAlbumInItsOwnFolder_StaysApart()
    {
        var album = NightDrive("Lumen - Night Drive (2019)");

        Assert.Empty(Plan([.. album, .. NightDrive("Old player", trackTotal: null)]));
        // Also with another album's file in the folder, when the folder is named after the album
        Assert.Empty(Plan([.. album, .. NightDrive("Night Drive MP3", trackTotal: null), Other("Night Drive MP3")]));
    }

    [Fact]
    public void Plan_DoesNotDependOnTheOrder()
    {
        var tracks = Itunes(years: [2005, null, 2005])
            .Concat(Ipod(["Ana", "Ana", "Ana"], [2010, null, 2010], [12, 12, 12]))
            .Append(T(At("VA - Summer Hits", "01.flac"), "Summer Hits", "Ana", 1, albumArtist: "Ana"))
            .Append(T(At("VA - Summer Hits", "02.flac"), "Summer Hits", "Bo", 2, albumArtist: "Bo"))
            .ToList();
        var expected = Describe(Plan([.. tracks]));

        var random = new Random(7);
        for (var i = 0; i < 5; i++)
            Assert.Equal(expected, Describe(Plan([.. tracks.OrderBy(_ => random.Next())])));

        static List<string> Describe(List<AlbumJoin> joins) => joins
            .Select(j => $"{j.Name}|{j.GroupKey}|{j.Year}|{j.AlbumArtistTag}|{string.Join(",", j.TrackIds.Order())}")
            .Order().ToList();
    }

    [Fact]
    public void JoinThatNoLongerHolds_IsNotPlanned()
    {
        var tracks = Itunes();
        Assert.Single(Plan(tracks));

        var duplicate = T(At("Music", "Dee", "Hits Mix", "02 Song.mp3"), "Hits Mix", "Dee", 2);

        Assert.Empty(Plan([.. tracks, duplicate]));
    }
}
