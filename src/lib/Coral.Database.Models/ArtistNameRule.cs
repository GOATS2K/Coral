namespace Coral.Database.Models;

/// <summary>What an <see cref="ArtistNameRule"/> does.</summary>
public enum ArtistNameRuleKind
{
    /// <summary>Other spellings are credited as the kept artist.</summary>
    Merge,
    /// <summary>A name such as "Pola &amp; Bryson" is never split into separate artists.</summary>
    NoSplit,
    /// <summary>
    /// Only in the Done list: a suggestion kept apart (stored as an <see cref="ArtistSuggestionDismissal"/>, not a rule).
    /// </summary>
    KeptApart,
}

/// <summary>
/// An admin's choice about artist names (W19). The indexer applies every rule on each scan, so rules survive rescans,
/// and removing one re-credits the tracks from their stored tags. Music files are never changed.
/// </summary>
public class ArtistNameRule : BaseTable
{
    public ArtistNameRuleKind Kind { get; set; }

    /// <summary>The kept artist's name (Merge) or the name never split (NoSplit).</summary>
    public string Name { get; set; } = null!;

    /// <summary>The artist the rule credits: the kept artist, or the never-split artist.</summary>
    public Guid ArtistId { get; set; }

    /// <summary>The users whose favourite that artist was before the rule, so undoing a merge restores it exactly.</summary>
    public List<Guid> ArtistFavoritedBy { get; set; } = [];

    public List<ArtistNameRuleEntry> Entries { get; set; } = null!;
}

/// <summary>An artist a rule replaced, kept so undoing the rule restores it with the same id and favourite.</summary>
public class ArtistNameRuleEntry
{
    public Guid Id { get; set; }
    public Guid RuleId { get; set; }
    public ArtistNameRule Rule { get; set; } = null!;

    public Guid ArtistId { get; set; }
    public string Name { get; set; } = null!;
    /// <summary>The users whose favourite the artist was.</summary>
    public List<Guid> FavoritedBy { get; set; } = [];

    /// <summary>
    /// True: a spelling now credited as the rule's name ("Dj Marky" for DJ Marky). False: an artist a never-split
    /// name used to be split into (Pola, Bryson), which keeps its other credits.
    /// </summary>
    public bool Alias { get; set; }
}

/// <summary>A suggestion an admin chose to keep apart (W19 "Keep apart"): no longer suggested.</summary>
public class ArtistSuggestionDismissal : BaseTable
{
    /// <summary>The suggestion's id, such as "spelling:ltside" or "together:pola & bryson".</summary>
    public string Key { get; set; } = null!;

    /// <summary>For the Done list: the spelling group's first name, or the name credited together.</summary>
    public string? Name { get; set; }

    /// <summary>For the Done list: the group's other spellings, or the artists the name is split into.</summary>
    public List<string> OtherNames { get; set; } = [];
}
