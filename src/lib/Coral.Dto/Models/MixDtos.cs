using Coral.Database.Models;

namespace Coral.Dto.Models;

/// <summary>Every mix with a tracklist, and the long tracks Coral takes for one until a user decides.</summary>
public record MixListDto
{
    public List<MixSummaryDto> Mixes { get; init; } = [];
    public List<Guid> Suggested { get; init; } = [];
    /// <summary>Every track in Mixes, with a tracklist or without.</summary>
    public List<Guid> InMixes { get; init; } = [];
}

/// <summary>One page of Mixes, longest first.</summary>
public record MixPageDto
{
    /// <summary>How many tracks are in Mixes.</summary>
    public int Total { get; init; }
    public List<TrackDto> Tracks { get; init; } = [];
}

public record MixMarkDto
{
    public List<Guid> TrackIds { get; init; } = [];
    public bool IsMix { get; init; }
}

public record MixMarkedDto
{
    /// <summary>The tracks that went in or out of Mixes. Undo sends them with the other isMix.</summary>
    public List<Guid> Changed { get; init; } = [];
    /// <summary>After "no": the other tracks of the same albums that are still in Mixes.</summary>
    public List<Guid> More { get; init; } = [];
}

public record MixSummaryDto
{
    public Guid TrackId { get; init; }
    public MixState State { get; init; }
    /// <summary>While Searching. Null until the first part of the mix is searched. The library hub's MixMoved tells each new one.</summary>
    public MixProgressDto? Progress { get; init; }
}

/// <summary>How far the search of a mix is.</summary>
public record MixProgressDto
{
    /// <summary>How much of the mix is searched.</summary>
    public int Percent { get; init; }
    /// <summary>The tracks found so far, without the ones Coral isn't sure of.</summary>
    public int Found { get; init; }
}

/// <summary>A mix and its tracklist.</summary>
public record MixDto
{
    public TrackDto Track { get; init; } = null!;
    public MixState State { get; init; }
    /// <summary>Send it with a save: the save fails with 409 when the tracklist changed since.</summary>
    public int Revision { get; init; }
    /// <summary>A user changed the lines. Coral then only names free "ID - ID" lines.</summary>
    public bool Edited { get; init; }
    public List<MixTuneDto> Tunes { get; init; } = [];
    /// <summary>While Learning: how far Coral is with the library.</summary>
    public MixLearningDto? Learning { get; init; }
    /// <summary>Why no search can run on this server now. Null when it can.</summary>
    public string? Problem { get; init; }
}

public record MixLearningDto
{
    public int Done { get; init; }
    public int Total { get; init; }
    /// <summary>About this many seconds left. Null until the speed is known.</summary>
    public int? SecondsLeft { get; init; }
}

/// <summary>One line of a tracklist. No title: "ID - ID".</summary>
public record MixTuneDto
{
    public Guid Id { get; init; }
    /// <summary>In seconds from the start of the mix.</summary>
    public int Start { get; init; }
    public int End { get; init; }
    /// <summary>The library's track; null when the tune is known by name only.</summary>
    public TrackDto? Track { get; init; }
    public string? Artist { get; init; }
    public string? Title { get; init; }
    /// <summary>Coral isn't sure.</summary>
    public bool Maybe { get; init; }
    /// <summary>Played over the tune before it ("w/"). It is no step of its own.</summary>
    public bool Over { get; init; }
    /// <summary>A user set this line.</summary>
    public bool ByUser { get; init; }
    /// <summary>The tracks it can be, best first.</summary>
    public List<TrackDto> Matches { get; init; } = [];
}

/// <summary>A tracklist as the user wants it: every line, in place of the ones the server has.</summary>
public record MixTunesUpdateDto
{
    public int Revision { get; init; }
    /// <summary>The lines are an earlier version: their ByUser and this Edited come back too.</summary>
    public bool Undo { get; init; }
    public bool Edited { get; init; }
    public List<MixTuneUpdateDto> Tunes { get; init; } = [];
}

public record MixTuneUpdateDto
{
    /// <summary>The line's id. Null for a new line.</summary>
    public Guid? Id { get; init; }
    public int Start { get; init; }
    public Guid? TrackId { get; init; }
    public string? Artist { get; init; }
    public string? Title { get; init; }
    public bool Maybe { get; init; }
    public bool Over { get; init; }
    public bool ByUser { get; init; }
    public List<Guid> Matches { get; init; } = [];
}

public record MixTextDto
{
    public string Text { get; init; } = "";
}

/// <summary>A pasted tracklist, read and matched with the library. Nothing is saved.</summary>
public record MixImportDto
{
    public List<MixTuneDto> Tunes { get; init; } = [];
    /// <summary>Lines left out: they have no time inside the mix.</summary>
    public int WithoutTime { get; init; }
}

/// <summary>A mix this track plays in, and when.</summary>
public record MixAppearanceDto
{
    public TrackDto Mix { get; init; } = null!;
    public int Start { get; init; }
    public int End { get; init; }
}
