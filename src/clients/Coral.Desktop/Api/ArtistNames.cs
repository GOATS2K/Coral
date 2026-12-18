namespace Coral.Desktop.Api;

// Artist merge and never-split names: what the desktop shows, mapped by CoralApi from the server's DTOs below
// (backend 8e195c3).

/// <summary>An artist as the merge screens show it: name and release count.</summary>
public sealed record NamedArtist(Guid Id, string Name, int ReleaseCount)
{
    public static NamedArtist From(ArtistListItemDto a) => new(a.Id, a.Name, a.ReleaseCount ?? 0);
}

/// <summary>Same name, different spelling: the spellings, the one with the most releases first.</summary>
public sealed record SpellingSuggestion(string Id, IReadOnlyList<NamedArtist> Artists, int Releases);

/// <summary>
/// Often credited together: a tag the indexer split ("Pola &amp; Bryson") into <see cref="Artists"/> (tag order), the
/// tracks they share, and another spelling of the same duo when there is one.
/// </summary>
public sealed record TogetherSuggestion(string Id, string Name, int Tracks, IReadOnlyList<NamedArtist> Artists, NamedArtist? OtherSpelling);

public enum ArtistNameRuleKind { Merge, NeverSplit, KeptApart }

/// <summary>
/// Done: a merge (<see cref="Also"/> are the merged-away names), a never-split name, or a suggestion kept apart (its
/// first name, and <see cref="Also"/> the others).
/// </summary>
public sealed record ArtistNameRule(Guid Id, ArtistNameRuleKind Kind, string Name, IReadOnlyList<string> Also, DateTimeOffset At);

public sealed record ArtistNames(IReadOnlyList<SpellingSuggestion> Spellings, IReadOnlyList<TogetherSuggestion> Together, IReadOnlyList<ArtistNameRule> Done)
{
    public int Suggestions => Spellings.Count + Together.Count;
}

// The server's shapes (openapi.json at backend 8e195c3). Written by hand: generate-models.py skips them (HAND_WRITTEN).
// ArtistNameRuleDto.Kind stays a string so a kind this app doesn't know reads as NeverSplit (CoralApi.ArtistNames).

public sealed record ArtistSpellingGroupDto(string Id, IReadOnlyList<ArtistListItemDto> Artists, int ReleaseCount);

/// <param name="Artists">The artists of <see cref="ArtistIds"/>, when the server sends them (asked for, additive).</param>
public sealed record ArtistCoCreditDto(string Id, string Name, int SharedTrackCount, IReadOnlyList<Guid> ArtistIds, ArtistListItemDto? OtherSpelling,
    IReadOnlyList<ArtistListItemDto>? Artists = null);

public sealed record ArtistNameSuggestionsDto(int Count, IReadOnlyList<ArtistSpellingGroupDto> Spellings, IReadOnlyList<ArtistCoCreditDto> CreditedTogether);

/// <summary><see cref="Kind"/> is "Merge", "NoSplit" or "KeptApart" (no artist).</summary>
public sealed record ArtistNameRuleDto(Guid Id, string Kind, Guid? ArtistId, string Name, IReadOnlyList<string> MergedNames, DateTimeOffset CreatedAt);

public sealed record MergeArtistsResultDto(Guid MergeId, ArtistListItemDto Artist);

public sealed record NeverSplitResultDto(Guid RuleId, ArtistListItemDto Artist);

public sealed record KeepApartResultDto(Guid RuleId);

/// <summary>Merge wizard step 3 (backend a4ef0f9): what a merge would change; nothing is saved.</summary>
public sealed record MergePreviewDto(string KeptName, int ChangingCount, int TotalCount, IReadOnlyList<MergePreviewReleaseDto> Releases);

/// <param name="CurrentArtistName">The merged spelling the release credits today, otherwise the kept name.</param>
public sealed record MergePreviewReleaseDto(Guid Id, string Name, AlbumType? Type, int? ReleaseYear, int TrackCount, string CurrentArtistName, bool Changes);
