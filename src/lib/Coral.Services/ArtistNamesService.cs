using System.Text;
using Coral.Database;
using Coral.Database.Models;
using Coral.Dto.Models;
using Coral.Services.ChannelWrappers;
using Coral.Services.Indexer;
using Diacritics.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Coral.Services;

/// <summary>How an artist-name change went.</summary>
public enum ArtistNamesOutcome
{
    Done,
    /// <summary>An artist or rule doesn't exist.</summary>
    NotFound,
    /// <summary>The request can't be done as asked (see the error).</summary>
    Invalid,
    /// <summary>A never-split name no track's artist tag contains.</summary>
    NoMatchingTags,
}

/// <summary>The result of a change: the rule made, the artist it credits, or why nothing changed.</summary>
public record ArtistNamesResult(ArtistNamesOutcome Outcome, Guid RuleId = default, ArtistListItemDto? Artist = null, string? Error = null,
    MergePreviewDto? Preview = null)
{
    public static ArtistNamesResult Fail(ArtistNamesOutcome outcome, string error) => new(outcome, Error: error);
}

/// <summary>
/// Artist merges and never-split names, chosen by an admin (W19). Suggestions come from the library; nothing changes
/// until the admin chooses. A rule is applied by every scan (<see cref="ArtistNameRules"/>), so it survives rescans;
/// making or undoing one re-credits the affected tracks from their stored artist tags. Music files are never changed.
/// </summary>
public interface IArtistNamesService
{
    Task<ArtistNameSuggestionsDto> GetSuggestions();
    Task<List<ArtistSpellingGroupDto>> GetSpellingGroups();
    Task<List<ArtistCoCreditDto>> GetCoCredits();

    /// <summary>
    /// Stops suggesting a spelling group or a name credited together. Returns the rule's id (the same one when it's
    /// already kept apart), or null for an unknown id format.
    /// </summary>
    Task<Guid?> KeepApart(string suggestionId);

    /// <summary>Undoes Keep apart: the suggestion comes back. False when no such rule exists.</summary>
    Task<bool> UndoKeepApart(Guid ruleId);

    Task<ArtistNamesResult> Merge(Guid keepId, IReadOnlyCollection<Guid> mergeIds);

    /// <summary>What <see cref="Merge"/> would change, without saving anything (the same checks and failures).</summary>
    Task<ArtistNamesResult> PreviewMerge(Guid keepId, IReadOnlyCollection<Guid> mergeIds);
    Task<ArtistNamesResult> NeverSplit(string name, IReadOnlyCollection<Guid> mergeIds);

    /// <summary>Merges, never-split names and kept-apart suggestions, newest first.</summary>
    Task<List<ArtistNameRuleDto>> GetRules();

    /// <summary>
    /// Undoes a merge or never-split name exactly: the merged-away artists come back with their ids and favourites,
    /// and the tracks are credited from their tags again. False when no such rule of that kind exists.
    /// </summary>
    Task<bool> Undo(Guid ruleId, ArtistNameRuleKind kind);

    /// <summary>The artist an id stands for now: itself, or the artist it was merged into. Null when neither.</summary>
    Task<Guid?> ResolveArtistId(Guid artistId);
}

public class ArtistNamesService : IArtistNamesService
{
    /// <summary>A name split from fewer tracks than this isn't suggested as credited together.</summary>
    public const int MinSharedTracks = 5;

    /// <summary>A tag split into more names than this is a list of collaborators, not a duo or group.</summary>
    public const int MaxNamesTogether = 3;

    private const string SpellingPrefix = "spelling:";
    private const string TogetherPrefix = "together:";

    private readonly CoralDbContext _context;
    private readonly IArtistListService _artistList;
    private readonly IScanChannel _scanChannel;
    private readonly ILogger<ArtistNamesService> _logger;

    public ArtistNamesService(CoralDbContext context, IArtistListService artistList, IScanChannel scanChannel,
        ILogger<ArtistNamesService> logger)
    {
        _context = context;
        _artistList = artistList;
        _scanChannel = scanChannel;
        _logger = logger;
    }

    public async Task<ArtistNameSuggestionsDto> GetSuggestions()
    {
        var spellings = await GetSpellingGroups();
        var together = await GetCoCredits();
        return new ArtistNameSuggestionsDto(spellings.Count + together.Count, spellings, together);
    }

    /// <summary>
    /// The key spellings of one name share: lower case, no accents, "and" as "&amp;", no leading "the", letters,
    /// digits and "&amp;" only. "DJ Marky", "Dj Marky" and "D.J. Marky" share "djmarky".
    /// </summary>
    internal static string SpellingKey(string name)
    {
        var text = name.ToLowerInvariant().RemoveDiacritics().Trim();
        text = text.Replace(" and ", " & ");
        if (text.StartsWith("the "))
            text = text[4..];
        var key = new StringBuilder(text.Length);
        foreach (var c in text.Where(c => char.IsLetterOrDigit(c) || c == '&'))
            key.Append(c);
        return key.ToString();
    }

    /// <summary>The credited names a spelling key ("spelling:djmarky") stands for, in name order.</summary>
    private static List<string> SpellingNames(string key, IEnumerable<(Guid Id, string Name)> credited)
    {
        var spelling = key[SpellingPrefix.Length..];
        return credited.Where(a => SpellingKey(a.Name) == spelling).Select(a => a.Name)
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
    }

    private async Task<HashSet<string>> Dismissed() =>
        (await _context.ArtistSuggestionDismissals.Select(d => d.Key).ToListAsync()).ToHashSet(StringComparer.Ordinal);

    /// <summary>The artists lists show: credited somewhere, and not "Various Artists".</summary>
    private async Task<List<(Guid Id, string Name)>> CreditedArtists()
    {
        var various = AlbumIdentity.VariousArtists.ToLowerInvariant();
        return (await _context.Artists
                .Where(a => a.Roles.Any(r => r.Tracks.Any() || r.Albums.Any()) && a.Name.ToLower() != various)
                .Select(a => new { a.Id, a.Name })
                .ToListAsync())
            .Select(a => (a.Id, a.Name))
            .ToList();
    }

    public async Task<List<ArtistSpellingGroupDto>> GetSpellingGroups()
    {
        var dismissed = await Dismissed();
        var groups = (await CreditedArtists())
            .GroupBy(a => SpellingKey(a.Name))
            .Where(g => g.Key.Length > 0 && g.Count() > 1 && !dismissed.Contains(SpellingPrefix + g.Key))
            .ToList();

        var result = new List<ArtistSpellingGroupDto>();
        foreach (var group in groups)
        {
            var ids = group.Select(a => a.Id).ToList();
            var artists = (await _artistList.GetArtistsByIds(ids))
                .OrderByDescending(a => a.ReleaseCount).ThenBy(a => a.Name, StringComparer.Ordinal)
                .ToList();
            var releases = await _context.ArtistsWithRoles
                .Where(r => ids.Contains(r.ArtistId))
                .SelectMany(r => r.Albums.Select(al => al.Id))
                .Distinct()
                .CountAsync();
            result.Add(new ArtistSpellingGroupDto(SpellingPrefix + group.Key, artists, releases));
        }

        return result.OrderByDescending(g => g.ReleaseCount).ThenBy(g => g.Id, StringComparer.Ordinal).ToList();
    }

    public async Task<List<ArtistCoCreditDto>> GetCoCredits()
    {
        var dismissed = await Dismissed();
        var rules = await ArtistNameRules.Load(_context);
        var tags = await _context.Tracks.Where(t => t.ArtistTag != null).Select(t => t.ArtistTag!).ToListAsync();

        // Tag main parts ("Pola & Bryson" of "Pola & Bryson feat. X") the indexer splits into 2 to 3 artists
        var together = new Dictionary<string, (Dictionary<string, int> Spellings, int Tracks, List<string> Names)>(
            StringComparer.OrdinalIgnoreCase);
        foreach (var tag in tags)
        {
            var main = ArtistCredits.MainPart(tag);
            if (main.Length == 0)
                continue;
            if (!together.TryGetValue(main, out var entry))
            {
                var names = ArtistCredits.SplitNames(main, rules);
                if (names.Count is < 2 or > MaxNamesTogether)
                    continue;
                entry = (new Dictionary<string, int>(StringComparer.Ordinal), 0, names);
            }

            entry.Spellings[main] = entry.Spellings.GetValueOrDefault(main) + 1;
            together[main] = entry with { Tracks = entry.Tracks + 1 };
        }

        var artists = await CreditedArtists();
        var idByName = artists.GroupBy(a => a.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Id);
        var candidates = together
            .Where(t => t.Value.Tracks >= MinSharedTracks && !dismissed.Contains(TogetherPrefix + t.Key.ToLowerInvariant()))
            .Select(t => new
            {
                Name = t.Value.Spellings.OrderByDescending(s => s.Value).ThenBy(s => s.Key, StringComparer.Ordinal).First().Key,
                t.Value.Tracks,
                t.Value.Names,
            })
            .OrderByDescending(t => t.Tracks).ThenBy(t => t.Name, StringComparer.Ordinal)
            .ToList();

        // Another spelling of the same name that is one artist today ("Pola and Bryson")
        var bySpelling = artists.ToLookup(a => SpellingKey(a.Name));
        var otherIds = new Dictionary<string, Guid>();
        foreach (var candidate in candidates)
        {
            var other = bySpelling[SpellingKey(candidate.Name)]
                .Where(a => !string.Equals(a.Name, candidate.Name, StringComparison.OrdinalIgnoreCase))
                .Select(a => (Guid?)a.Id)
                .FirstOrDefault();
            if (other is { } id)
                otherIds[candidate.Name] = id;
        }

        var splitIds = candidates.ToDictionary(
            c => c.Name, c => c.Names.Where(idByName.ContainsKey).Select(n => idByName[n]).ToList());
        // One lookup for every artist the suggestions show
        var items = (await _artistList.GetArtistsByIds(
                otherIds.Values.Concat(splitIds.Values.SelectMany(ids => ids)).Distinct().ToList()))
            .ToDictionary(a => a.Id);
        return candidates.Select(c => new ArtistCoCreditDto(
                TogetherPrefix + c.Name.ToLowerInvariant(),
                c.Name,
                c.Tracks,
                splitIds[c.Name],
                splitIds[c.Name].Where(items.ContainsKey).Select(id => items[id]).ToList(),
                otherIds.TryGetValue(c.Name, out var otherId) ? items.GetValueOrDefault(otherId) : null))
            .ToList();
    }

    public async Task<Guid?> KeepApart(string suggestionId)
    {
        var key = suggestionId.Trim();
        if (!(key.StartsWith(SpellingPrefix) || key.StartsWith(TogetherPrefix)) || key.EndsWith(':'))
            return null;
        var existing = await _context.ArtistSuggestionDismissals
            .Where(d => d.Key == key).Select(d => (Guid?)d.Id).FirstOrDefaultAsync();
        if (existing != null)
            return existing;

        // The names, for the Done list: a dismissed suggestion isn't computed again
        string? name = null;
        List<string> otherNames = [];
        if (key.StartsWith(SpellingPrefix))
        {
            if ((await GetSpellingGroups()).FirstOrDefault(g => g.Id == key) is { } group)
            {
                name = group.Artists[0].Name;
                otherNames = group.Artists.Skip(1).Select(a => a.Name).ToList();
            }
            else if (SpellingNames(key, await CreditedArtists()) is [var first, .. var rest] && rest.Count > 0)
            {
                // Not among the suggestions right now: the names come from the artists themselves
                name = first;
                otherNames = rest;
            }
            else
            {
                // Fewer than two credited spellings (merged, or gone): nothing to keep apart
                return null;
            }
        }
        else if ((await GetCoCredits()).FirstOrDefault(c => c.Id == key) is { } together)
        {
            name = together.Name;
            otherNames = together.Artists.Select(a => a.Name).ToList();
        }

        var dismissal = new ArtistSuggestionDismissal
        {
            Id = Guid.NewGuid(), Key = key, Name = name, OtherNames = otherNames,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
        };
        _context.ArtistSuggestionDismissals.Add(dismissal);
        await _context.SaveChangesAsync();
        return dismissal.Id;
    }

    public async Task<ArtistNamesResult> PreviewMerge(Guid keepId, IReadOnlyCollection<Guid> mergeIds)
    {
        var ids = mergeIds.Where(id => id != keepId).Distinct().ToList();
        if (ids.Count == 0)
            return ArtistNamesResult.Fail(ArtistNamesOutcome.Invalid, "Choose at least one other artist to merge.");
        var names = await _context.Artists.AsNoTracking()
            .Where(a => a.Id == keepId || ids.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, a => a.Name);
        if (!names.ContainsKey(keepId) || names.Count != ids.Count + 1)
            return ArtistNamesResult.Fail(ArtistNamesOutcome.NotFound, "Artist not found.");
        if (names.Values.Any(n => string.Equals(n, AlbumIdentity.VariousArtists, StringComparison.OrdinalIgnoreCase)))
            return ArtistNamesResult.Fail(ArtistNamesOutcome.Invalid, "Various Artists can't be merged.");

        // Releases as the artist list counts them: albums crediting the artist in any role
        var chosen = names.Keys.ToList();
        var releases = await _context.Albums.AsNoTracking()
            .Where(al => al.ArtistLinks.Any(l => chosen.Contains(l.ArtistWithRole.ArtistId)))
            .Select(al => new
            {
                al.Id,
                al.Name,
                al.Type,
                al.ReleaseYear,
                al.ReleaseDate,
                TrackCount = al.Tracks.Count,
                Credited = al.ArtistLinks.Where(l => chosen.Contains(l.ArtistWithRole.ArtistId))
                    .Select(l => l.ArtistWithRole.ArtistId).ToList(),
            })
            .ToListAsync();

        var items = releases
            // Newest first: by year (the date's, which a date that can't exist still has), the full dates first
            .OrderByDescending(r => r.ReleaseYear > 0 ? r.ReleaseYear : r.ReleaseDate != null ? int.Parse(r.ReleaseDate[..4]) : null)
            .ThenByDescending(r => r.ReleaseDate?.Length)
            .ThenByDescending(r => r.ReleaseDate, StringComparer.Ordinal)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .Select(r =>
            {
                var merged = r.Credited.FirstOrDefault(ids.Contains);
                var current = merged != Guid.Empty ? names[merged] : names[keepId];
                return new MergePreviewReleaseDto(r.Id, r.Name, r.Type, r.ReleaseYear, r.TrackCount, current,
                    merged != Guid.Empty);
            })
            .ToList();
        return new ArtistNamesResult(ArtistNamesOutcome.Done,
            Preview: new MergePreviewDto(names[keepId], items.Count(r => r.Changes), items.Count, items));
    }

    public async Task<bool> UndoKeepApart(Guid ruleId) =>
        await _context.ArtistSuggestionDismissals.Where(d => d.Id == ruleId).ExecuteDeleteAsync() > 0;

    public async Task<ArtistNamesResult> Merge(Guid keepId, IReadOnlyCollection<Guid> mergeIds)
    {
        var ids = mergeIds.Where(id => id != keepId).Distinct().ToList();
        if (ids.Count == 0)
            return ArtistNamesResult.Fail(ArtistNamesOutcome.Invalid, "Choose at least one other artist to merge.");

        var artists = await _context.Artists.AsNoTracking()
            .Where(a => a.Id == keepId || ids.Contains(a.Id))
            .Select(a => new { a.Id, a.Name })
            .ToListAsync();
        var kept = artists.SingleOrDefault(a => a.Id == keepId);
        if (kept == null || artists.Count != ids.Count + 1)
            return ArtistNamesResult.Fail(ArtistNamesOutcome.NotFound, "Artist not found.");
        if (artists.Any(a => string.Equals(a.Name, AlbumIdentity.VariousArtists, StringComparison.OrdinalIgnoreCase)))
            return ArtistNamesResult.Fail(ArtistNamesOutcome.Invalid, "Various Artists can't be merged.");

        var favorites = await FavoritedBy(artists.Select(a => a.Id));
        var rule = new ArtistNameRule
        {
            Id = Guid.NewGuid(),
            Kind = ArtistNameRuleKind.Merge,
            Name = kept.Name,
            ArtistId = kept.Id,
            ArtistFavoritedBy = favorites[kept.Id],
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
            Entries = artists.Where(a => a.Id != keepId).Select(a => new ArtistNameRuleEntry
            {
                Id = Guid.NewGuid(), ArtistId = a.Id, Name = a.Name, FavoritedBy = favorites[a.Id], Alias = true,
            }).ToList(),
        };

        await using var transaction = await _context.Database.BeginTransactionAsync();
        var tracks = await TracksCrediting(ids);
        _context.ArtistNameRules.Add(rule);
        await _context.SaveChangesAsync();

        await Recredit(tracks);
        await MoveFavorites(ids, kept.Id);
        await Finish([kept.Name]);
        var regroup = await UnknownAlbumsToRegroup();
        await transaction.CommitAsync();
        await QueueRegroups(regroup);

        _logger.LogInformation("Merged {Merged} into {Artist} ({Tracks} tracks)",
            string.Join(", ", rule.Entries.Select(e => e.Name)), kept.Name, tracks.Count);
        return new ArtistNamesResult(ArtistNamesOutcome.Done, rule.Id, await ListItem(kept.Id));
    }

    public async Task<ArtistNamesResult> NeverSplit(string name, IReadOnlyCollection<Guid> mergeIds)
    {
        name = name.Trim();
        if (name.Length == 0)
            return ArtistNamesResult.Fail(ArtistNamesOutcome.Invalid, "Enter a name.");
        if (await _context.ArtistNameRules.AnyAsync(r => r.Kind == ArtistNameRuleKind.NoSplit && r.Name.ToLower() == name.ToLower()))
            return ArtistNamesResult.Fail(ArtistNamesOutcome.Invalid, $"“{name}” is already one artist.");

        var ids = mergeIds.Distinct().ToList();
        var merged = await _context.Artists.AsNoTracking()
            .Where(a => ids.Contains(a.Id))
            .Select(a => new { a.Id, a.Name })
            .ToListAsync();
        if (merged.Count != ids.Count)
            return ArtistNamesResult.Fail(ArtistNamesOutcome.NotFound, "Artist not found.");

        // Tracks whose artist tag (or title, for featured artists and remixers) has the name as a whole credit
        var lower = name.ToLowerInvariant();
        var candidates = await _context.Tracks
            .Where(t => (t.ArtistTag != null && t.ArtistTag.ToLower().Contains(lower)) || t.Title.ToLower().Contains(lower))
            .Select(t => new { t.Id, t.ArtistTag, t.Title })
            .ToListAsync();
        var inTags = candidates.Where(t => t.ArtistTag != null && ArtistCredits.FindWhole(t.ArtistTag, name) >= 0).ToList();
        if (inTags.Count == 0)
            return ArtistNamesResult.Fail(ArtistNamesOutcome.NoMatchingTags, $"No tracks have an artist tag containing “{name}”.");

        var existing = await _context.Artists.AsNoTracking()
            .Where(a => a.Name == name)
            .Select(a => new { a.Id })
            .FirstOrDefaultAsync();
        // The separate artists the name was split into keep their solo tracks; kept here so Split again restores them
        var partNames = ArtistCredits.SplitNames(name);
        var parts = await _context.Artists.AsNoTracking()
            .Where(a => partNames.Contains(a.Name) && a.Name != name && !ids.Contains(a.Id))
            .Select(a => new { a.Id, a.Name })
            .ToListAsync();
        var favorites = await FavoritedBy(merged.Select(a => a.Id).Concat(parts.Select(a => a.Id))
            .Concat(existing == null ? [] : [existing.Id]));

        var rule = new ArtistNameRule
        {
            Id = Guid.NewGuid(),
            Kind = ArtistNameRuleKind.NoSplit,
            Name = name,
            ArtistId = existing?.Id ?? Guid.NewGuid(),
            ArtistFavoritedBy = existing == null ? [] : favorites[existing.Id],
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
            Entries = merged.Where(a => a.Name != name)
                .Select(a => new ArtistNameRuleEntry
                {
                    Id = Guid.NewGuid(), ArtistId = a.Id, Name = a.Name, FavoritedBy = favorites[a.Id], Alias = true,
                })
                .Concat(parts.Select(a => new ArtistNameRuleEntry
                {
                    Id = Guid.NewGuid(), ArtistId = a.Id, Name = a.Name, FavoritedBy = favorites[a.Id], Alias = false,
                }))
                .ToList(),
        };

        await using var transaction = await _context.Database.BeginTransactionAsync();
        var tracks = candidates.Select(t => t.Id).Concat(await TracksCrediting(ids)).Distinct().ToList();
        _context.ArtistNameRules.Add(rule);
        if (existing == null)
            _context.Artists.Add(NewArtist(rule.ArtistId, name));
        await _context.SaveChangesAsync();

        await Recredit(tracks);
        var mergedIds = merged.Where(a => a.Name != name).Select(a => a.Id).ToList();
        await MoveFavorites(mergedIds, rule.ArtistId);
        await Finish([name]);
        var regroup = await UnknownAlbumsToRegroup();
        await transaction.CommitAsync();
        await QueueRegroups(regroup);

        _logger.LogInformation("{Name} is one artist from now on ({Tracks} tracks)", name, inTags.Count);
        return new ArtistNamesResult(ArtistNamesOutcome.Done, rule.Id, await ListItem(rule.ArtistId));
    }

    public async Task<List<ArtistNameRuleDto>> GetRules()
    {
        var rules = await _context.ArtistNameRules.AsNoTracking()
            .Include(r => r.Entries)
            .ToListAsync();
        var result = new List<ArtistNameRuleDto>();
        foreach (var rule in rules.OrderByDescending(r => r.CreatedAt))
        {
            result.Add(new ArtistNameRuleDto(
                rule.Id,
                rule.Kind,
                await ResolveArtistId(rule.ArtistId) ?? rule.ArtistId,
                rule.Name,
                rule.Entries.Where(e => e.Alias).Select(e => e.Name).Order(StringComparer.Ordinal).ToList(),
                DateTime.SpecifyKind(rule.CreatedAt, DateTimeKind.Utc)));
        }

        var keptApart = await _context.ArtistSuggestionDismissals.AsNoTracking().ToListAsync();
        // A kept-apart group has at least two names; a row without the others (kept apart before names were stored,
        // or while the group wasn't suggested) takes them from today's artists, so it never shows a bare key
        var credited = keptApart.Any(d => d.OtherNames.Count == 0 && d.Key.StartsWith(SpellingPrefix))
            ? await CreditedArtists()
            : [];
        result.AddRange(keptApart.Select(d =>
        {
            var (name, others) = (d.Name, d.OtherNames);
            if (others.Count == 0 && d.Key.StartsWith(SpellingPrefix)
                && SpellingNames(d.Key, credited) is [var first, .. var rest])
                (name, others) = (first, rest);
            return new ArtistNameRuleDto(
                d.Id,
                ArtistNameRuleKind.KeptApart,
                null,
                name ?? d.Key[(d.Key.IndexOf(':') + 1)..],
                others,
                DateTime.SpecifyKind(d.CreatedAt, DateTimeKind.Utc));
        }));
        return result.OrderByDescending(r => r.CreatedAt).ToList();
    }

    public async Task<bool> Undo(Guid ruleId, ArtistNameRuleKind kind)
    {
        var rule = await _context.ArtistNameRules.Include(r => r.Entries)
            .FirstOrDefaultAsync(r => r.Id == ruleId && r.Kind == kind);
        if (rule == null)
            return false;

        await using var transaction = await _context.Database.BeginTransactionAsync();
        // The rule's artist under its name now (its id if it was merged on into another artist since)
        var artistId = await _context.Artists.Where(a => a.Name == rule.Name).Select(a => (Guid?)a.Id).FirstOrDefaultAsync();
        var tracks = artistId is { } id ? await TracksCrediting([id]) : [];
        var users = (await _context.Users.Select(u => u.Id).ToListAsync()).ToHashSet();

        // The replaced artists come back first, with their ids, so re-crediting finds them by name
        foreach (var entry in rule.Entries)
        {
            var current = await _context.Artists.Where(a => a.Name == entry.Name).Select(a => (Guid?)a.Id).FirstOrDefaultAsync();
            if (current == null)
            {
                var idFree = !await _context.Artists.AnyAsync(a => a.Id == entry.ArtistId);
                current = idFree ? entry.ArtistId : Guid.NewGuid();
                _context.Artists.Add(NewArtist(current.Value, entry.Name));
            }

            // Each user's favourite comes back (users deleted since are left out)
            var has = await AllFavorites.Where(f => f.ArtistId == current).Select(f => f.UserId).ToListAsync();
            foreach (var user in entry.FavoritedBy.Where(users.Contains).Except(has))
                _context.FavoriteArtists.Add(NewFavorite(current.Value, user));
        }

        // A favourite the kept artist got only from the merge goes again
        if (artistId is { } kept && rule.Kind == ArtistNameRuleKind.Merge)
        {
            var gained = rule.Entries.SelectMany(e => e.FavoritedBy).Distinct().Except(rule.ArtistFavoritedBy).ToList();
            if (gained.Count > 0)
                await AllFavorites.Where(f => f.ArtistId == kept && gained.Contains(f.UserId)).ExecuteDeleteAsync();
        }

        _context.ArtistNameRules.Remove(rule);
        await _context.SaveChangesAsync();
        await Recredit(tracks);
        await Finish([rule.Name]);
        var regroup = await UnknownAlbumsToRegroup();
        await transaction.CommitAsync();
        await QueueRegroups(regroup);

        _logger.LogInformation("Undid the {Kind} rule for {Name} ({Tracks} tracks)", rule.Kind, rule.Name, tracks.Count);
        return true;
    }

    public async Task<Guid?> ResolveArtistId(Guid artistId)
    {
        for (var hops = 0; hops < 16; hops++)
        {
            if (await _context.Artists.AnyAsync(a => a.Id == artistId))
                return artistId;
            var next = await _context.ArtistNameRuleEntries
                .Where(e => e.ArtistId == artistId && e.Alias)
                .Select(e => (Guid?)e.Rule.ArtistId)
                .FirstOrDefaultAsync();
            if (next == null)
                return null;
            artistId = next.Value;
        }

        return null;
    }

    private Task<List<Guid>> TracksCrediting(List<Guid> artistIds) =>
        _context.Set<TrackArtist>()
            .Where(l => artistIds.Contains(l.ArtistWithRole.ArtistId))
            .Select(l => l.TracksId)
            .Distinct()
            .ToListAsync();

    /// <summary>Credits these tracks from their stored artist tag and title, with the rules as they are now.</summary>
    private async Task Recredit(List<Guid> trackIds)
    {
        var rules = await ArtistNameRules.Load(_context);
        var artistsByName = (await _context.Artists.Select(a => new { a.Name, a.Id }).ToListAsync())
            .GroupBy(a => a.Name, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.Ordinal);
        var roles = (await _context.ArtistsWithRoles.Select(r => new { r.ArtistId, r.Role, r.Id }).ToListAsync())
            .GroupBy(r => (r.ArtistId, r.Role))
            .ToDictionary(g => g.Key, g => g.First().Id);

        foreach (var chunk in trackIds.Chunk(500))
        {
            // A track read before tags were stored keeps its credits; a rescan credits it
            var tracks = await _context.Tracks
                .Where(t => chunk.Contains(t.Id) && t.ArtistTag != null)
                .Select(t => new { t.Id, t.ArtistTag, t.Title })
                .ToListAsync();
            var ids = tracks.Select(t => t.Id).ToList();
            await _context.Set<TrackArtist>().Where(l => ids.Contains(l.TracksId)).ExecuteDeleteAsync();

            foreach (var track in tracks)
            {
                var credits = ArtistCredits.Parse(track.ArtistTag, track.Title, rules);
                for (var i = 0; i < credits.Count; i++)
                {
                    if (!artistsByName.TryGetValue(credits[i].Name, out var artistId))
                    {
                        artistId = Guid.NewGuid();
                        _context.Artists.Add(NewArtist(artistId, credits[i].Name));
                        artistsByName[credits[i].Name] = artistId;
                    }

                    if (!roles.TryGetValue((artistId, credits[i].Role), out var roleId))
                    {
                        roleId = Guid.NewGuid();
                        _context.ArtistsWithRoles.Add(new ArtistWithRole
                        {
                            Id = roleId, ArtistId = artistId, Role = credits[i].Role,
                            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
                        });
                        roles[(artistId, credits[i].Role)] = roleId;
                    }

                    _context.Set<TrackArtist>().Add(new TrackArtist { TracksId = track.Id, ArtistsId = roleId, AppearanceOrder = i });
                }
            }

            await _context.SaveChangesAsync();
            _context.ChangeTracker.Clear();
        }
    }

    /// <summary>Album credits follow the tracks; artists left without credits go; search finds merged spellings.</summary>
    private async Task Finish(IEnumerable<string> artistNames)
    {
        await AlbumCredits.Refresh(_context);
        await _context.ArtistsWithRoles.Where(r => !r.Tracks.Any() && !r.Albums.Any()).ExecuteDeleteAsync();
        await AllFavorites
            .Where(f => !_context.ArtistsWithRoles.Any(r => r.ArtistId == f.ArtistId))
            .ExecuteDeleteAsync();
        await _context.Artists.Where(a => !_context.ArtistsWithRoles.Any(r => r.ArtistId == a.Id)).ExecuteDeleteAsync();

        var rules = await ArtistNameRules.Load(_context);
        foreach (var name in artistNames)
        {
            var spellings = rules.Aliases.Where(a => rules.Resolve(a.Key) == name).Select(a => a.Key);
            var searchText = SearchText([name, .. spellings]);
            await _context.Artists.Where(a => a.Name == name)
                .ExecuteUpdateAsync(set => set.SetProperty(a => a.SearchText, searchText));
        }
    }

    /// <summary>
    /// The music folders where a track's Unknown Album (one for each artist) has another artist by the rules as they are
    /// now. Marked in the rule's transaction, so a stop before the regroup ran leaves it for the next start.
    /// </summary>
    private async Task<List<MusicLibrary>> UnknownAlbumsToRegroup()
    {
        var rules = await ArtistNameRules.Load(_context);
        var tracks = await _context.Tracks
            .Where(t => t.OwnGroupKey != null && t.OwnGroupKey.StartsWith(UnknownAlbum.KeyPrefix))
            .Select(t => new { t.AudioFile.LibraryId, t.OwnGroupKey, t.OwnAlbumArtistTag, t.ArtistTag })
            .Distinct()
            .ToListAsync();
        var changed = tracks
            .Where(t => UnknownAlbum.GroupKey(UnknownAlbum.Artist(t.OwnAlbumArtistTag, t.ArtistTag, rules)) != t.OwnGroupKey)
            .ToList();
        var libraryIds = changed.Select(t => t.LibraryId).Distinct().ToList();
        // Only the folders of these files are read again
        var keys = changed.Select(t => t.OwnGroupKey).Distinct().ToList();
        await _context.Tracks.Where(t => keys.Contains(t.OwnGroupKey))
            .ExecuteUpdateAsync(set => set.SetProperty(t => t.GroupedBy, (AlbumsWithoutName?)null));
        await _context.MusicLibraries.Where(l => libraryIds.Contains(l.Id))
            .ExecuteUpdateAsync(set => set.SetProperty(l => l.AlbumNamesPending, true));
        return await _context.MusicLibraries.AsNoTracking().Where(l => libraryIds.Contains(l.Id)).ToListAsync();
    }

    private async Task QueueRegroups(List<MusicLibrary> libraries)
    {
        foreach (var library in libraries)
            await _scanChannel.Queue(new ScanJob(library, ScanType.Regroup, RequestId: Guid.NewGuid()));
    }

    private static string SearchText(IEnumerable<string> names)
    {
        var original = string.Join(' ', names).ToLowerInvariant();
        var normalized = original.RemoveDiacritics();
        return original == normalized ? original : $"{original} {normalized}";
    }

    private static Artist NewArtist(Guid id, string name) => new()
    {
        Id = id, Name = name, SearchText = SearchText([name]), CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
    };

    private static FavoriteArtist NewFavorite(Guid artistId, Guid userId) => new()
    {
        Id = Guid.NewGuid(), ArtistId = artistId, UserId = userId, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
    };

    /// <summary>Every user's artist favourites: rules apply to everyone, not just the admin making them.</summary>
    private IQueryable<FavoriteArtist> AllFavorites => _context.FavoriteArtists.IgnoreQueryFilters();

    /// <summary>The users whose favourite each artist is.</summary>
    private async Task<Dictionary<Guid, List<Guid>>> FavoritedBy(IEnumerable<Guid> artistIds)
    {
        var ids = artistIds.Distinct().ToList();
        var rows = await AllFavorites.Where(f => ids.Contains(f.ArtistId)).Select(f => new { f.ArtistId, f.UserId }).ToListAsync();
        return ids.ToDictionary(id => id, id => rows.Where(r => r.ArtistId == id).Select(r => r.UserId).ToList());
    }

    /// <summary>
    /// Each user who favourited any of the replaced artists gets a favourite of the artist they're credited as now;
    /// the replaced artists' favourites go.
    /// </summary>
    private async Task MoveFavorites(IReadOnlyCollection<Guid> fromIds, Guid toId)
    {
        var users = await AllFavorites.Where(f => fromIds.Contains(f.ArtistId)).Select(f => f.UserId).Distinct().ToListAsync();
        var have = await AllFavorites.Where(f => f.ArtistId == toId).Select(f => f.UserId).ToListAsync();
        foreach (var user in users.Except(have))
            _context.FavoriteArtists.Add(NewFavorite(toId, user));
        await AllFavorites.Where(f => fromIds.Contains(f.ArtistId)).ExecuteDeleteAsync();
        await _context.SaveChangesAsync();
    }

    private async Task<ArtistListItemDto?> ListItem(Guid artistId) =>
        (await _artistList.GetArtistsByIds([artistId])).SingleOrDefault();
}
