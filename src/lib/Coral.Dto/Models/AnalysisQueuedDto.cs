namespace Coral.Dto.Models;

/// <summary>Tracks queued by "Analyse again".</summary>
public record AnalysisQueuedDto
{
    /// <summary>How many tracks are queued. Tracks shorter than 1 minute or longer than 15 are left out.</summary>
    public int Tracks { get; init; }
}
