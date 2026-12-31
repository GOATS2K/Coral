using Coral.Configuration;
using Coral.Database.Configurations;
using Coral.Database.Models;
using Microsoft.EntityFrameworkCore;

namespace Coral.Database;

public class CoralDbContext : DbContext
{
    public DbSet<Artwork> Artworks { get; set; }
    public DbSet<Track> Tracks { get; set; } = null!;
    public DbSet<Artist> Artists { get; set; } = null!;
    public DbSet<ArtistWithRole> ArtistsWithRoles { get; set; } = null!;
    public DbSet<Album> Albums { get; set; } = null!;
    public DbSet<Genre> Genres { get; set; } = null!;
    public DbSet<AudioFile> AudioFiles { get; set; } = null!;
    public DbSet<MusicLibrary> MusicLibraries { get; set; } = null!;
    public DbSet<AudioMetadata> AudioMetadata { get; set; } = null!;
    public DbSet<RecordLabel> RecordLabels { get; set; } = null!;
    public DbSet<FavoriteArtist> FavoriteArtists { get; set; } = null!;
    public DbSet<FavoriteAlbum> FavoriteAlbums { get; set; } = null!;
    public DbSet<Playlist> Playlists { get; set; } = null!;
    public DbSet<PlaylistTrack> PlaylistTracks { get; set; } = null!;
    public DbSet<ExcludedTrack> ExcludedTracks { get; set; } = null!;

    // Auth
    public DbSet<User> Users { get; set; } = null!;
    public DbSet<Device> Devices { get; set; } = null!;
    public DbSet<UserIntegration> UserIntegrations { get; set; } = null!;

    // Playback history
    public DbSet<TrackPlay> TrackPlays { get; set; } = null!;

    // Artist names chosen by an admin (W19): merges, never-split names, suggestions kept apart
    public DbSet<ArtistNameRule> ArtistNameRules { get; set; } = null!;
    public DbSet<ArtistNameRuleEntry> ArtistNameRuleEntries { get; set; } = null!;
    public DbSet<ArtistSuggestionDismissal> ArtistSuggestionDismissals { get; set; } = null!;

    // Files a scan skipped (no audio), so later scans don't read them again until they change
    public DbSet<SkippedFile> SkippedFiles { get; set; } = null!;

    // What left Coral with its files, until they are back (TrackMemory)
    public DbSet<RememberedTrack> RememberedTracks { get; set; } = null!;
    public DbSet<RememberedTagOverride> RememberedTagOverrides { get; set; } = null!;
    public DbSet<RememberedAlbum> RememberedAlbums { get; set; } = null!;
    public DbSet<RememberedArtist> RememberedArtists { get; set; } = null!;

    // One-time data migrations this install has had applied
    public DbSet<DataMigration> DataMigrations { get; set; } = null!;

    // Albums a join or split left empty: their ids open the album their tracks went to (AlbumJoins)
    public DbSet<AlbumRedirect> AlbumRedirects { get; set; } = null!;
    public DbSet<AlbumMove> AlbumMoves { get; set; } = null!;

    // The tag editor
    public DbSet<TagOverride> TagOverrides { get; set; } = null!;
    public DbSet<TagEditorSetting> TagEditorSettings { get; set; } = null!;
    // The tunes of the library's mixes
    public DbSet<MixTracklist> MixTracklists { get; set; } = null!;
    public DbSet<MixTune> MixTunes { get; set; } = null!;

    // Albums shared with a link
    public DbSet<SharedLink> SharedLinks { get; set; } = null!;

    private readonly ICurrentUser? _currentUser;
    private Guid? _userId;

    public CoralDbContext(DbContextOptions<CoralDbContext> options)
        : base(options)
    {
    }

    public CoralDbContext(DbContextOptions<CoralDbContext> options, ICurrentUser currentUser)
        : base(options)
    {
        _currentUser = currentUser;
    }

    /// <summary>
    /// Whose favourites queries see (the request's user; settable for tests). Null: none. Work across users (artist
    /// merges, regrouped albums) uses IgnoreQueryFilters.
    /// </summary>
    public Guid? CurrentUserId
    {
        get => _userId ?? _currentUser?.Id;
        set => _userId = value;
    }

    protected override void OnConfiguring(DbContextOptionsBuilder options)
    {
        if (!options.IsConfigured)
        {
            options.UseSqlite($"Data Source={ApplicationConfiguration.SqliteDbPath}", o =>
            {
                o.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery);
            });
        }
    }
    
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ArtistNameRuleEntry>()
            .HasOne(e => e.Rule).WithMany(r => r.Entries).HasForeignKey(e => e.RuleId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<ArtistSuggestionDismissal>().HasIndex(d => d.Key).IsUnique();
        modelBuilder.Entity<SkippedFile>().HasIndex(f => new { f.LibraryId, f.FilePath }).IsUnique();
        modelBuilder.Entity<DataMigration>().HasKey(m => m.Id);
        modelBuilder.Entity<AlbumRedirect>().HasKey(r => r.FromAlbumId);
        modelBuilder.Entity<AlbumRedirect>().HasIndex(r => r.ToAlbumId);
        modelBuilder.Entity<TagOverride>().HasIndex(o => new { o.TrackId, o.Key }).IsUnique();
        modelBuilder.Entity<TagOverride>()
            .HasOne(o => o.Track).WithMany().HasForeignKey(o => o.TrackId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<TagEditorSetting>().HasIndex(s => s.UserId).IsUnique();
        modelBuilder.Entity<TagEditorSetting>()
            .HasOne(s => s.User).WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<SharedLink>().HasIndex(l => l.Token).IsUnique();
        // A scan and a regroup look for the album of a key once per new album
        modelBuilder.Entity<Album>().HasIndex(a => a.GroupKey);

        // Configure CURRENT_TIMESTAMP defaults for all BaseTable entities
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            if (typeof(BaseTable).IsAssignableFrom(entityType.ClrType))
            {
                modelBuilder.Entity(entityType.ClrType)
                    .Property(nameof(BaseTable.CreatedAt))
                    .HasDefaultValueSql("CURRENT_TIMESTAMP");

                modelBuilder.Entity(entityType.ClrType)
                    .Property(nameof(BaseTable.UpdatedAt))
                    .HasDefaultValueSql("CURRENT_TIMESTAMP");
            }
        }

        // SQLite: Convert string arrays to comma-separated strings
        var stringArrayComparer = new Microsoft.EntityFrameworkCore.ChangeTracking.ValueComparer<string[]>(
            (c1, c2) => c1!.SequenceEqual(c2!),
            c => c.Aggregate(0, (a, v) => HashCode.Combine(a, v.GetHashCode())),
            c => c.ToArray()
        );

        modelBuilder.Entity<Models.Artwork>()
            .Property(a => a.Colors)
            .HasConversion(
                v => string.Join(",", v),
                v => v.Split(',', StringSplitOptions.RemoveEmptyEntries)
            )
            .Metadata.SetValueComparer(stringArrayComparer);

        // Configure Paths as JSON column containing a list
        modelBuilder.Entity<Models.Artwork>()
            .OwnsMany(a => a.Paths, pb =>
            {
                pb.ToJson();
            });

        // Performance: Index on AlbumId for artwork queries (no longer need Size since it's in JSON)
        modelBuilder.Entity<Models.Artwork>()
            .HasIndex(a => a.AlbumId);

        // A mix's tracklist outlives its track (a moved file is a new track), and a line outlives its tune's track
        modelBuilder.Entity<MixTracklist>().HasIndex(m => m.TrackId).IsUnique();
        modelBuilder.Entity<MixTracklist>().Property(m => m.Revision).IsConcurrencyToken();
        modelBuilder.Entity<MixTracklist>().HasOne(m => m.Track).WithMany().HasForeignKey(m => m.TrackId).OnDelete(DeleteBehavior.SetNull);
        modelBuilder.Entity<MixTracklist>().HasMany(m => m.Tunes).WithOne(t => t.MixTracklist).HasForeignKey(t => t.MixTracklistId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<MixTune>().HasOne(t => t.Track).WithMany().HasForeignKey(t => t.TrackId).OnDelete(DeleteBehavior.SetNull);
        modelBuilder.Entity<MixTune>().HasMany(t => t.Matches).WithOne().HasForeignKey(m => m.MixTuneId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<MixTuneMatch>().ToTable("MixTuneMatches").HasKey(m => new { m.MixTuneId, m.Position });
        modelBuilder.Entity<MixTuneMatch>().HasOne(m => m.Track).WithMany().HasForeignKey(m => m.TrackId).OnDelete(DeleteBehavior.Cascade);

        // Performance: Composite indexes for join tables to improve join performance
        modelBuilder.Entity<Models.Track>()
            .HasIndex(t => new { t.AlbumId, t.DiscNumber, t.TrackNumber });

        modelBuilder.Entity<Models.ArtistWithRole>()
            .HasIndex(a => new { a.ArtistId, a.Role });

        // Favourites are per user: queries see only the signed-in user's, so every projection, include and count of
        // Album.Favorites / Artist.Favorites is theirs. Deleting a user deletes their favourites.
        modelBuilder.Entity<FavoriteAlbum>().HasQueryFilter(f => f.UserId == CurrentUserId);
        modelBuilder.Entity<FavoriteArtist>().HasQueryFilter(f => f.UserId == CurrentUserId);
        modelBuilder.Entity<FavoriteAlbum>().HasIndex(f => new { f.UserId, f.AlbumId }).IsUnique();
        modelBuilder.Entity<FavoriteArtist>().HasIndex(f => new { f.UserId, f.ArtistId }).IsUnique();

        // Tracks left out of recommendations are per user too. Deleting the track or the user deletes the row.
        modelBuilder.Entity<ExcludedTrack>().HasQueryFilter(e => e.UserId == CurrentUserId);
        modelBuilder.Entity<ExcludedTrack>().HasIndex(e => new { e.UserId, e.TrackId }).IsUnique();
        modelBuilder.Entity<ExcludedTrack>().HasOne(e => e.Track).WithMany().HasForeignKey(e => e.TrackId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<ExcludedTrack>().HasOne(e => e.User).WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Cascade);

        // Playlists belong to a user; deleting the user deletes their playlists
        modelBuilder.Entity<Models.Playlist>()
            .HasOne(p => p.User)
            .WithMany()
            .HasForeignKey(p => p.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        // Membership lookups. Not unique: a track can be in a playlist more than once
        // (Liked Songs keeps one of each in code)
        modelBuilder.Entity<Models.PlaylistTrack>()
            .HasIndex(pt => new { pt.PlaylistId, pt.TrackId });

        // The database has no foreign key: a row keeps its place while its track is gone (RememberedTrack), and the
        // track comes back with the same id. Queries that read through Track join it, so they leave such rows out.
        modelBuilder.Entity<Models.PlaylistTrack>()
            .HasOne(pt => pt.Track).WithMany().HasForeignKey(pt => pt.TrackId).ExcludeForeignKeyFromMigrations();
        modelBuilder.Entity<RememberedTrack>().HasIndex(t => t.FilePath);
        modelBuilder.Entity<RememberedTagOverride>().HasIndex(o => o.TrackId);

        // Credits: the many-to-many tables carry each credit's place in the tags (AppearanceOrder).
        // Table and column names are the ones EF Core gave the original implicit join tables.
        modelBuilder.Entity<Models.Track>()
            .HasMany(t => t.Artists)
            .WithMany(a => a.Tracks)
            .UsingEntity<Models.TrackArtist>(
                right => right.HasOne(l => l.ArtistWithRole).WithMany().HasForeignKey(l => l.ArtistsId),
                left => left.HasOne(l => l.Track).WithMany(t => t.ArtistLinks).HasForeignKey(l => l.TracksId),
                join =>
                {
                    join.ToTable("ArtistWithRoleTrack");
                    join.HasKey(l => new { l.ArtistsId, l.TracksId });
                    join.HasIndex(l => l.TracksId);
                });

        modelBuilder.Entity<Models.Album>()
            .HasMany(a => a.Artists)
            .WithMany(a => a.Albums)
            .UsingEntity<Models.AlbumArtist>(
                right => right.HasOne(l => l.ArtistWithRole).WithMany().HasForeignKey(l => l.ArtistsId),
                left => left.HasOne(l => l.Album).WithMany(a => a.ArtistLinks).HasForeignKey(l => l.AlbumsId),
                join =>
                {
                    join.ToTable("AlbumArtistWithRole");
                    join.HasKey(l => new { l.AlbumsId, l.ArtistsId });
                    join.HasIndex(l => l.ArtistsId);
                });

        // Genres: a track's first genre, and all the genres its tag lists, in order
        modelBuilder.Entity<Models.Track>()
            .HasOne(t => t.Genre)
            .WithMany(g => g.Tracks)
            .HasForeignKey(t => t.GenreId);

        modelBuilder.Entity<Models.Track>()
            .HasMany(t => t.Genres)
            .WithMany(g => g.TaggedTracks)
            .UsingEntity<Models.TrackGenre>(
                right => right.HasOne(l => l.Genre).WithMany().HasForeignKey(l => l.GenreId),
                left => left.HasOne(l => l.Track).WithMany(t => t.GenreLinks).HasForeignKey(l => l.TrackId),
                join =>
                {
                    join.ToTable("TrackGenres");
                    join.HasKey(l => new { l.TrackId, l.GenreId });
                    join.HasIndex(l => l.GenreId);
                });

        // Auth: Unique indexes
        modelBuilder.Entity<User>()
            .HasIndex(u => u.Username)
            .IsUnique();

        // Integrations: Unique index on (UserId, IntegrationName)
        modelBuilder.Entity<UserIntegration>()
            .HasIndex(ui => new { ui.UserId, ui.IntegrationName })
            .IsUnique();

        // Playback history: queried per user, newest first. Deleting a user or track removes
        // its plays; deleting a device keeps the plays but forgets the device.
        modelBuilder.Entity<TrackPlay>()
            .HasIndex(p => new { p.UserId, p.PlayedAt });

        modelBuilder.Entity<TrackPlay>()
            .HasOne(p => p.Device)
            .WithMany()
            .HasForeignKey(p => p.DeviceId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<TrackPlay>()
            .HasOne(p => p.Playlist)
            .WithMany()
            .HasForeignKey(p => p.PlaylistId)
            .OnDelete(DeleteBehavior.SetNull);

        // The recommendation a play came from. Deleting the seed forgets it.
        modelBuilder.Entity<TrackPlay>()
            .HasOne(p => p.SeedTrack)
            .WithMany()
            .HasForeignKey(p => p.SeedTrackId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<TrackPlay>()
            .HasOne(p => p.SeedPlaylist)
            .WithMany()
            .HasForeignKey(p => p.SeedPlaylistId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}