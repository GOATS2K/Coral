using Coral.Database.Models;

namespace Coral.Dto.Models;

/// <summary>Artists whose names differ only in spelling ("DJ Marky", "Dj Marky"): maybe one artist.</summary>
/// <param name="Id">The suggestion's id, for Keep apart.</param>
/// <param name="Artists">The spellings, most releases first.</param>
/// <param name="ReleaseCount">The releases of all of them together.</param>
public record ArtistSpellingGroupDto(string Id, List<ArtistListItemDto> Artists, int ReleaseCount);

/// <summary>A name the indexer splits into separate artists ("Pola &amp; Bryson"), credited on many tracks.</summary>
/// <param name="Id">The suggestion's id, for Keep apart.</param>
/// <param name="Name">The name as the tags spell it most often.</param>
/// <param name="SharedTrackCount">The tracks whose artist tag reads this name.</param>
/// <param name="ArtistIds">The artists the name is split into today, in tag order.</param>
/// <param name="Artists">The same artists as list items, in the same order.</param>
/// <param name="OtherSpelling">An artist with the same name spelled differently ("Pola and Bryson"), for "Also merge".</param>
public record ArtistCoCreditDto(
    string Id,
    string Name,
    int SharedTrackCount,
    List<Guid> ArtistIds,
    List<ArtistListItemDto> Artists,
    ArtistListItemDto? OtherSpelling);

/// <summary>Everything Settings › Artist names suggests.</summary>
/// <param name="Count">How many suggestions: spelling groups plus names credited together.</param>
public record ArtistNameSuggestionsDto(
    int Count,
    List<ArtistSpellingGroupDto> Spellings,
    List<ArtistCoCreditDto> CreditedTogether);

/// <summary>Merge artists into one.</summary>
/// <param name="KeepId">The artist whose name is kept.</param>
/// <param name="MergeIds">The artists credited as it from now on.</param>
public record MergeArtistsRequest(Guid KeepId, List<Guid> MergeIds);

/// <summary>What a merge would change (merge wizard, step 3): nothing is saved.</summary>
/// <param name="KeptName">The name every release will show.</param>
/// <param name="ChangingCount">Releases whose artist name changes.</param>
/// <param name="TotalCount">Every release of the chosen artists.</param>
/// <param name="Releases">Newest first (by year, then the full date, then the name).</param>
public record MergePreviewDto(string KeptName, int ChangingCount, int TotalCount, List<MergePreviewReleaseDto> Releases);

/// <summary>A release of one of the chosen artists.</summary>
/// <param name="CurrentArtistName">The chosen artist it credits today (a merged spelling when it credits one).</param>
/// <param name="Changes">Whether it credits a merged spelling, so its artist name becomes the kept one.</param>
public record MergePreviewReleaseDto(
    Guid Id,
    string Name,
    AlbumType? Type,
    int? ReleaseYear,
    int TrackCount,
    string CurrentArtistName,
    bool Changes);

/// <summary>Make a name one artist that is never split.</summary>
/// <param name="Name">The name, such as "Pola &amp; Bryson".</param>
/// <param name="MergeIds">Other artists credited as it from now on (another spelling, such as "Pola and Bryson").</param>
public record NeverSplitRequest(string Name, List<Guid>? MergeIds);

/// <summary>Stop suggesting something.</summary>
/// <param name="Id">The suggestion's id.</param>
public record KeepApartRequest(string Id);

/// <summary>The result of Keep apart.</summary>
/// <param name="RuleId">For Undo (DELETE /api/artists/duplicates/keep-apart/{ruleId}): the suggestion comes back.</param>
public record KeepApartResultDto(Guid RuleId);

/// <summary>The result of a merge.</summary>
/// <param name="MergeId">For Undo / Unmerge (DELETE /api/artists/merges/{mergeId}).</param>
/// <param name="Artist">The kept artist, its release count including the merged releases.</param>
public record MergeArtistsResultDto(Guid MergeId, ArtistListItemDto Artist);

/// <summary>The result of a never-split name.</summary>
/// <param name="RuleId">For Undo / Split again (DELETE /api/artists/no-split/{ruleId}).</param>
/// <param name="Artist">The artist the name is now.</param>
public record NeverSplitResultDto(Guid RuleId, ArtistListItemDto Artist);

/// <summary>A merge, never-split name or kept-apart suggestion, for the Done list.</summary>
/// <param name="Id">The merge's or rule's id: undo with DELETE merges/{id}, no-split/{id} or duplicates/keep-apart/{id}.</param>
/// <param name="Kind">Merge, NoSplit or KeptApart.</param>
/// <param name="ArtistId">The artist it credits now; null for KeptApart.</param>
/// <param name="Name">The kept name, the name never split, or (KeptApart) the group's first name or the name credited
/// together.</param>
/// <param name="MergedNames">The spellings merged away ("Dj Marky"); for a never-split name, any merged with it; for
/// KeptApart, the group's other spellings or the artists the name stays split into.</param>
/// <param name="CreatedAt">When the admin chose it.</param>
public record ArtistNameRuleDto(
    Guid Id,
    ArtistNameRuleKind Kind,
    Guid? ArtistId,
    string Name,
    List<string> MergedNames,
    DateTime CreatedAt);
