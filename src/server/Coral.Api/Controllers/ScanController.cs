using Coral.Dto;
using Coral.Dto.Models;
using Coral.Services;
using Coral.Services.ChannelWrappers;
using Coral.Services.Indexer;
using Coral.Services.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coral.Api.Controllers;

/// <summary>Only admins get a music folder's path (libraryName). For everyone else it is empty.</summary>
[Route("api/scan")]
[ApiController]
[Authorize]
[Produces("application/json")]
public class ScanController : ControllerBase
{
    private readonly ILibraryService _libraryService;
    private readonly IScanChannel _scanChannel;
    private readonly IScanReporter _scanReporter;
    private readonly IUserService _users;

    public ScanController(
        ILibraryService libraryService,
        IScanChannel scanChannel,
        IScanReporter scanReporter,
        IUserService users)
    {
        _libraryService = libraryService;
        _scanChannel = scanChannel;
        _scanReporter = scanReporter;
        _users = users;
    }

    [HttpPost]
    [EndpointSummary("Scans every music folder now. Follow each with GET progress/{requestId}.")]
    [ProducesResponseType<ScanInitiatedDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ScanInitiatedDto>> RunIndexer()
    {
        var admin = await _users.IsAdmin(User);
        var scans = new List<ScanRequestInfo>();
        var libraries = await _libraryService.GetMusicLibraries();

        foreach (var library in libraries)
        {
            var dbLibrary = await _libraryService.GetMusicLibrary(library.Id);
            if (dbLibrary == null) continue;
            var requestId = Guid.NewGuid();
            await _scanChannel.Queue(new ScanJob(
                dbLibrary,
                RequestId: requestId,
                Trigger: ScanTrigger.Manual
            ));

            scans.Add(new ScanRequestInfo
            {
                RequestId = requestId,
                LibraryId = library.Id,
                LibraryName = admin ? library.LibraryPath : ""
            });
        }

        return Ok(new ScanInitiatedDto { Scans = scans });
    }

    [HttpGet]
    [Route("progress/{requestId}")]
    [ProducesResponseType<ScanJobProgress>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ScanJobProgress>> GetScanProgress(Guid requestId)
    {
        var progress = _scanReporter.GetProgress(requestId);
        if (progress == null)
        {
            return NotFound(new ApiError("This scan isn’t running."));
        }
        return Ok(await _users.IsAdmin(User) ? progress : progress.WithoutPath());
    }

    [HttpGet]
    [Route("active")]
    [ProducesResponseType<List<ScanJobProgress>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<List<ScanJobProgress>>> GetActiveScans()
    {
        var admin = await _users.IsAdmin(User);
        return Ok(_scanReporter.GetActiveScans().Select(s => admin ? s : s.WithoutPath()).ToList());
    }
}
