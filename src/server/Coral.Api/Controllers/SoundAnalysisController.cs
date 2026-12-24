using Coral.Api.Workers;
using Coral.Database;
using Coral.Dto;
using Coral.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Coral.Api.Controllers;

/// <summary>Sound analysis across the whole library.</summary>
public record SoundAnalysisStatusDto
{
    /// <summary>Tracks that can be analysed: between 1 and 15 minutes long.</summary>
    public int TotalTracks { get; init; }

    public int AnalysedTracks { get; init; }

    /// <summary>Tracks the analyser couldn't read. They aren't retried.</summary>
    public int FailedTracks { get; init; }

    /// <summary>TotalTracks minus analysed and failed ones.</summary>
    public int RemainingTracks { get; init; }

    /// <summary>True while tracks are being analysed or waiting their turn; false when idle.</summary>
    public bool Analysing { get; init; }

    /// <summary>
    /// About this many seconds left, from the speed of the last 10 minutes. Null until that speed is known, after 2
    /// minutes without a finished track, and when nothing remains.
    /// </summary>
    public int? SecondsLeft { get; init; }

    /// <summary>How many tracks are analysed at once ("Songs at once").</summary>
    public int MaxConcurrentInstances { get; init; }

    /// <summary>The upper limit for MaxConcurrentInstances.</summary>
    public int CpuCores { get; init; }
}

public record SetSoundAnalysisConcurrencyRequest(int MaxConcurrentInstances);

[Route("api/sound-analysis")]
[ApiController]
[Authorize]
[AdminOnly]
[Produces("application/json")]
[ProducesResponseType<ApiError>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ApiError>(StatusCodes.Status403Forbidden)]
public class SoundAnalysisController : ControllerBase
{
    private readonly CoralDbContext _context;
    private readonly IEmbeddingService _embeddingService;
    private readonly EmbeddingWorker _embeddingWorker;

    public SoundAnalysisController(CoralDbContext context, IEmbeddingService embeddingService, EmbeddingWorker embeddingWorker)
    {
        _context = context;
        _embeddingService = embeddingService;
        _embeddingWorker = embeddingWorker;
    }

    [HttpGet]
    [EndpointSummary("Sound analysis progress over the whole library, and how many tracks are analysed at once.")]
    [ProducesResponseType<SoundAnalysisStatusDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<SoundAnalysisStatusDto>> GetSoundAnalysis()
    {
        var trackIds = await _context.Tracks
            .Where(t => t.DurationInSeconds >= EmbeddingWorker.MinDurationSeconds
                        && t.DurationInSeconds <= EmbeddingWorker.MaxDurationSeconds)
            .Select(t => t.Id)
            .ToListAsync();
        var analysed = await _embeddingService.GetAllTrackIdsWithEmbeddingsAsync();
        var failed = await _embeddingService.GetAllFailedTrackIdsAsync();

        // A track analysed again counts as remaining until its new result is stored.
        var analysedCount = trackIds.Count(id => analysed.Contains(id) && !_embeddingWorker.IsReanalysing(id));
        var failedCount = trackIds.Count(id => failed.Contains(id) && !analysed.Contains(id) && !_embeddingWorker.IsReanalysing(id));

        var remaining = trackIds.Count - analysedCount - failedCount;
        return Ok(new SoundAnalysisStatusDto
        {
            TotalTracks = trackIds.Count,
            AnalysedTracks = analysedCount,
            FailedTracks = failedCount,
            RemainingTracks = remaining,
            Analysing = _embeddingWorker.InFlight > 0,
            SecondsLeft = _embeddingWorker.Speed.SecondsLeft(remaining),
            MaxConcurrentInstances = _embeddingWorker.MaxConcurrentInstances,
            CpuCores = Environment.ProcessorCount,
        });
    }

    [HttpPut("concurrency")]
    [EndpointSummary("Sets how many tracks are analysed at once, between 1 and cpuCores. Saved and applied right away.")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    public IActionResult SetSoundAnalysisConcurrency([FromBody] SetSoundAnalysisConcurrencyRequest request)
    {
        var error = InferenceConcurrency.Apply(_embeddingWorker, request.MaxConcurrentInstances);
        return error == null ? NoContent() : BadRequest(new ApiError(error));
    }
}
