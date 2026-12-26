using System.ComponentModel.DataAnnotations;
using Coral.Database;
using Coral.Database.Models;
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

    /// <summary>
    /// The folder's scan that has counted its files and still reads tracks, or null. A scan that waits or lists its
    /// files is in <see cref="PendingScan"/>: apps that only read this field show "Scanning · n of m" for any scan.
    /// </summary>
    public ScanJobProgress? Scan { get; init; }

    /// <summary>
    /// When <see cref="Scan"/> is null: the folder's scan that waits (phase Waiting) or lists its files (phase
    /// Listing, filesFound grows). Scheduled and file watcher scans show only once counted, in Scan.
    /// </summary>
    public ScanJobProgress? PendingScan { get; init; }

    /// <summary>How the folder's files without an album name are grouped.</summary>
    public AlbumsWithoutName AlbumsWithoutName { get; init; }

    /// <summary>The folder's scan waits for the GPU question, or for the restart after the GPU download.</summary>
    public bool ScanHeld { get; init; }

    /// <summary>The folder is being removed (DELETE). It leaves the list when that is done.</summary>
    public bool Removing { get; init; }

    /// <summary>
    /// Set on the add response when Coral asks before the scan whether to use the GPU (more than 1,000 audio files and
    /// a usable NVIDIA GPU). The scan waits for the answer: POST /api/gpu/download or POST /api/gpu/offer/decline.
    /// </summary>
    public GpuOfferDto? GpuOffer { get; init; }
}

/// <param name="DownloadBytes">The pinned download size, for "This needs X of space".</param>
public record GpuOfferDto(long DownloadBytes);

/// <param name="AlbumsWithoutName">How files without an album name are grouped. FolderName when left out.</param>
/// <param name="CombineWith">The music folders inside this one to combine it with: the folders of the ContainsMusicFolder problem. Left out, a folder with music folders inside can't be added.</param>
public record AddMusicFolderRequest(string Path,
    [EnumDataType(typeof(AlbumsWithoutName), ErrorMessage = UnknownChoice.Message)] AlbumsWithoutName? AlbumsWithoutName = null,
    List<string>? CombineWith = null)
{
    internal NewMusicFolder ToAdd() => new(Path, AlbumsWithoutName ?? Database.Models.AlbumsWithoutName.FolderName, CombineWith);
}

public record AddMusicFoldersRequest(List<AddMusicFolderRequest> Folders);

/// <param name="Folders">The added folders, in the order of the request.</param>
/// <param name="GpuOffer">Set when Coral asks about the GPU first (see <see cref="MusicFolderDto.GpuOffer"/>). The scans of all these folders wait.</param>
public record MusicFoldersAddedDto(List<MusicFolderDto> Folders, GpuOfferDto? GpuOffer);

/// <param name="AlbumsWithoutName">Left out, it stays as it is.</param>
public record ChangeMusicFolderRequest(
    [EnumDataType(typeof(AlbumsWithoutName), ErrorMessage = UnknownChoice.Message)] AlbumsWithoutName? AlbumsWithoutName);

/// <summary>The JSON reader also takes a number for a choice, and any number.</summary>
internal static class UnknownChoice
{
    public const string Message = "Choose FolderName or UnknownAlbum.";
}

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
    private readonly FolderCounter _counter;
    private readonly IIndexerService _indexer;

    public MusicFoldersController(CoralDbContext context, ILibraryService libraryService, IScanReporter scanReporter,
        GpuRuntimeService gpu, FolderCounter counter, IIndexerService indexer)
    {
        _indexer = indexer;
        _counter = counter;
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
        var added = await _libraryService.AddMusicFolders([request.ToAdd()], _gpu.ShouldOffer);
        if (added.Problems is [var problem, ..])
        {
            var error = new ApiError(problem.Message);
            return problem.Reason == FolderProblemReason.AlreadyAdded ? Conflict(error) : BadRequest(error);
        }

        var folder = (await LoadFolders()).Single(f => f.Id == added.Libraries[0].Id);
        return StatusCode(StatusCodes.Status201Created, folder with { GpuOffer = OfferFor(added) });
    }

    [HttpPost("batch")]
    [EndpointSummary("Adds several music folders and starts scanning them. When one can't be added, none is, and each problem has its reason.")]
    [ProducesResponseType<MusicFoldersAddedDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiError<List<FolderProblem>>>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<MusicFoldersAddedDto>> AddMusicFolders([FromBody] AddMusicFoldersRequest request)
    {
        if (request.Folders.Count == 0 || request.Folders.Any(f => f is null))
            return BadRequest(new ApiError<List<FolderProblem>>("Choose a folder.", []));

        var added = await _libraryService.AddMusicFolders(
            request.Folders.Select(f => f.ToAdd()).ToList(), _gpu.ShouldOffer);
        if (added.Problems.Count > 0)
            return BadRequest(new ApiError<List<FolderProblem>>("No folder was added.", added.Problems.ToList()));

        var folders = (await LoadFolders()).ToDictionary(f => f.Id);
        return StatusCode(StatusCodes.Status201Created,
            new MusicFoldersAddedDto(added.Libraries.Select(l => folders[l.Id]).ToList(), OfferFor(added)));
    }

    [HttpPatch("{id:guid}")]
    [EndpointSummary("Changes a music folder. A new albumsWithoutName groups its files without an album name again, shown as a scan.")]
    [ProducesResponseType<MusicFolderDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<MusicFolderDto>> ChangeMusicFolder(Guid id, [FromBody] ChangeMusicFolderRequest request)
    {
        if (request.AlbumsWithoutName is { } choice)
            await _libraryService.SetAlbumsWithoutName(id, choice);
        return (await LoadFolders()).SingleOrDefault(f => f.Id == id && !f.Removing) is { } folder
            ? Ok(folder)
            : NotFound(new ApiError(NoSuchFolder));
    }

    private const string NoSuchFolder = "Coral doesn’t have this music folder.";

    [HttpGet("{id:guid}/removal")]
    [EndpointSummary("How many tracks and albums leave Coral when this music folder is removed. Changes nothing.")]
    [ProducesResponseType<FolderRemoval>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<FolderRemoval>> CountRemoval(Guid id) =>
        await _libraryService.CountRemoval(id) is { } removal ? Ok(removal) : NotFound(new ApiError(NoSuchFolder));

    [HttpDelete("{id:guid}")]
    [EndpointSummary("Removes a music folder from Coral. Its files stay. The folder reads removing until its tracks are out. Added again, the same files bring back their plays, favourites and playlist places.")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RemoveMusicFolder(Guid id) =>
        await _libraryService.RemoveMusicFolder(id) ? Accepted() : NotFound(new ApiError(NoSuchFolder));

    [HttpGet("{id:guid}/album-counts")]
    [EndpointSummary("How many albums a music folder has now, and how many it would have with the other albumsWithoutName. Changes nothing.")]
    [ProducesResponseType<AlbumCounts>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AlbumCounts>> CountAlbums(Guid id, CancellationToken cancellationToken) =>
        await _indexer.CountAlbums(id, cancellationToken) is { } counts
            ? Ok(counts)
            : NotFound(new ApiError("Coral hasn’t scanned this folder yet."));

    [HttpGet("count")]
    [EndpointSummary("Counts the music in a folder that isn't added yet. The first request starts the count. Ask again about once a second until done.")]
    [ProducesResponseType<FolderCount>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    public ActionResult<FolderCount> CountMusic([FromQuery] string path) => Ok(_counter.Ask(path));

    private GpuOfferDto? OfferFor(AddFoldersResult added) =>
        added.ScansHeld ? new GpuOfferDto(_gpu.Status().DownloadBytes) : null;

    private async Task<List<MusicFolderDto>> LoadFolders()
    {
        var libraries = await _context.MusicLibraries
            .AsNoTracking()
            .OrderBy(l => l.LibraryPath)
            .Select(l => new { l.Id, l.LibraryPath, l.LastScan, l.ScanHeld, l.AlbumsWithoutName, l.Removing })
            .ToListAsync();
        var trackCounts = await _context.Tracks
            .GroupBy(t => t.AudioFile.LibraryId)
            .Select(g => new { LibraryId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.LibraryId, g => g.Count);
        // One that only analyses has all its tracks in
        var active = _scanReporter.GetActiveScans();
        var scans = Newest(active.Where(s => s.Phase == ScanPhase.Reading));
        var pending = Newest(active.Where(s => (s.Phase is ScanPhase.Waiting or ScanPhase.Listing) && !s.Quiet));

        return libraries.Select(l => new MusicFolderDto
        {
            Id = l.Id,
            Path = l.LibraryPath,
            TrackCount = trackCounts.GetValueOrDefault(l.Id),
            LastScan = l.LastScan,
            Scan = scans.GetValueOrDefault(l.Id),
            PendingScan = scans.ContainsKey(l.Id) ? null : pending.GetValueOrDefault(l.Id),
            ScanHeld = l.ScanHeld,
            Removing = l.Removing,
            AlbumsWithoutName = l.AlbumsWithoutName,
        }).ToList();
    }

    private static Dictionary<Guid, ScanJobProgress> Newest(IEnumerable<ScanJobProgress> scans) => scans
        .GroupBy(s => s.LibraryId)
        .ToDictionary(g => g.Key, g => g.OrderByDescending(s => s.StartedAt).First());
}
