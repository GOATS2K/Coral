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

        private LibraryService WithEmbeddings(IEmbeddingService embeddings) => new(
            TestDatabase.Context,
            new ScanChannel(),
            Substitute.For<ILogger<LibraryService>>(),
            embeddings,
            Substitute.For<IArtworkMappingHelper>(),
            Substitute.For<IFavoritedMappingHelper>());

        private static IEmbeddingService Neighbours(Guid seedId, IEnumerable<Guid> ids)
        {
            var embeddings = Substitute.For<IEmbeddingService>();
            embeddings.GetSimilarTracksAsync(seedId, Arg.Any<int>(), Arg.Any<double>())
                .Returns(ids.Select((id, i) => (id, 0.001 * (i + 1))).ToList());
            return embeddings;
        }

        [Fact]
        public async Task GetRecommendationsForTrack_FartherTracksOnlyWhenCloseInBpmMoodAndKey()
        {
            // arrange: the seed has a key and BPM; three tracks between 0.2 and 0.3
            var seed = TestDatabase.Believe;
            seed.MusicalKey = "8A";
            seed.Bpm = 174;
            var close = await AddRelease("Close", "Close", TestDatabase.Satl);
            var inRange = await AddRelease("In range", "In range", TestDatabase.Tatora);
            inRange.MusicalKey = "9A";
            inRange.Bpm = 172;
            var otherTempo = await AddRelease("Other tempo", "Other tempo", TestDatabase.Lenzman);
            otherTempo.MusicalKey = "8A";
            otherTempo.Bpm = 128;
            var unknown = await AddRelease("Unknown", "Unknown", TestDatabase.Satl);
            await TestDatabase.Context.SaveChangesAsync();

            var embeddings = Substitute.For<IEmbeddingService>();
            embeddings.GetSimilarTracksAsync(seed.Id, Arg.Any<int>(), RecommendationRanker.MaxDistance)
                .Returns(new List<(Guid, double)>
                {
                    (close.Id, 0.15), (inRange.Id, 0.22), (otherTempo.Id, 0.23), (unknown.Id, 0.24),
                });

            // act
            var recommendations = await WithEmbeddings(embeddings).GetRecommendationsForTrack(seed.Id);

            // assert
            Assert.Equal(new[] { close.Id, inRange.Id }, recommendations.Select(t => t.Id));
        }

        [Fact]
        public async Task GetRadioForTrack_SeedFirstThenAtMost50WithoutRepeats()
        {
            // arrange: 61 neighbours, each on its own release
            var seed = TestDatabase.Believe;
            var neighbours = new List<Guid>();
            for (var i = 0; i < 61; i++)
                neighbours.Add((await AddRelease($"Release {i}", $"Song {i}", TestDatabase.Satl)).Id);
            var service = WithEmbeddings(Neighbours(seed.Id, neighbours));

            // act
            var radio = await service.GetRadioForTrack(seed.Id);

            // assert
            Assert.Equal(51, radio.Count);
            Assert.Equal(seed.Id, radio[0].Id);
            Assert.Equal(neighbours.Take(50), radio.Skip(1).Select(t => t.Id));
            Assert.Equal(radio.Count, radio.Select(t => t.Id).Distinct().Count());
        }

        [Fact]
        public async Task GetRadioForTrack_NeverPlaysTheSameAlbumTwiceInARow()
        {
            // arrange: the three most similar tracks share one album
            var seed = TestDatabase.Believe;
            var first = await AddRelease("Shared", "One", TestDatabase.Satl);
            var second = await AddTrackTo(first.Album, "Two");
            var third = await AddTrackTo(first.Album, "Three");
            var other = await AddRelease("Other", "Four", TestDatabase.Satl);
            var last = await AddRelease("Last", "Five", TestDatabase.Satl);
            var service = WithEmbeddings(Neighbours(seed.Id, new[] { first.Id, second.Id, third.Id, other.Id, last.Id }));

            // act
            var radio = await service.GetRadioForTrack(seed.Id);

            // assert: spread out (the ranking already moves the shared album's other tracks back), and the one that
            // can't be placed is left out
            Assert.Equal(new[] { seed.Id, first.Id, other.Id, last.Id, second.Id }, radio.Select(t => t.Id));
            Assert.All(radio.Zip(radio.Skip(1)), pair => Assert.NotEqual(pair.First.Album.Id, pair.Second.Album.Id));
        }

        [Fact]
        public async Task GetRadioForTrack_LeavesOutWhatCantBePlaced()
        {
            var seed = TestDatabase.Believe;
            var first = await AddRelease("Shared", "One", TestDatabase.Satl);
            var second = await AddTrackTo(first.Album, "Two");
            var service = WithEmbeddings(Neighbours(seed.Id, new[] { first.Id, second.Id }));

            var radio = await service.GetRadioForTrack(seed.Id);

            Assert.Equal(new[] { seed.Id, first.Id }, radio.Select(t => t.Id));
        }

        [Fact]
        public async Task GetRadioForTrack_EmptyWhenNothingIsSimilar()
        {
            var service = WithEmbeddings(Neighbours(TestDatabase.Believe.Id, Array.Empty<Guid>()));

            Assert.Empty(await service.GetRadioForTrack(TestDatabase.Believe.Id));
        }

        [Fact]
        public async Task GetRadioForTrack_EmptyWhenTheTrackDoesNotExist()
        {
            var missing = Guid.NewGuid();
            var service = WithEmbeddings(Neighbours(missing, new[] { TestDatabase.LilSouljah.Id }));

            Assert.Empty(await service.GetRadioForTrack(missing));
        }

        private async Task<Coral.Database.Models.Track> AddTrackTo(Coral.Database.Models.Album album, string title)
        {
            var source = TestDatabase.Believe;
            var track = new Coral.Database.Models.Track
            {
                Title = title,
                Album = album,
                Artists = new List<Coral.Database.Models.ArtistWithRole>
                {
                    new() { Artist = TestDatabase.Satl, Role = Coral.Database.Models.ArtistRole.Main }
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
}
}
