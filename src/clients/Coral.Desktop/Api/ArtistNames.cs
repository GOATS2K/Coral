namespace Coral.Desktop.Api;

// W19 artist merge and never-split names. PROVISIONAL: the shapes the desktop reads, until the backend's endpoints
// land; CoralApi maps the server's DTOs onto these, so only that mapping changes when they do.

/// <summary>An artist as the merge screens show it: name and release count.</summary>
public sealed record NamedArtist(Guid Id, string Name, int ReleaseCount);

/// <summary>Same name, different spelling: the spellings, the one with the most releases first.</summary>
public sealed record SpellingSuggestion(Guid Id, IReadOnlyList<NamedArtist> Artists)
{
    public int Releases => Artists.Sum(a => a.ReleaseCount);
}

/// <summary>
/// Often credited together: a tag the indexer split ("Pola &amp; Bryson") into <see cref="Artists"/>, the tracks they
/// share, and another spelling of the same duo when there is one.
/// </summary>
public sealed record TogetherSuggestion(Guid Id, string Name, int Tracks, IReadOnlyList<NamedArtist> Artists, NamedArtist? OtherSpelling);

public enum ArtistNameRuleKind { Merge, NeverSplit }

/// <summary>Done: a merge (<see cref="Also"/> are the merged-away names) or a never-split name.</summary>
public sealed record ArtistNameRule(Guid Id, ArtistNameRuleKind Kind, string Name, IReadOnlyList<string> Also, DateTimeOffset At);

public sealed record ArtistNames(IReadOnlyList<SpellingSuggestion> Spellings, IReadOnlyList<TogetherSuggestion> Together, IReadOnlyList<ArtistNameRule> Done)
{
    public int Suggestions => Spellings.Count + Together.Count;
}
