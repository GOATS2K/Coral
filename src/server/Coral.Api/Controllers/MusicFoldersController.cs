using Coral.Database;
using Coral.Dto;
using Coral.Services;
using Coral.Services.Indexer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Coral.Api.Controllers;

public record MusicFolderDto
{
    public Guid Id { get; init; }
    public string Path { get; init; } = null!;
    public int TrackCount { get; init; }

    /// <summary>When the folder was last checked ("Checked … ago").</summary>
    public DateTime LastScan { get; init; }

    /// <summary>The folder's running scan, or null when none is running.</summary>
    public ScanJobProgress? Scan { get; init; }

    /// <summary>
    /// Set on the add response when Coral asks before the scan whether to use the GPU (more than 1,000 audio files and
    /// a usable NVIDIA GPU). The scan waits for the answer: POST /api/gpu/download or POST /api/gpu/offer/decline.
    /// </summary>
    public GpuOfferDto? GpuOffer { get; init; }
}

/// <param name="DownloadBytes">The pinned download size, for "This needs X of space".</param>
public record GpuOfferDto(long DownloadBytes);

public record AddMusicFolderRequest(string Path);

/// <summary>
/// The music folders (libraries). Admins only. To scan every folder now use POST /api/scan; folders also
/// rescan on their own when files change. GET /api/Onboarding/root-directories and list-directories browse the
/// server's file system for the folder picker.
/// </summary>
[Route("api/music-folders")]
[ApiController]
[Authorize]
[AdminOnly]
[Produces("application/json")]
[ProducesResponseType<ApiError>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ApiError>(StatusCodes.Status403Forbidden)]
public class MusicFoldersController : ControllerBase
{
    private readonly CoralDbContext _context;
    private readonly ILibraryService _libraryService;
    private readonly IScanReporter _scanReporter;

    private readonly GpuRuntimeService _gpu;

    public MusicFoldersController(CoralDbContext context, ILibraryService libraryService, IScanReporter scanReporter,
        GpuRuntimeService gpu)
    {
        _gpu = gpu;
        _context = context;
        _libraryService = libraryService;
        _scanReporter = scanReporter;
    }

    [HttpGet]
    [EndpointSummary("Every music folder with its track count, last check and running scan, by path.")]
    [ProducesResponseType<List<MusicFolderDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<List<MusicFolderDto>>> GetMusicFolders()
    {
        return Ok(await LoadFolders());
    }

    [HttpPost]
    [EndpointSummary("Adds a music folder and starts scanning it, or holds the scan and sets gpuOffer when Coral asks about the GPU first.")]
    [ProducesResponseType<MusicFolderDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<MusicFolderDto>> AddMusicFolder([FromBody] AddMusicFolderRequest request)
    {
        if (!Directory.Exists(request.Path))
        {
            return BadRequest(new ApiError("That folder doesn't exist on the server."));
        }

        if (await _context.FindLibrary(request.Path) != null)
        {
            return Conflict(new ApiError("That folder has already been added."));
        }

        var offer = _gpu.ShouldOffer(request.Path);
        var library = await _libraryService.AddMusicLibrary(request.Path, holdScan: offer);
        if (library == null)
        {
            return BadRequest(new ApiError("Couldn't add that folder."));
        }

        var folder = (await LoadFolders()).Single(f => f.Id == library.Id);
        if (offer) folder = folder with { GpuOffer = new GpuOfferDto(_gpu.Status().DownloadBytes) };
        return StatusCode(StatusCodes.Status201Created, folder);
    }

    private async Task<List<MusicFolderDto>> LoadFolders()
    {
        var libraries = await _context.MusicLibraries
            .AsNoTracking()
            .OrderBy(l => l.LibraryPath)
            .Select(l => new { l.Id, l.LibraryPath, l.LastScan })
            .ToListAsync();
        var trackCounts = await _context.Tracks
            .GroupBy(t => t.AudioFile.LibraryId)
            .Select(g => new { LibraryId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.LibraryId, g => g.Count);
        // A scan still counting has no numbers to show, and one that only analyses has all its tracks in
        var scans = _scanReporter.GetActiveScans()
            .Where(s => s.Counted && !s.IndexingDone)
            .GroupBy(s => s.LibraryId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(s => s.StartedAt).First());

        return libraries.Select(l => new MusicFolderDto
        {
            Id = l.Id,
            Path = l.LibraryPath,
            TrackCount = trackCounts.GetValueOrDefault(l.Id),
            LastScan = l.LastScan,
            Scan = scans.GetValueOrDefault(l.Id),
        }).ToList();
    }
}
