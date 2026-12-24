using System.Globalization;
using System.Text;
using Coral.Database;
using Coral.Database.Models;
using Coral.Dto.Models;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services;

/// <summary>One spelling of a genre or label, and how many tracks have it.</summary>
public record NameSpelling(Guid Id, string Name, DateTime CreatedAt, int Tracks);

/// <summary>
/// Genres and labels as the apps show them: spellings that differ only in case and signs are one ("Hip Hop", "Hip-Hop"
/// and "hip hop"; "Soul:r" and "Soul:R"). Each has the name most tracks have and the oldest spelling's id. Nothing is
/// stored: the files, their tags and the Genres and RecordLabels rows stay as they are.
/// </summary>
public sealed class MergedNames
{
    /// <summary>Each spelling's id gives its merged genre.</summary>
    public IReadOnlyDictionary<Guid, GenreDto> Genres { get; }

    /// <summary>Each spelling's id gives its merged label. Labels with an empty name are left out.</summary>
    public IReadOnlyDictionary<Guid, LabelDto> Labels { get; }

    /// <summary>A merged genre's id gives the ids of all its spellings.</summary>
    public IReadOnlyDictionary<Guid, IReadOnlyList<Guid>> GenreSpellings { get; }

    /// <summary>A merged label's id gives the ids of all its spellings.</summary>
    public IReadOnlyDictionary<Guid, IReadOnlyList<Guid>> LabelSpellings { get; }

    /// <summary>Every label id that was read, also of the labels left out.</summary>
    private readonly HashSet<Guid> _labelIds;

    /// <summary>True when every id was read. An id they don't know came later: then the names are out of date.</summary>
    public bool Knows(IEnumerable<Guid> genreIds, IEnumerable<Guid> labelIds) =>
        genreIds.All(Genres.ContainsKey) && labelIds.All(_labelIds.Contains);

    public MergedNames(IEnumerable<NameSpelling> genres, IEnumerable<NameSpelling> labels)
    {
        labels = labels.ToList();
        _labelIds = labels.Select(l => l.Id).ToHashSet();
        var genreGroups = Group(genres, GenreKey);
        var labelGroups = Group(labels.Where(l => !string.IsNullOrWhiteSpace(l.Name)), LabelKey);
        Genres = BySpelling(genreGroups)
            .ToDictionary(m => m.SpellingId, m => new GenreDto { Id = m.Merged.Id, Name = m.Merged.Name });
        Labels = BySpelling(labelGroups)
            .ToDictionary(m => m.SpellingId, m => new LabelDto { Id = m.Merged.Id, Name = m.Merged.Name });
        GenreSpellings = genreGroups.ToDictionary(g => g.Id, g => g.Spellings);
        LabelSpellings = labelGroups.ToDictionary(g => g.Id, g => g.Spellings);
    }

    private sealed record Merged(Guid Id, string Name, IReadOnlyList<Guid> Spellings);

    private sealed record MergedSpelling(Guid SpellingId, Merged Merged);

    private static IEnumerable<MergedSpelling> BySpelling(IEnumerable<Merged> groups) =>
        groups.SelectMany(g => g.Spellings.Select(id => new MergedSpelling(id, g)));

    /// <summary>
    /// The name most tracks have, a tie to the first in ordinal order. The id of the oldest spelling (then the
    /// smallest id), so it stays when another spelling becomes the most used.
    /// </summary>
    private static List<Merged> Group(IEnumerable<NameSpelling> spellings, Func<string, string> key) => spellings
        .GroupBy(s => key(s.Name))
        .Select(g =>
        {
            var name = g.GroupBy(s => s.Name, StringComparer.Ordinal)
                .OrderByDescending(n => n.Sum(s => s.Tracks))
                .ThenBy(n => n.Key, StringComparer.Ordinal)
                .First().Key;
            var oldest = g.OrderBy(s => s.CreatedAt).ThenBy(s => s.Id).First();
            return new Merged(oldest.Id, name, g.Select(s => s.Id).ToList());
        })
        .ToList();

    /// <summary>
    /// A genre's key: lower case, with only letters, digits and the marks that belong to letters (Thai and Hindi
    /// vowels, accents). Spaces, hyphens and signs don't count, so "Hip Hop", "Hip-Hop" and "hip hop" are one;
    /// "Drum & Bass" and "Drum and Bass" stay two.
    /// </summary>
    public static string GenreKey(string name) => Key(name, c => char.IsLetterOrDigit(c) || IsMark(c));

    /// <summary>
    /// A label's key: lower case, without signs. Spaces and hyphens count, so "Soul:r" and "Soul:R" are one, and "Med
    /// School" and "Med-School" stay two, as do "Hospital Records" and "Hospital Records Limited".
    /// </summary>
    public static string LabelKey(string name) =>
        Key(name, c => c == '-' || !(char.IsPunctuation(c) || char.IsSymbol(c)));

    private static bool IsMark(char c) => CharUnicodeInfo.GetUnicodeCategory(c) is
        UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;

    private static string Key(string name, Func<char, bool> keep)
    {
        var lower = name.Trim().ToLowerInvariant();
        var key = new StringBuilder(lower.Length);
        foreach (var c in lower)
            if (keep(c)) key.Append(c);
        // A name of signs only ("?", "-") is its own genre or label
        return key.Length > 0 ? key.ToString() : lower;
    }

    /// <summary>Reads every genre and label with its number of tracks: two small tables and two counts.</summary>
    public static async Task<MergedNames> Load(CoralDbContext context, CancellationToken cancellationToken = default)
    {
        var genreTracks = await context.Set<TrackGenre>().AsNoTracking()
            .GroupBy(l => l.GenreId)
            .Select(g => new { Id = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Id, g => g.Count, cancellationToken);
        var labelTracks = await context.Tracks.AsNoTracking()
            .Where(t => t.OwnLabelId != null)
            .GroupBy(t => t.OwnLabelId!.Value)
            .Select(g => new { Id = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Id, g => g.Count, cancellationToken);
        var genres = await context.Genres.AsNoTracking()
            .Select(g => new { g.Id, g.Name, g.CreatedAt })
            .ToListAsync(cancellationToken);
        var labels = await context.RecordLabels.AsNoTracking()
            .Select(l => new { l.Id, l.Name, l.CreatedAt })
            .ToListAsync(cancellationToken);
        return new MergedNames(
            genres.Select(g => new NameSpelling(g.Id, g.Name, g.CreatedAt, genreTracks.GetValueOrDefault(g.Id))),
            labels.Select(l => new NameSpelling(l.Id, l.Name, l.CreatedAt, labelTracks.GetValueOrDefault(l.Id))));
    }
}

/// <summary>
/// The merged names, kept for a short time: every album answer needs them. A scan empties it when its tracks are saved,
/// as it does the Tracks list (<see cref="TrackListCache"/>), and anything else shows within <see cref="KeepFor"/>.
/// </summary>
public sealed class MergedNamesCache(TimeProvider? clock = null)
{
    private readonly TimeProvider _time = clock ?? TimeProvider.System;

    public static readonly TimeSpan KeepFor = TimeSpan.FromSeconds(30);

    private sealed record Kept(MergedNames Names, DateTimeOffset At, long Version);

    private Kept? _kept;
    private long _version;

    /// <summary>
    /// The kept names while they are new enough, else names read now and kept. Also read now when the kept ones don't
    /// know one of these ids: a data migration or an admin made it after they were read.
    /// </summary>
    public async Task<MergedNames> Get(CoralDbContext context, IEnumerable<Guid>? genreIds = null,
        IEnumerable<Guid>? labelIds = null, CancellationToken cancellationToken = default)
    {
        var version = Interlocked.Read(ref _version);
        if (Volatile.Read(ref _kept) is { } k && k.Version == version && _time.GetUtcNow() - k.At < KeepFor
            && k.Names.Knows(genreIds ?? [], labelIds ?? []))
            return k.Names;
        var names = await MergedNames.Load(context, cancellationToken);
        // A Clear while they loaded leaves them out of date: the version doesn't match, so the next call reads again
        Volatile.Write(ref _kept, new Kept(names, _time.GetUtcNow(), version));
        return names;
    }

    public void Clear()
    {
        Interlocked.Increment(ref _version);
        Volatile.Write(ref _kept, null);
    }
}
