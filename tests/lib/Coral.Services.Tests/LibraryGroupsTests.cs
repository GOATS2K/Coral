using Coral.Database.Models;
using Coral.Dto.Models;
using Coral.Services.ChannelWrappers;
using Coral.Services.Helpers;
using Coral.TestProviders;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>
/// The user (task 510): album answers carry the label, catalogue number and genres, by their merged names, and a
/// label, genre, year or the compilations play in one call.
/// </summary>
public class LibraryGroupsTests(DatabaseFixture fixture) : TransactionTestBase(fixture)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private LibraryService Library() => new(TestDatabase.Context, new ScanChannel(),
        Substitute.For<ILogger<LibraryService>>(), Substitute.For<IEmbeddingService>(),
        new AlbumMappingHelper(TestDatabase.Context), new FavoritedMappingHelper(TestDatabase.Context));

    private TrackGroupService Groups() => new(TestDatabase.Context, Library(), clock: new FixedClock());

    private async Task OnlyTheseTracks()
    {
        await TestDatabase.Context.Tracks.ExecuteDeleteAsync();
        TestDatabase.Context.ChangeTracker.Clear();
    }

    private int _age;

    private RecordLabel Label(string name)
    {
        var label = new RecordLabel { Name = name, CreatedAt = Now.UtcDateTime.AddMinutes(_age++) };
        TestDatabase.Context.RecordLabels.Add(label);
        return label;
    }

    private Genre Genre(string name)
    {
        var genre = new Genre { Name = name, CreatedAt = Now.UtcDateTime.AddMinutes(_age++) };
        TestDatabase.Context.Genres.Add(genre);
        return genre;
    }

    private Album Album(string name, int? year = 2020, string? date = null, RecordLabel? label = null, string? catalog = null,
        AlbumType type = AlbumType.Album)
    {
        var album = new Album
        {
            Name = name, ReleaseYear = year, ReleaseDate = date ?? year?.ToString("D4"), Label = label, CatalogNumber = catalog,
            Type = type, Artists = [], SearchText = name.ToLowerInvariant(),
        };
        TestDatabase.Context.Albums.Add(album);
        return album;
    }

    private Track Track(Album album, int index, int seconds = 200, params Genre[] genres)
    {
        var track = new Track
        {
            Title = $"{album.Name} {index}", SortIndex = index, TrackNumber = index + 1, DurationInSeconds = seconds,
            Album = album, Artists = [], Genre = genres.FirstOrDefault(),
            GenreLinks = genres.Select((g, i) => new TrackGenre { Genre = g, AppearanceOrder = i }).ToList(),
            OwnLabelId = album.Label?.Id, SearchText = $"{album.Name} {index}".ToLowerInvariant(),
            AudioFile = new AudioFile
            {
                FilePath = "",
                AudioMetadata = new AudioMetadata { Codec = "FLAC", Channels = 2, Bitrate = 1411, SampleRate = 44100 },
                Library = new MusicLibrary { LibraryPath = "" },
            },
        };
        TestDatabase.Context.Tracks.Add(track);
        return track;
    }

    private async Task Save()
    {
        await TestDatabase.Context.SaveChangesAsync();
        TestDatabase.Context.ChangeTracker.Clear();
    }

    private async Task<List<string>> Play(TrackGroup group, ReleaseOrder order = ReleaseOrder.Newest, int limit = 500)
    {
        var answer = await Groups().GetTracks(group, order, shuffle: false, limit);
        Assert.Equal(TrackGroupOutcome.Done, answer.Outcome);
        return answer.Tracks.Select(t => t.Title).ToList();
    }

    // ---- album answers ----

    [Fact]
    public async Task Album_HasItsLabelNumberAndGenres_MostUsedFirst()
    {
        var hiphop = Genre("Hip Hop");
        var hyphen = Genre("Hip-Hop");
        var soul = Genre("Soul");
        var jazz = Genre("Jazz");
        var label = Label("Soul:r");
        Label("Soul:R");
        var album = Album("Fabric", label: label, catalog: "SOULR001");
        Track(album, 0, genres: [soul, hiphop]);
        Track(album, 1, genres: [hyphen]);
        Track(album, 2, genres: [hiphop, hyphen]);
        Track(album, 3, genres: [jazz]);
        Track(album, 4, genres: [soul]);
        Track(album, 5, genres: [hiphop]);
        await Save();

        var answer = (await Library().GetAlbum(album.Id))!;

        Assert.Equal(new LabelDto { Id = label.Id, Name = "Soul:r" }, answer.Label);
        Assert.Equal("SOULR001", answer.CatalogNumber);
        // Hip Hop: 4 tracks (two spellings, one track with both counts once), Soul 2, Jazz 1
        Assert.Equal(["Hip Hop", "Soul", "Jazz"], answer.Genres.Select(g => g.Name));
        Assert.Equal(hiphop.Id, answer.Genres[0].Id);
        // The tracks keep the genre as tagged
        Assert.Equal(["Hip-Hop"], answer.Tracks.Single(t => t.SortIndex == 1).Genres.Select(g => g.Name));
    }

    [Fact]
    public async Task Album_EmptyNumberAndNoLabel_AreNull()
    {
        var album = Album("Loose", catalog: "");
        Track(album, 0);
        await Save();

        var answer = (await Library().GetAlbum(album.Id))!;

        Assert.Null(answer.Label);
        Assert.Null(answer.CatalogNumber);
        Assert.Empty(answer.Genres);
    }

    [Fact]
    public async Task AllAlbumsAndSearch_HaveThem()
    {
        var dnb = Genre("Drum & Bass");
        var label = Label("Critical Music");
        var album = Album("Kasra Selects", label: label, catalog: "CRIT177");
        Track(album, 0, genres: [dnb]);
        await Save();

        var all = new List<SimpleAlbumDto>();
        await foreach (var a in Library().GetAlbums()) all.Add(a);
        var listed = all.Single(a => a.Id == album.Id);
        Assert.Equal("Critical Music", listed.Label?.Name);
        Assert.Equal("CRIT177", listed.CatalogNumber);
        Assert.Equal(["Drum & Bass"], listed.Genres.Select(g => g.Name));
        // The test database's own albums have no label
        Assert.All(all.Where(a => a.Id != album.Id), a => Assert.Null(a.Label));

        var page = await Library().GetRecentlyAddedAlbums();
        Assert.Equal("CRIT177", page.Single(a => a.Id == album.Id).CatalogNumber);

        var search = new SearchService(TestDatabase.Context, Substitute.For<IFavoritedMappingHelper>());
        var found = await search.Search("Kasra Selects");
        Assert.Equal("CRIT177", found.Data.Albums.Single(a => a.Id == album.Id).CatalogNumber);
        Assert.Equal("Critical Music", found.Data.Tracks.Single().Album.Label?.Name);
    }

    [Fact]
    public async Task KeptNames_AreReadAgain_ForALabelOrGenreMadeAfterThem()
    {
        var cache = new MergedNamesCache();
        var first = Album("First", label: Label("Hyperdub"));
        Track(first, 0, genres: [Genre("Dubstep")]);
        await Save();
        var helper = new AlbumMappingHelper(TestDatabase.Context, cache);
        await helper.MapAlbums(new SimpleAlbumDto { Id = first.Id });

        // A data migration reads the files' labels after the server started
        var later = Album("Later", label: Label("Tectonic"));
        Track(later, 0, genres: [Genre("Grime")]);
        await Save();
        var answer = new SimpleAlbumDto { Id = later.Id };
        await helper.MapAlbums(answer);
        Assert.Equal("Tectonic", answer.Label?.Name);
        Assert.Equal(["Grime"], answer.Genres.Select(g => g.Name));

        var played = await new TrackGroupService(TestDatabase.Context, Library(), cache, new FixedClock())
            .GetTracks(new TrackGroup(LabelId: later.Label!.Id), ReleaseOrder.Newest, false, 500);
        Assert.Equal(["Later 0"], played.Tracks.Select(t => t.Title));
    }

    // ---- play a group ----

    [Fact]
    public async Task Label_PlaysNewestOrOldestFirst_EachAlbumInOrder_NoYearLast()
    {
        await OnlyTheseTracks();
        var label = Label("Exit Records");
        var shouting = Label("EXIT RECORDS");
        var old = Album("Old", 2001, label: label);
        var dated = Album("Dated", 2020, "2020-05-14", label: shouting);
        var month = Album("Month", 2020, "2020-05", label: label);
        var newest = Album("Newest", 2024, label: label);
        var later = Album("Later", 2935, label: label);
        var none = Album("None", null, label: label);
        foreach (var a in new[] { old, dated, month, newest, later, none })
        {
            Track(a, 1);
            Track(a, 0);
        }
        Track(Album("Other label", 2022, label: Label("Hospital Records Limited")), 0);
        await Save();

        // By the id of the other spelling too
        Assert.Equal(["Newest 0", "Newest 1", "Dated 0", "Dated 1", "Month 0", "Month 1", "Old 0", "Old 1",
            "Later 0", "Later 1", "None 0", "None 1"], await Play(new TrackGroup(LabelId: shouting.Id)));
        Assert.Equal(["Old 0", "Old 1", "Dated 0", "Dated 1", "Month 0", "Month 1", "Newest 0", "Newest 1",
            "Later 0", "Later 1", "None 0", "None 1"], await Play(new TrackGroup(LabelId: label.Id), ReleaseOrder.Oldest));
        Assert.Equal(["Newest 0", "Newest 1", "Dated 0"], await Play(new TrackGroup(LabelId: label.Id), limit: 3));
    }

    [Fact]
    public async Task TwoAlbumsOfOneDay_StayApart()
    {
        await OnlyTheseTracks();
        var label = Label("Hyperdub");
        var b = Album("B", 2013, "2013-10-01", label: label);
        var a = Album("A", 2013, "2013-10-01", label: label);
        Track(b, 0);
        Track(a, 1);
        Track(b, 1);
        Track(a, 0);
        await Save();

        Assert.Equal(["A 0", "A 1", "B 0", "B 1"], await Play(new TrackGroup(LabelId: label.Id)));
    }

    [Fact]
    public async Task Genre_PlaysOnlyTheTracksWithIt_InAnySpelling()
    {
        await OnlyTheseTracks();
        var hiphop = Genre("Hip Hop");
        var hyphen = Genre("hip-hop");
        var rap = Genre("Rap");
        var compilation = Album("Compilation", 2019, type: AlbumType.Compilation);
        Track(compilation, 0, genres: [rap]);
        Track(compilation, 1, genres: [hyphen]);
        var album = Album("Album", 2015);
        Track(album, 0, genres: [hiphop, rap]);
        await Save();

        Assert.Equal(["Compilation 1", "Album 0"], await Play(new TrackGroup(GenreId: hyphen.Id)));
    }

    [Fact]
    public async Task Year_GoesByTheDate_AndALaterYearHasNoTracks()
    {
        await OnlyTheseTracks();
        // A date that can't exist leaves ReleaseYear empty: the date has the year
        var fromDate = Album("From date", null, "2019");
        var byYear = Album("By year", 2019);
        var later = Album("Later", 2935);
        var nextYear = Album("Next year", 2027);
        Track(fromDate, 0);
        Track(byYear, 0);
        Track(later, 0);
        Track(nextYear, 0);
        Track(Album("Other", 2018), 0);
        await Save();

        Assert.Equal(["By year 0", "From date 0"], await Play(new TrackGroup(Year: 2019)));
        Assert.Empty(await Play(new TrackGroup(Year: 2935)));
        Assert.Equal(["Next year 0"], await Play(new TrackGroup(Year: 2027)));
    }

    [Fact]
    public async Task Compilations_AreAlbumsOfThatType()
    {
        await OnlyTheseTracks();
        Track(Album("Various", 2019, type: AlbumType.Compilation), 0);
        // Many main artists, but its type is Album
        Track(Album("Collab", 2020), 0);
        await Save();

        Assert.Equal(["Various 0"], await Play(new TrackGroup(Compilations: true)));
    }

    [Fact]
    public async Task Shuffle_LeavesOutLongAndHiddenTracks_UnlessThatLeavesNone()
    {
        await OnlyTheseTracks();
        TestDatabase.SignIn();
        var label = Label("Mixes");
        var album = Album("Album", 2020, label: label);
        var hidden = Track(album, 0);
        Track(album, 1, seconds: LibraryService.ShuffleMaxSeconds + 1);
        for (var i = 2; i < 12; i++) Track(album, i);
        var mixLabel = Label("Only mixes");
        Track(Album("Mix", 2020, label: mixLabel), 0, seconds: 3600);
        await Save();
        TestDatabase.Context.ExcludedTracks.Add(new ExcludedTrack { TrackId = hidden.Id, UserId = TestDatabase.Context.CurrentUserId!.Value });
        await Save();

        var shuffled = await Groups().GetTracks(new TrackGroup(LabelId: label.Id), ReleaseOrder.Newest, shuffle: true, 500);
        Assert.Equal(Enumerable.Range(2, 10).Select(i => $"Album {i}").Order(), shuffled.Tracks.Select(t => t.Title).Order());

        var limited = await Groups().GetTracks(new TrackGroup(LabelId: label.Id), ReleaseOrder.Newest, shuffle: true, 4);
        Assert.Equal(4, limited.Tracks.Count);

        var mixes = await Groups().GetTracks(new TrackGroup(LabelId: mixLabel.Id), ReleaseOrder.Newest, shuffle: true, 500);
        Assert.Equal(["Mix 0"], mixes.Tracks.Select(t => t.Title));
    }

    [Fact]
    public async Task UnknownLabelOrGenre_IsNotFound()
    {
        Assert.Equal(TrackGroupOutcome.LabelNotFound,
            (await Groups().GetTracks(new TrackGroup(LabelId: Guid.NewGuid()), ReleaseOrder.Newest, false, 500)).Outcome);
        Assert.Equal(TrackGroupOutcome.GenreNotFound,
            (await Groups().GetTracks(new TrackGroup(GenreId: Guid.NewGuid()), ReleaseOrder.Newest, false, 500)).Outcome);
    }

    [Theory]
    [InlineData(false, false, false, false, false)]
    [InlineData(true, false, false, false, true)]
    [InlineData(true, true, false, false, false)]
    [InlineData(false, false, true, true, false)]
    [InlineData(false, false, false, true, true)]
    public void AGroupIsExactlyOne(bool label, bool genre, bool year, bool compilations, bool one) =>
        Assert.Equal(one, new TrackGroup(label ? Guid.NewGuid() : null, genre ? Guid.NewGuid() : null, year ? 2020 : null, compilations).IsOne);

    [Fact]
    public void ReleaseYear_AfterNextYear_IsNone()
    {
        Assert.Equal(2027, ReleaseYears.Of(2027, null, Now));
        Assert.Null(ReleaseYears.Of(2028, null, Now));
        Assert.Null(ReleaseYears.Of(0, null, Now));
        Assert.Equal(1931, ReleaseYears.Of(null, "1931-03", Now));
        Assert.Null(ReleaseYears.Of(2019, "2935", Now));
    }
}
