using Coral.Database.Models;
using Coral.Services.DataMigrations;
using Coral.Services.Helpers;
using Coral.Services.Indexer;
using Coral.Services.Tagging;
using Coral.TestProviders;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace Coral.Services.Tests.Tagging;

/// <summary>
/// The migration that credits "A feat. B" as a guest in libraries scanned before: tracks and albums keep their ids,
/// album credits follow, a favourite artist stays, and a second run changes nothing.
/// </summary>
[Collection(nameof(DatabaseCollection))]
public class ReadFeaturedArtistsTests(DatabaseFixture fixture) : TransactionTestBase(fixture), IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"coral-feat-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private async Task<MusicLibrary> ScanAlbumWithFeatInTheArtistTag()
    {
        var album = Path.Combine(_root, "Neptune - Discovery");
        Directory.CreateDirectory(album);
        foreach (var file in Directory.GetFiles(TestDataRepository.GetTestFolder("Neptune - Discovery - 2022 - FLAC")))
            File.Copy(file, Path.Combine(album, Path.GetFileName(file)));
        var first = Directory.GetFiles(album, "01*.flac").Single();
        var writer = new TagWriter(Path.Combine(_root, ".journal"), new FfmpegAudioHash(), NullLogger<TagWriter>.Instance);
        await writer.WriteAsync(first, new TagChanges(new Dictionary<string, string?> { ["artist"] = "Neptune feat. Moonlet" }), null, CancellationToken.None);

        var library = new MusicLibrary
        {
            Id = Guid.NewGuid(), LibraryPath = _root, AudioFiles = [], CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow, LastScan = DateTime.MinValue,
        };
        TestDatabase.Context.MusicLibraries.Add(library);
        await TestDatabase.Context.SaveChangesAsync();
        var indexer = new IndexerService(TestDatabase.Context,
            new SearchService(TestDatabase.Context, Substitute.For<IFavoritedMappingHelper>()),
            NullLogger<IndexerService>.Instance, new ArtworkService(TestDatabase.Context, NullLogger<ArtworkService>.Instance),
            Substitute.For<IEmbeddingService>());
        var scanner = new DirectoryScanner(TestDatabase.Context, NullLogger<DirectoryScanner>.Instance);
        await foreach (var _ in indexer.IndexDirectoryGroups(scanner.ScanLibrary(library, false), library, CancellationToken.None))
        {
        }
        await indexer.FinalizeIndexing(library, CancellationToken.None);
        TestDatabase.Context.ChangeTracker.Clear();
        return library;
    }

    /// <summary>The track as scans before task 463 credited it: Moonlet a main artist.</summary>
    private async Task<Track> CreditTheOldWay()
    {
        var context = TestDatabase.Context;
        var track = await context.Tracks.Include(t => t.ArtistLinks).ThenInclude(l => l.ArtistWithRole).ThenInclude(r => r.Artist)
            .FirstAsync(t => t.ArtistTag == "Neptune feat. Moonlet");
        var moonlet = track.ArtistLinks.Single(l => l.ArtistWithRole.Artist.Name == "Moonlet");
        var main = await context.ArtistsWithRoles.FirstOrDefaultAsync(r => r.ArtistId == moonlet.ArtistWithRole.ArtistId && r.Role == ArtistRole.Main);
        if (main == null)
        {
            main = new ArtistWithRole { Id = Guid.NewGuid(), ArtistId = moonlet.ArtistWithRole.ArtistId, Role = ArtistRole.Main };
            context.ArtistsWithRoles.Add(main);
        }
        var order = moonlet.AppearanceOrder;
        context.Set<TrackArtist>().Remove(moonlet);
        await context.SaveChangesAsync();
        context.Set<TrackArtist>().Add(new TrackArtist { TracksId = track.Id, ArtistsId = main.Id, AppearanceOrder = order });
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();
        return track;
    }

    private async Task Migrate()
    {
        var services = new ServiceCollection()
            .AddSingleton(TestDatabase.Context)
            .AddSingleton<ILogger<ReadFeaturedArtists>>(NullLogger<ReadFeaturedArtists>.Instance)
            .BuildServiceProvider();
        await new ReadFeaturedArtists().Run(services, CancellationToken.None);
        TestDatabase.Context.ChangeTracker.Clear();
    }

    private async Task<List<(string Name, ArtistRole Role)>> Credits(Guid trackId) =>
        (await TestDatabase.Context.Set<TrackArtist>().Where(l => l.TracksId == trackId).OrderBy(l => l.AppearanceOrder)
            .Select(l => new { l.ArtistWithRole.Artist.Name, l.ArtistWithRole.Role }).ToListAsync())
        .Select(c => (c.Name, c.Role)).ToList();

    [SkippableFact]
    public async Task Run_CreditsTheGuest_KeepsIds_AndChangesNothingTheSecondTime()
    {
        Ffmpeg.SkipUnlessInstalled();
        await ScanAlbumWithFeatInTheArtistTag();
        var track = await CreditTheOldWay();
        Assert.Contains(("Moonlet", ArtistRole.Main), await Credits(track.Id));
        var albumCount = await TestDatabase.Context.Albums.CountAsync();

        await Migrate();

        Assert.Equal([("Neptune", ArtistRole.Main), ("Moonlet", ArtistRole.Guest)], await Credits(track.Id));
        Assert.True(await TestDatabase.Context.Tracks.AnyAsync(t => t.Id == track.Id && t.AlbumId == track.AlbumId));
        Assert.Equal(albumCount, await TestDatabase.Context.Albums.CountAsync());
        // The album's credits follow: Moonlet is no main artist of it
        Assert.False(await TestDatabase.Context.Albums.Where(a => a.Id == track.AlbumId)
            .AnyAsync(a => a.Artists.Any(r => r.Artist.Name == "Moonlet" && r.Role == ArtistRole.Main)));

        var links = await TestDatabase.Context.Set<TrackArtist>().CountAsync();
        await Migrate();
        Assert.Equal(links, await TestDatabase.Context.Set<TrackArtist>().CountAsync());
        Assert.Equal([("Neptune", ArtistRole.Main), ("Moonlet", ArtistRole.Guest)], await Credits(track.Id));
    }

    [SkippableFact]
    public async Task Run_NeverRemovesAFavouriteArtist()
    {
        Ffmpeg.SkipUnlessInstalled();
        await ScanAlbumWithFeatInTheArtistTag();
        await CreditTheOldWay();
        // An artist credited on no track any more, but someone's favourite
        var context = TestDatabase.Context;
        var lonely = new Artist { Id = Guid.NewGuid(), Name = "Lonely Moon", SearchText = "lonely moon" };
        var user = new User { Id = Guid.NewGuid(), Username = $"u-{Guid.NewGuid():N}", PasswordHash = "" };
        context.Artists.Add(lonely);
        context.Users.Add(user);
        context.FavoriteArtists.Add(new FavoriteArtist { Id = Guid.NewGuid(), ArtistId = lonely.Id, UserId = user.Id });
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        await Migrate();

        Assert.True(await context.Artists.AnyAsync(a => a.Id == lonely.Id));
        Assert.True(await context.FavoriteArtists.IgnoreQueryFilters().AnyAsync(f => f.ArtistId == lonely.Id));
    }
}
