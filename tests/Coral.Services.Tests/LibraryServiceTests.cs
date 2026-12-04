using Coral.Services.ChannelWrappers;
using Coral.Services.Helpers;
using Coral.TestProviders;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

namespace Coral.Services.Tests
{
    public class LibraryServiceTests(DatabaseFixture fixture) : TransactionTestBase(fixture)
    {
        private ILibraryService LibraryService => new LibraryService(
            TestDatabase.Context,
            TestDatabase.Mapper,
            new ScanChannel(),
            Substitute.For<ILogger<LibraryService>>(),
            Substitute.For<IEmbeddingService>(),
            Substitute.For<IArtworkMappingHelper>(),
            Substitute.For<IFavoritedMappingHelper>());

        [Fact]
        public async Task GetTrack_Believe_ReturnsBelieveDto()
        {
            // arrange
            var trackToFind = TestDatabase.Believe;
            // act
            var track = await LibraryService.GetTrack(trackToFind.Id);
            // assert
            Assert.NotNull(track);
            Assert.Equal(trackToFind.Title, track.Title);
        }

        [Fact]
        public async Task GetTracks_WithNoArguments_ReturnsTracks()
        {
            // arrange
            // act
            var tracks = await LibraryService.GetTracks().ToListAsync();
            // assert
            Assert.NotEmpty(tracks);
        }
        [Fact]
        public async Task GetAlbums_WithNoArguments_ReturnsAlbums()
        {
            // arrange
            // act
            var albums = await LibraryService.GetAlbums().ToListAsync();
            // assert
            Assert.NotEmpty(albums);
        }
        [Fact]
        public async Task GetArtworkForTrack_TrackWithNoArtwork_ReturnsNull()
        {
            // arrange
            var trackWithoutArtwork = TestDatabase.Believe;

            // act
            var artwork = await LibraryService.GetArtworkForTrack(trackWithoutArtwork.Id);

            // assert
            Assert.Null(artwork);
        }
        [Fact]
        public async Task GetArtworkForAlbum_AlbumWithArtwork_ReturnsArtworkPath()
        {
            // arrange
            var albumWithArtwork = TestDatabase.ALittleWhileLonger;
            // act
            var artwork = await LibraryService.GetArtworkForAlbum(albumWithArtwork.Id);
            // assert
            Assert.NotNull(artwork);
        }
    

        private async Task<Coral.Database.Models.Track> AddRelease(string albumName, string title, Coral.Database.Models.Artist artist)
        {
            var source = TestDatabase.Believe;
            var track = new Coral.Database.Models.Track
            {
                Title = title,
                Album = new Coral.Database.Models.Album { Name = albumName, CreatedAt = DateTime.UtcNow },
                Artists = new List<Coral.Database.Models.ArtistWithRole>
                {
                    new() { Artist = artist, Role = Coral.Database.Models.ArtistRole.Main }
                },
                DurationInSeconds = 200,
                CreatedAt = DateTime.UtcNow,
                AudioFile = new Coral.Database.Models.AudioFile
                {
                    FilePath = "",
                    AudioMetadata = source.AudioFile.AudioMetadata,
                    Library = source.AudioFile.Library,
                },
            };
            TestDatabase.Context.Tracks.Add(track);
            await TestDatabase.Context.SaveChangesAsync();
            return track;
        }

        [Fact]
        public async Task GetRecommendationsForTrack_LeavesOutTheSeedsReleaseAndRepeatsOfTheSameSong()
        {
            // arrange: the seed is Believe (Tatora), on the single "Believe / Blank Pages"
            var seed = TestDatabase.Believe;
            var believeOnAlbum = await AddRelease("Tatora LP", "believe", TestDatabase.Tatora);
            var souljahOnCompilation = await AddRelease("Compilation", "LIL SOULJAH (feat. Slay)", TestDatabase.Lenzman);
            var differentArtistSameTitle = await AddRelease("Covers", "Believe", TestDatabase.Satl);

            var embeddings = Substitute.For<IEmbeddingService>();
            embeddings.GetSimilarTracksAsync(seed.Id, Arg.Any<int>(), Arg.Any<double>()).Returns(new List<(Guid, double)>
            {
                (seed.Id, 0.0),
                (TestDatabase.BlankPages.Id, 0.01),       // same release as the seed
                (believeOnAlbum.Id, 0.02),                // the seed's song on another release
                (TestDatabase.LilSouljah.Id, 0.03),
                (souljahOnCompilation.Id, 0.04),          // the same song again
                (differentArtistSameTitle.Id, 0.05),      // a different song with the same title
                (TestDatabase.Zusterliefde.Id, 0.06),
            });
            var service = new LibraryService(
                TestDatabase.Context,
                TestDatabase.Mapper,
                new ScanChannel(),
                Substitute.For<ILogger<LibraryService>>(),
                embeddings,
                Substitute.For<IArtworkMappingHelper>(),
                Substitute.For<IFavoritedMappingHelper>());

            // act
            var recommendations = await service.GetRecommendationsForTrack(seed.Id);

            // assert
            Assert.Equal(
                new[] { TestDatabase.LilSouljah.Id, differentArtistSameTitle.Id, TestDatabase.Zusterliefde.Id },
                recommendations.Select(t => t.Id));
        }
}
}
