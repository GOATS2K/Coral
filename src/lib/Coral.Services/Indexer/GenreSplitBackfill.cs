using Coral.Database;
using Coral.Database.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Coral.Services.Indexer;

/// <summary>
/// Splits the genres of libraries indexed before genre tags were split. Each such track has one Genre named after its
/// whole tag ("Dancehall; Disco; Dub", "Drum & Bass "); it gets one link per value instead (TrackGenres), and
/// Track.Genre becomes the first value. Works from the stored names, so no file is read. Genres left without
/// tracks are deleted.
/// </summary>
public interface IGenreSplitBackfill
{
    /// <summary>Splits the genres of tracks that have a genre but no genre links. Returns how many tracks it updated.</summary>
    Task<int> Run(CancellationToken cancellationToken = default);
}

public class GenreSplitBackfill : IGenreSplitBackfill
{
    private const int BatchSize = 1000;

    private readonly CoralDbContext _context;
    private readonly ILogger<GenreSplitBackfill> _logger;

    public GenreSplitBackfill(CoralDbContext context, ILogger<GenreSplitBackfill> logger)
    {
        _context = context;
        _logger = logger;
    }

    private record UnsplitTrack(Guid TrackId, Guid GenreId);

    public async Task<int> Run(CancellationToken cancellationToken = default)
    {
        var tracks = await _context.Tracks
            .Where(t => t.GenreId != null && !t.GenreLinks.Any())
            .Select(t => new UnsplitTrack(t.Id, t.GenreId!.Value))
            .ToListAsync(cancellationToken);
        if (tracks.Count == 0)
            return 0;

        // Each old genre's values, as genres (found by exact name, or created)
        var genres = await _context.Genres.ToDictionaryAsync(g => g.Name, StringComparer.Ordinal, cancellationToken);
        var oldGenreIds = tracks.Select(t => t.GenreId).ToHashSet();
        var valuesOf = new Dictionary<Guid, List<Guid>>();
        foreach (var oldGenre in genres.Values.Where(g => oldGenreIds.Contains(g.Id)).ToList())
        {
            valuesOf[oldGenre.Id] = GenreNames.Split(oldGenre.Name)
                .Select(name => genres.TryGetValue(name, out var genre) ? genre.Id : Create(genres, name).Id)
                .ToList();
        }
        await _context.SaveChangesAsync(cancellationToken);

        foreach (var batch in tracks.Chunk(BatchSize))
        {
            _context.Set<TrackGenre>().AddRange(batch.SelectMany(t => valuesOf[t.GenreId]
                .Select((genreId, i) => new TrackGenre { TrackId = t.TrackId, GenreId = genreId, AppearanceOrder = i })));
            await _context.SaveChangesAsync(cancellationToken);
            _context.ChangeTracker.Clear();
        }

        // Track.Genre becomes the first value (none when the tag was only separators)
        foreach (var (oldGenreId, values) in valuesOf)
        {
            Guid? first = values.Count > 0 ? values[0] : null;
            if (first == oldGenreId)
                continue;
            await _context.Tracks
                .Where(t => t.GenreId == oldGenreId)
                .ExecuteUpdateAsync(set => set.SetProperty(t => t.GenreId, first), cancellationToken);
        }

        var deleted = await DeleteUnusedGenres(_context, cancellationToken);
        _logger.LogInformation("Split the genres of {Tracks} tracks; removed {Genres} genres no track uses", tracks.Count, deleted);
        return tracks.Count;
    }

    private Genre Create(Dictionary<string, Genre> genres, string name)
    {
        var genre = new Genre { Id = Guid.NewGuid(), Name = name, CreatedAt = DateTime.UtcNow };
        _context.Genres.Add(genre);
        genres[name] = genre;
        return genre;
    }

    /// <summary>Deletes genres no track lists. Returns how many.</summary>
    public static Task<int> DeleteUnusedGenres(CoralDbContext context, CancellationToken cancellationToken = default) =>
        context.Genres
            .Where(g => !context.Tracks.Any(t => t.GenreId == g.Id)
                        && !context.Set<TrackGenre>().Any(l => l.GenreId == g.Id))
            .ExecuteDeleteAsync(cancellationToken);
}
