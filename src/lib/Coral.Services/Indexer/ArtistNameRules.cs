using Coral.Database;
using Coral.Database.Models;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services.Indexer;

/// <summary>
/// The admin's artist-name rules as the indexer applies them (W19): names never split, longest first, and spellings
/// credited as another artist (exact spelling: "Dj Marky" and "DJ Marky" are different artists until merged).
/// </summary>
public record ArtistNameRules(IReadOnlyList<string> NeverSplit, IReadOnlyDictionary<string, string> Aliases)
{
    public static readonly ArtistNameRules None =
        new([], new Dictionary<string, string>(StringComparer.Ordinal));

    public static async Task<ArtistNameRules> Load(CoralDbContext context, CancellationToken cancellationToken = default)
    {
        var rules = await context.ArtistNameRules.AsNoTracking()
            .Select(r => new { r.Kind, r.Name, Aliases = r.Entries.Where(e => e.Alias).Select(e => e.Name).ToList() })
            .ToListAsync(cancellationToken);
        var neverSplit = rules.Where(r => r.Kind == ArtistNameRuleKind.NoSplit)
            .Select(r => r.Name)
            .OrderByDescending(n => n.Length)
            .ToList();
        var aliases = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var rule in rules)
            foreach (var alias in rule.Aliases.Where(a => a != rule.Name))
                aliases[alias] = rule.Name;
        return new ArtistNameRules(neverSplit, aliases);
    }

    public bool SameAs(ArtistNameRules other) =>
        NeverSplit.SequenceEqual(other.NeverSplit) && Aliases.Count == other.Aliases.Count
        && Aliases.All(a => other.Aliases.TryGetValue(a.Key, out var name) && name == a.Value);

    /// <summary>The name an artist is credited as: through merges, which can chain (A into B, then B into C).</summary>
    public string Resolve(string name)
    {
        for (var hops = 0; hops < 16 && Aliases.TryGetValue(name, out var kept); hops++)
            name = kept;
        return name;
    }
}
