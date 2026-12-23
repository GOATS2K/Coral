using Coral.Dto.Mapping;
using Coral.Database;
using Coral.Database.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Coral.TestProviders;

public class TestDatabase
{
    public CoralDbContext Context;
    private IServiceProvider _serviceProvider;

    // a simple single with 2 tracks and a single artist
    public Artist Tatora;
    public Album BelieveBlankPagesSingle;
    public Track Believe;
    public Track BlankPages;
    public Genre DrumAndBass;

    // an extended EP with many guest features and a remix
    public Artist Lenzman;
    public ArtistWithRole LenzmanAsMain;
    public Artist Slay;
    public ArtistWithRole SlayAsGuest;
    public Artist DannySanchez;
    public ArtistWithRole DannySanchezAsGuest;
    public Artist Fox;
    public ArtistWithRole FoxAsGuest;
    public Artist Satl;
    public ArtistWithRole SatlAsGuest;
    public Artist Jubei;
    public ArtistWithRole JubeiAsRemixer;

    public Album ALittleWhileLonger;
    public Track LilSouljah;
    public Track Zusterliefde;
    public Track GimmeASec;
    public Track OldTimesSake;
    public Track Starlight;
    public Track Yasukuni;
    public Track Combo;
    public Track DownForWhatever;

    // a single track to test non-latin character search
    public Artist IchikoAoba;
    public ArtistWithRole IchikoAobaAsMain;
    public Artist RyuichiSakamoto;
    public ArtistWithRole RyuichiSakamotoAsGuest;
    public Track Fuwarin;
    public Genre Folk;
    public Album Radio;
    
    /// <summary>
    /// Adds a user and makes them the signed-in one, whose favourites queries see (as a request's user). Returns
    /// their id.
    /// </summary>
    public Guid SignIn(string username = "owner", UserRole role = UserRole.Admin)
    {
        var user = new User
        {
            Id = Guid.NewGuid(), Username = username, PasswordHash = "-", Role = role,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
        };
        Context.Users.Add(user);
        Context.SaveChanges();
        Context.CurrentUserId = user.Id;
        return user.Id;
    }

    public TestDatabase(Action<DbContextOptionsBuilder> optionsAction)
    {
        var serviceCollection = new ServiceCollection();
        serviceCollection.AddDbContext<CoralDbContext>(optionsAction);
        _serviceProvider = serviceCollection.BuildServiceProvider();
        Context = _serviceProvider.GetRequiredService<CoralDbContext>();
        Context.Database.EnsureCreated();

        // Create FTS5 virtual tables for search
        CreateFts5Tables();
        foreach (var sql in TrackListVersion.Create()) Context.Database.ExecuteSqlRaw(sql);

        var currentTime = DateTime.UtcNow;

        Context.Artists.Add(Tatora = new Artist()
        {
            Name = "Tatora",
            CreatedAt = currentTime,
        });

        Context.Artists.Add(Lenzman = new Artist()
        {
            Name = "Lenzman",
            CreatedAt = currentTime,
        });

        Context.Artists.Add(IchikoAoba = new Artist()
        {
            Name = "Ichiko Aoba",
            CreatedAt = currentTime,
        });

        Context.Artists.Add(RyuichiSakamoto = new Artist()
        {
            Name = "Ryuichi Sakamoto",
            CreatedAt = currentTime,
        });

        Context.ArtistsWithRoles.Add(LenzmanAsMain = new ArtistWithRole()
        {
            Role = ArtistRole.Main,
            Artist = Lenzman
        });

        Context.ArtistsWithRoles.Add(IchikoAobaAsMain = new ArtistWithRole()
        {
            Role = ArtistRole.Main,
            Artist = IchikoAoba
        });

        Context.ArtistsWithRoles.Add(RyuichiSakamotoAsGuest = new ArtistWithRole()
        {
            Role = ArtistRole.Guest,
            Artist = RyuichiSakamoto
        });


        Context.Artists.Add(Slay = new Artist()
        {
            Name = "Slay",
            CreatedAt = currentTime
        });

        Context.ArtistsWithRoles.Add(SlayAsGuest = new ArtistWithRole()
        {
            Role = ArtistRole.Guest,
            Artist = Slay
        });

        Context.Artists.Add(DannySanchez = new Artist()
        {
            Name = "Danny Sanchez",
            CreatedAt = currentTime,
        });

        Context.ArtistsWithRoles.Add(DannySanchezAsGuest = new ArtistWithRole()
        {
            Role = ArtistRole.Guest,
            Artist = DannySanchez
        });

        Context.Artists.Add(Fox = new Artist()
        {
            Name = "Fox",
            CreatedAt = currentTime
        });

        Context.ArtistsWithRoles.Add(FoxAsGuest = new ArtistWithRole()
        {
            Role = ArtistRole.Guest,
            Artist = Fox
        });

        Context.Artists.Add(Satl = new Artist()
        {
            Name = "Satl",
            CreatedAt = currentTime
        });

        Context.ArtistsWithRoles.Add(SatlAsGuest = new ArtistWithRole()
        {
            Role = ArtistRole.Guest,
            Artist = Satl,
        });

        Context.Artists.Add(Jubei = new Artist()
        {
            Name = "Jubei",
            CreatedAt = currentTime
        });

        Context.ArtistsWithRoles.Add(JubeiAsRemixer = new ArtistWithRole()
        {
            Role = ArtistRole.Remixer,
            Artist = Jubei
        });

        Context.Genres.Add(DrumAndBass = new Genre()
        {
            Name = "Drum & Bass",
            CreatedAt = currentTime,
        });

        Context.Genres.Add(Folk = new Genre()
        {
            Name = "Folk",
            CreatedAt = currentTime,
        });

        Context.Albums.Add(BelieveBlankPagesSingle = new Album()
        {
            Artists = new List<ArtistWithRole>(),
            CreatedAt = currentTime,
            Name = "Believe / Blank Pages",
            ReleaseYear = 2020,
            TrackTotal = 2,
            DiscTotal = 1,
        });

        Context.Albums.Add(ALittleWhileLonger = new Album()
        {
            Artists = new List<ArtistWithRole>()
            {
                LenzmanAsMain, SlayAsGuest, DannySanchezAsGuest, FoxAsGuest, SatlAsGuest, JubeiAsRemixer
            },
            CreatedAt = currentTime,
            Name = "A Little While Longer",
            Type = AlbumType.MiniAlbum,
            ReleaseYear = 2021,
            TrackTotal = 8,
            DiscTotal = 1,
            CoverFilePath = "nice album art"
        });

        Context.Albums.Add(Radio = new Album()
        {
            Artists = new List<ArtistWithRole>()
            {
                IchikoAobaAsMain, RyuichiSakamotoAsGuest
            },
            CreatedAt = currentTime,
            Name = "Radio",
            Type = AlbumType.Album,
            ReleaseYear = 2013,
            TrackTotal = 10,
            DiscTotal = 1,
            CoverFilePath = "nice album art"
        });

        Context.Tracks.Add(Believe = new Track()
        {
            Artists = new List<ArtistWithRole>()
            {
                new ArtistWithRole()
                {
                    Artist = Tatora,
                    Role = ArtistRole.Main
                }
            },
            Album = BelieveBlankPagesSingle,
            CreatedAt = currentTime,
            DurationInSeconds = 269,
            DiscNumber = 1,
            TrackNumber = 1,
            Title = "Believe",
            Genre = DrumAndBass,
            AudioFile = new AudioFile()
            {
                FilePath = "",
                FileSizeInBytes = 0,
                AudioMetadata = new AudioMetadata()
                {
                    Codec = "FLAC",
                    Channels = 2,
                    Bitrate = 1411,
                    SampleRate = 44100
                },
                Library = new MusicLibrary()
                {
                    LibraryPath = ""
                },
            },
        });

        Context.Tracks.Add(BlankPages = new Track()
        {
            Artists = new List<ArtistWithRole>()
            {
                new ArtistWithRole()
                {
                    Artist = Tatora,
                    Role = ArtistRole.Main
                }
            },
            Album = BelieveBlankPagesSingle,
            CreatedAt = currentTime,
            DurationInSeconds = 243,
            DiscNumber = 1,
            TrackNumber = 1,
            Title = "Blank Pages",
            Genre = DrumAndBass,
            AudioFile = new AudioFile()
            {
                FilePath = "",
                FileSizeInBytes = 0,
                AudioMetadata = new AudioMetadata()
                {
                    Codec = "FLAC",
                    Channels = 2,
                    Bitrate = 1411,
                    SampleRate = 44100
                },
                Library = new MusicLibrary()
                {
                    LibraryPath = ""
                },
            },
        });

        Context.Tracks.Add(LilSouljah = new Track()
        {
            Artists = new List<ArtistWithRole>()
            {
                LenzmanAsMain,
                SlayAsGuest
            },
            Album = ALittleWhileLonger,
            CreatedAt = currentTime,
            DurationInSeconds = 254,
            DiscNumber = 1,
            TrackNumber = 1,
            Title = "Lil Souljah (feat. Slay)",
            Genre = DrumAndBass,
            AudioFile = new AudioFile()
            {
                FilePath = "",
                FileSizeInBytes = 0,
                AudioMetadata = new AudioMetadata()
                {
                    Codec = "FLAC",
                    Channels = 2,
                    Bitrate = 1411,
                    SampleRate = 44100
                },
                Library = new MusicLibrary()
                {
                    LibraryPath = ""
                },
            },
        });
        Context.Tracks.Add(Zusterliefde = new Track()
        {
            Artists = new List<ArtistWithRole>()
            {
                LenzmanAsMain
            },
            Album = ALittleWhileLonger,
            CreatedAt = currentTime,
            DurationInSeconds = 303,
            DiscNumber = 1,
            TrackNumber = 2,
            Title = "Zusterliefde",
            Genre = DrumAndBass,
            AudioFile = new AudioFile()
            {
                FilePath = "",
                FileSizeInBytes = 0,
                AudioMetadata = new AudioMetadata()
                {
                    Codec = "FLAC",
                    Channels = 2,
                    Bitrate = 1411,
                    SampleRate = 44100
                },
                Library = new MusicLibrary()
                {
                    LibraryPath = ""
                },
            },
        });
        Context.Tracks.Add(GimmeASec = new Track()
        {
            Artists = new List<ArtistWithRole>()
            {
                LenzmanAsMain,
                DannySanchezAsGuest
            },
            Album = ALittleWhileLonger,
            CreatedAt = currentTime,
            DurationInSeconds = 272,
            DiscNumber = 1,
            TrackNumber = 3,
            Title = "Gimme a Sec (feat. Danny Sanchez)",
            Genre = DrumAndBass,
            AudioFile = new AudioFile()
            {
                FilePath = "",
                FileSizeInBytes = 0,
                AudioMetadata = new AudioMetadata()
                {
                    Codec = "FLAC",
                    Channels = 2,
                    Bitrate = 1411,
                    SampleRate = 44100
                },
                Library = new MusicLibrary()
                {
                    LibraryPath = ""
                },
            },
        });
        Context.Tracks.Add(OldTimesSake = new Track()
        {
            Artists = new List<ArtistWithRole>()
            {
                LenzmanAsMain
            },
            Album = ALittleWhileLonger,
            CreatedAt = currentTime,
            DurationInSeconds = 319,
            DiscNumber = 1,
            TrackNumber = 4,
            Title = "Old Times' Sake",
            Genre = DrumAndBass,
            AudioFile = new AudioFile()
            {
                FilePath = "",
                FileSizeInBytes = 0,
                AudioMetadata = new AudioMetadata()
                {
                    Codec = "FLAC",
                    Channels = 2,
                    Bitrate = 1411,
                    SampleRate = 44100
                },
                Library = new MusicLibrary()
                {
                    LibraryPath = ""
                },
            },
        });
        Context.Tracks.Add(Starlight = new Track()
        {
            Artists = new List<ArtistWithRole>()
            {
                LenzmanAsMain, FoxAsGuest
            },
            Album = ALittleWhileLonger,
            CreatedAt = currentTime,
            DurationInSeconds = 272,
            DiscNumber = 1,
            TrackNumber = 5,
            Title = "Starlight (feat. Fox)",
            Genre = DrumAndBass,
            AudioFile = new AudioFile()
            {
                FilePath = "",
                FileSizeInBytes = 0,
                AudioMetadata = new AudioMetadata()
                {
                    Codec = "FLAC",
                    Channels = 2,
                    Bitrate = 1411,
                    SampleRate = 44100
                },
                Library = new MusicLibrary()
                {
                    LibraryPath = ""
                },
            },
        });
        Context.Tracks.Add(Yasukuni = new Track()
        {
            Artists = new List<ArtistWithRole>()
            {
                LenzmanAsMain
            },
            Album = ALittleWhileLonger,
            CreatedAt = currentTime,
            DurationInSeconds = 307,
            DiscNumber = 1,
            TrackNumber = 6,
            Title = "Yasukuni",
            Genre = DrumAndBass,
            AudioFile = new AudioFile()
            {
                FilePath = "",
                FileSizeInBytes = 0,
                AudioMetadata = new AudioMetadata()
                {
                    Codec = "FLAC",
                    Channels = 2,
                    Bitrate = 1411,
                    SampleRate = 44100
                },
                Library = new MusicLibrary()
                {
                    LibraryPath = ""
                },
            },
        });
        Context.Tracks.Add(Combo = new Track()
        {
            Artists = new List<ArtistWithRole>()
            {
                LenzmanAsMain, SatlAsGuest
            },
            Album = ALittleWhileLonger,
            CreatedAt = currentTime,
            DurationInSeconds = 303,
            DiscNumber = 1,
            TrackNumber = 7,
            Title = "Combo (feat. Satl)",
            Genre = DrumAndBass,
            AudioFile = new AudioFile()
            {
                FilePath = "",
                FileSizeInBytes = 0,
                AudioMetadata = new AudioMetadata()
                {
                    Codec = "FLAC",
                    Channels = 2,
                    Bitrate = 1411,
                    SampleRate = 44100
                },
                Library = new MusicLibrary()
                {
                    LibraryPath = ""
                },
            },
        });
        Context.Tracks.Add(DownForWhatever = new Track()
        {
            Artists = new List<ArtistWithRole>()
            {
                LenzmanAsMain, JubeiAsRemixer
            },
            Album = ALittleWhileLonger,
            CreatedAt = currentTime,
            DurationInSeconds = 330,
            DiscNumber = 1,
            TrackNumber = 8,
            Title = "Down For Whatever (Jubei Remix)",
            Genre = DrumAndBass,
            AudioFile = new AudioFile()
            {
                FilePath = "",
                FileSizeInBytes = 0,
                AudioMetadata = new AudioMetadata()
                {
                    Codec = "FLAC",
                    Channels = 2,
                    Bitrate = 1411,
                    SampleRate = 44100
                },
                Library = new MusicLibrary()
                {
                    LibraryPath = ""
                },
            },
        });

        Context.Tracks.Add(Fuwarin = new Track()
        {
            Artists = new List<ArtistWithRole>()
            {
                IchikoAobaAsMain, RyuichiSakamotoAsGuest
            },
            Album = Radio,
            CreatedAt = currentTime,
            DurationInSeconds = 264,
            DiscNumber = 1,
            TrackNumber = 5,
            Title = "不和リン",
            AudioFile = new AudioFile()
            {
                FilePath = @"/tmp/coral/Ichiko Aoba (青葉市子) - Radio (ラヂヲ) (2013) [FLAC]/05 - Ichiko Aoba - 不和リン.flac",
                FileSizeInBytes = 0,
                AudioMetadata = new AudioMetadata()
                {
                    Codec = "FLAC",
                    Channels = 2,
                    Bitrate = 1411,
                    SampleRate = 44100
                },
                Library = new MusicLibrary()
                {
                    LibraryPath = ""
                },
            },
            Genre = Folk,
        });

        Context.SaveChanges();

        // Populate SearchText and FTS tables after initial data is saved
        PopulateSearchTextAndFts();
    }

    public void Dispose()
    {
        Context.Database.CloseConnection();
        Context.Dispose();
    }

    private void CreateFts5Tables()
    {
        // Create FTS5 virtual tables
        Context.Database.ExecuteSqlRaw("CREATE VIRTUAL TABLE IF NOT EXISTS TrackSearch USING fts5(id UNINDEXED, search_text);");
        Context.Database.ExecuteSqlRaw("CREATE VIRTUAL TABLE IF NOT EXISTS AlbumSearch USING fts5(id UNINDEXED, search_text);");
        Context.Database.ExecuteSqlRaw("CREATE VIRTUAL TABLE IF NOT EXISTS ArtistSearch USING fts5(id UNINDEXED, search_text);");

        // Create triggers for FTS sync
        Context.Database.ExecuteSqlRaw(@"
            CREATE TRIGGER IF NOT EXISTS Tracks_fts_ai AFTER INSERT ON Tracks BEGIN
                INSERT INTO TrackSearch(id, search_text) VALUES (new.Id, new.SearchText);
            END;");
        Context.Database.ExecuteSqlRaw(@"
            CREATE TRIGGER IF NOT EXISTS Tracks_fts_ad AFTER DELETE ON Tracks BEGIN
                DELETE FROM TrackSearch WHERE id = old.Id;
            END;");
        Context.Database.ExecuteSqlRaw(@"
            CREATE TRIGGER IF NOT EXISTS Tracks_fts_au AFTER UPDATE OF SearchText ON Tracks BEGIN
                DELETE FROM TrackSearch WHERE id = old.Id;
                INSERT INTO TrackSearch(id, search_text) VALUES (new.Id, new.SearchText);
            END;");

        Context.Database.ExecuteSqlRaw(@"
            CREATE TRIGGER IF NOT EXISTS Albums_fts_ai AFTER INSERT ON Albums BEGIN
                INSERT INTO AlbumSearch(id, search_text) VALUES (new.Id, new.SearchText);
            END;");
        Context.Database.ExecuteSqlRaw(@"
            CREATE TRIGGER IF NOT EXISTS Albums_fts_ad AFTER DELETE ON Albums BEGIN
                DELETE FROM AlbumSearch WHERE id = old.Id;
            END;");
        Context.Database.ExecuteSqlRaw(@"
            CREATE TRIGGER IF NOT EXISTS Albums_fts_au AFTER UPDATE OF SearchText ON Albums BEGIN
                DELETE FROM AlbumSearch WHERE id = old.Id;
                INSERT INTO AlbumSearch(id, search_text) VALUES (new.Id, new.SearchText);
            END;");

        Context.Database.ExecuteSqlRaw(@"
            CREATE TRIGGER IF NOT EXISTS Artists_fts_ai AFTER INSERT ON Artists BEGIN
                INSERT INTO ArtistSearch(id, search_text) VALUES (new.Id, new.SearchText);
            END;");
        Context.Database.ExecuteSqlRaw(@"
            CREATE TRIGGER IF NOT EXISTS Artists_fts_ad AFTER DELETE ON Artists BEGIN
                DELETE FROM ArtistSearch WHERE id = old.Id;
            END;");
        Context.Database.ExecuteSqlRaw(@"
            CREATE TRIGGER IF NOT EXISTS Artists_fts_au AFTER UPDATE OF SearchText ON Artists BEGIN
                DELETE FROM ArtistSearch WHERE id = old.Id;
                INSERT INTO ArtistSearch(id, search_text) VALUES (new.Id, new.SearchText);
            END;");
    }

    private void PopulateSearchTextAndFts()
    {
        // Populate SearchText for Artists
        Context.Database.ExecuteSqlRaw("UPDATE Artists SET SearchText = LOWER(Name);");

        // Populate SearchText for Albums
        Context.Database.ExecuteSqlRaw(@"
            UPDATE Albums SET SearchText = LOWER(
                Name || ' ' ||
                COALESCE((SELECT GROUP_CONCAT(a.Name, ' ')
                          FROM Artists a
                          INNER JOIN ArtistsWithRoles awr ON a.Id = awr.ArtistId
                          INNER JOIN AlbumArtistWithRole aawr ON awr.Id = aawr.ArtistsId
                          WHERE aawr.AlbumsId = Albums.Id), '') || ' ' ||
                COALESCE(ReleaseYear, '')
            );");

        // Populate SearchText for Tracks
        Context.Database.ExecuteSqlRaw(@"
            UPDATE Tracks SET SearchText = LOWER(
                Title || ' ' ||
                COALESCE((SELECT GROUP_CONCAT(a.Name, ' ')
                          FROM Artists a
                          INNER JOIN ArtistsWithRoles awr ON a.Id = awr.ArtistId
                          INNER JOIN ArtistWithRoleTrack awrt ON awr.Id = awrt.ArtistsId
                          WHERE awrt.TracksId = Tracks.Id), '') || ' ' ||
                COALESCE((SELECT Name FROM Albums WHERE Id = Tracks.AlbumId), '') || ' ' ||
                COALESCE((SELECT ReleaseYear FROM Albums WHERE Id = Tracks.AlbumId), '') || ' ' ||
                COALESCE((SELECT Name FROM Genres WHERE Id = Tracks.GenreId), '')
            );");

        // Populate FTS tables
        Context.Database.ExecuteSqlRaw("INSERT INTO ArtistSearch(id, search_text) SELECT Id, SearchText FROM Artists;");
        Context.Database.ExecuteSqlRaw("INSERT INTO AlbumSearch(id, search_text) SELECT Id, SearchText FROM Albums;");
        Context.Database.ExecuteSqlRaw("INSERT INTO TrackSearch(id, search_text) SELECT Id, SearchText FROM Tracks;");
    }
}