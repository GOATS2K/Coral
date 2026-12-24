using Coral.Services.Tests.Helpers;
﻿using Coral.Services.ChannelWrappers;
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
            embeddings.SimilarTo(seed.Id, new List<(Guid, double)>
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
            embeddings.SimilarTo(seedId, ids.Select((id, i) => (id, 0.001 * (i + 1))));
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
            embeddings.SimilarTo(seed.Id, new List<(Guid, double)>
            {
                (close.Id, 0.15), (inRange.Id, 0.22), (otherTempo.Id, 0.23), (unknown.Id, 0.24),
            });

            // act
            var recommendations = await WithEmbeddings(embeddings).GetRecommendationsForTrack(seed.Id);

            // assert
            Assert.Equal(new[] { close.Id, inRange.Id }, recommendations.Select(t => t.Id));
        }

        [Fact]
        public async Task GetRecommendationsForTrack_RanksAPoolLargerThanTheList()
        {
            // arrange: 120 close neighbours in the seed's key, then one in another key past the first 100
            var seed = TestDatabase.Believe;
            seed.MusicalKey = "8A";
            var neighbours = new List<Guid>();
            for (var i = 0; i < 120; i++)
            {
                var track = await AddRelease($"Release {i}", $"Song {i}", TestDatabase.Satl);
                track.MusicalKey = "8A";
                neighbours.Add(track.Id);
            }
            var otherKey = await AddRelease("Other key", "Other key", TestDatabase.Tatora);
            otherKey.MusicalKey = "3A";
            neighbours.Add(otherKey.Id);
            await TestDatabase.Context.SaveChangesAsync();
            var embeddings = Neighbours(seed.Id, neighbours);

            // act
            var recommendations = await WithEmbeddings(embeddings).GetRecommendationsForTrack(seed.Id);

            // assert: the pool is searched, the list keeps its size, and the other key moves up
            await embeddings.Received().GetSimilarTracksForTracksAsync(
                Arg.Any<IReadOnlyCollection<Guid>>(), RecommendationRanker.PoolSize, RecommendationRanker.MaxDistance);
            Assert.Equal(RecommendationRanker.MaxResults, recommendations.Count);
            Assert.Contains(otherKey.Id, recommendations.Take(10).Select(t => t.Id));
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

        private async Task<Coral.Database.Models.Album> AddAlbum(string name, Coral.Database.Models.AlbumType? type,
            bool isCompilation, params Coral.Database.Models.ArtistWithRole[] credits)
        {
            var album = new Coral.Database.Models.Album
            {
                Name = name, Type = type, IsCompilation = isCompilation, CreatedAt = DateTime.UtcNow,
                Artists = credits.ToList(),
            };
            TestDatabase.Context.Albums.Add(album);
            await TestDatabase.Context.SaveChangesAsync();
            return album;
        }

        [Fact]
        public async Task GetArtist_MainGuestRemixerAndOnCompilations_PutsEachAlbumInItsLists()
        {
            // arrange: one artist in every role, on albums of every kind
            var artist = new Coral.Database.Models.Artist { Name = "Halogenix", CreatedAt = DateTime.UtcNow };
            var main = new Coral.Database.Models.ArtistWithRole { Artist = artist, Role = Coral.Database.Models.ArtistRole.Main };
            var guest = new Coral.Database.Models.ArtistWithRole { Artist = artist, Role = Coral.Database.Models.ArtistRole.Guest };
            var remixer = new Coral.Database.Models.ArtistWithRole { Artist = artist, Role = Coral.Database.Models.ArtistRole.Remixer };
            var other = TestDatabase.LenzmanAsMain;
            await AddAlbum("Own LP", null, false, main);
            await AddAlbum("Own EP", Coral.Database.Models.AlbumType.EP, false, main, other);
            await AddAlbum("Feature", Coral.Database.Models.AlbumType.Single, false, other, guest);
            await AddAlbum("Remix", Coral.Database.Models.AlbumType.Single, false, other, remixer);
            await AddAlbum("Own Remixes", Coral.Database.Models.AlbumType.EP, false, main, remixer);
            await AddAlbum("Comp Type", Coral.Database.Models.AlbumType.Compilation, false, other, guest);
            await AddAlbum("Comp Tag", null, true, main, remixer);
            await AddAlbum("Comp Remix", Coral.Database.Models.AlbumType.Compilation, false, other, remixer);
            await AddAlbum("Someone Else", Coral.Database.Models.AlbumType.Album, false, other);

            // act
            var page = (await LibraryService.GetArtist(artist.Id))!;

            // assert
            Assert.Equal("Halogenix", page.Name);
            Assert.Equal(["Own EP", "Own LP", "Own Remixes"], page.Releases.Select(a => a.Name).Order());
            Assert.Equal(["Feature"], page.FeaturedIn.Select(a => a.Name));
            Assert.Equal(["Comp Remix", "Comp Tag", "Own Remixes", "Remix"], page.RemixerIn.Select(a => a.Name).Order());
            Assert.Equal(["Comp Tag", "Comp Type"], page.InCompilation.Select(a => a.Name).Order());
            var ownEp = page.Releases.Single(a => a.Name == "Own EP");
            Assert.Equal(["Halogenix", "Lenzman"], ownEp.Artists.Select(a => a.Name).Order());
        }

        [Fact]
        public async Task GetArtist_ListsInAlbumIdOrder()
        {
            var artist = new Coral.Database.Models.Artist { Name = "Halogenix", CreatedAt = DateTime.UtcNow };
            var main = new Coral.Database.Models.ArtistWithRole { Artist = artist, Role = Coral.Database.Models.ArtistRole.Main };
            for (var i = 0; i < 8; i++)
                await AddAlbum($"LP {i}", Coral.Database.Models.AlbumType.Album, false, main);

            var page = (await LibraryService.GetArtist(artist.Id))!;

            // SQLite keeps ids as upper case text
            Assert.Equal(
                page.Releases.Select(a => a.Id).OrderBy(id => id.ToString().ToUpperInvariant(), StringComparer.Ordinal),
                page.Releases.Select(a => a.Id));
        }

        [Fact]
        public async Task GetDiscography_ListsTypesInPageOrder_NewestFirst_AndPages()
        {
            // arrange: own albums, EPs and singles of several years, then a feature and a remix
            var artist = new Coral.Database.Models.Artist { Name = "Halogenix", CreatedAt = DateTime.UtcNow };
            var main = new Coral.Database.Models.ArtistWithRole { Artist = artist, Role = Coral.Database.Models.ArtistRole.Main };
            var guest = new Coral.Database.Models.ArtistWithRole { Artist = artist, Role = Coral.Database.Models.ArtistRole.Guest };
            var remixer = new Coral.Database.Models.ArtistWithRole { Artist = artist, Role = Coral.Database.Models.ArtistRole.Remixer };
            var other = TestDatabase.LenzmanAsMain;
            async Task Add(string name, Coral.Database.Models.AlbumType? type, int year, string? date, params Coral.Database.Models.ArtistWithRole[] credits)
            {
                var album = await AddAlbum(name, type, false, credits);
                album.ReleaseYear = year;
                album.ReleaseDate = date;
                await TestDatabase.Context.SaveChangesAsync();
            }
            await Add("Single 2019", Coral.Database.Models.AlbumType.Single, 2019, null, main);
            await Add("Remix", Coral.Database.Models.AlbumType.Single, 2023, null, other, remixer);
            await Add("LP 2015", Coral.Database.Models.AlbumType.Album, 2015, null, main);
            await Add("EP 2021", Coral.Database.Models.AlbumType.EP, 2021, null, main);
            await Add("LP 2020", null, 2020, "2020", main);
            await Add("LP 2020 May", Coral.Database.Models.AlbumType.Album, 2020, "2020-05-14", main);
            await Add("Feature", Coral.Database.Models.AlbumType.Single, 2024, null, other, guest);
            await Add("Mini 2017", Coral.Database.Models.AlbumType.MiniAlbum, 2017, null, main);

            // act
            var all = (await LibraryService.GetDiscography(artist.Id, 0, 20))!;
            var second = (await LibraryService.GetDiscography(artist.Id, 3, 3))!;

            // assert
            string[] order = ["LP 2020 May", "LP 2020", "LP 2015", "EP 2021", "Mini 2017", "Single 2019", "Feature", "Remix"];
            Assert.Equal(order, all.Data.Select(a => a.Name));
            Assert.Equal(8, all.TotalRecords);
            Assert.Equal(0, all.AvailableRecords);
            Assert.Equal(order[3..6], second.Data.Select(a => a.Name));
            Assert.Equal(8, second.TotalRecords);
            Assert.Equal(2, second.AvailableRecords);
            Assert.All(all.Data, a => Assert.NotNull(a.Tracks));
        }

        [Fact]
        public async Task GetDiscography_GivesTracksInOrder_AndTrackCount()
        {
            // any main artist of an album with two tracks or more
            var link = TestDatabase.Context.Set<Coral.Database.Models.AlbumArtist>()
                .Where(l => l.ArtistWithRole.Role == Coral.Database.Models.ArtistRole.Main && l.Album.Tracks.Count >= 2)
                .Select(l => new { l.AlbumsId, l.ArtistWithRole.ArtistId, Count = l.Album.Tracks.Count })
                .First();
            var artistId = link.ArtistId;

            var page = (await LibraryService.GetDiscography(artistId, 0, 20))!;
            var artist = (await LibraryService.GetArtist(artistId))!;

            var release = page.Data.Single(a => a.Id == link.AlbumsId);
            Assert.Equal(link.Count, release.Tracks.Count);
            Assert.Equal(release.Tracks.OrderBy(t => t.SortIndex).Select(t => t.Id), release.Tracks.Select(t => t.Id));
            Assert.Equal(link.Count, release.TrackCount);
            Assert.Equal(release.Tracks.Select(t => Math.Max(t.DiscNumber, 1)).Distinct().Count(), release.DiscCount);
            Assert.Equal(link.Count, artist.Releases.Single(a => a.Id == link.AlbumsId).TrackCount);
        }

        [Fact]
        public void AlbumLists_CountTracks_WithoutLoadingThem()
        {
            static string Sql<T>(IQueryable<T> q) => Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToQueryString(q);
            var albums = Coral.Dto.Mapping.DtoMapper.ProjectToSimpleAlbumDto(TestDatabase.Context.Albums);
            var album = Coral.Dto.Mapping.DtoMapper.ProjectToAlbumDto(TestDatabase.Context.Albums);
            var tracks = Coral.Dto.Mapping.DtoMapper.ProjectToTrackDto(TestDatabase.Context.Tracks);
            foreach (var sql in new[] { Sql(albums), Sql(album), Sql(tracks) }) Console.WriteLine(sql + "\n----");
            // Loads of tracks: a track column read from the Tracks table itself ("t", "t0"…), as a list of tracks has.
            static int Reads(string sql) => System.Text.RegularExpressions.Regex.Matches(sql, "\"t\\d*\"\\.\"DurationInSeconds\"").Count;
            // An album list reads no track: COUNT(*) for the tracks and a count of the distinct disc numbers.
            Assert.Contains("SELECT COUNT(*)", Sql(albums));
            Assert.Equal(0, Reads(Sql(albums)));
            foreach (var column in new[] { "Title", "DurationInSeconds", "SortIndex", "TrackNumber", "Comment" })
                Assert.DoesNotContain($"\"{column}\"", Sql(albums));
            // An album with its tracks reads them once, a track list its own tracks once.
            Assert.Equal(1, Reads(Sql(album)));
            Assert.Equal(1, Reads(Sql(tracks)));
        }

        [Fact]
        public async Task GetDiscography_UnknownId_ReturnsNull()
        {
            Assert.Null(await LibraryService.GetDiscography(Guid.NewGuid(), 0, 20));
        }

        [Fact]
        public async Task GetArtist_UnknownId_ReturnsNull()
        {
            Assert.Null(await LibraryService.GetArtist(Guid.NewGuid()));
        }
    }
}
