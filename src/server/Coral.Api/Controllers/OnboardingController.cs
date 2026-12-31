using Coral.Api.Workers;
using Coral.Configuration;
using Coral.Configuration.Models;
using Coral.Database.Models;
using Coral.Dto;
using Coral.Dto.Models;
using Coral.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coral.Api.Controllers
{
    /// <summary>Os: the server's operating system (Windows, MacOS or Linux), e.g. for path placeholders.</summary>
    public record SystemInfoDto(int CpuCores, int MaxConcurrentInstances, Database.Models.OperatingSystem Os);
    public record InferenceConfigRequest(int MaxConcurrentInstances);

    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class OnboardingController : ControllerBase
    {
        private readonly ILibraryService _libraryService;
        private readonly IFileSystemService _fileSystemService;
        private readonly EmbeddingWorker _embeddingWorker;

        public OnboardingController(
            ILibraryService libraryService,
            IFileSystemService fileSystemService,
            EmbeddingWorker embeddingWorker)
        {
            _libraryService = libraryService;
            _fileSystemService = fileSystemService;
            _embeddingWorker = embeddingWorker;
        }

        [HttpGet("system-info")]
        public ActionResult<SystemInfoDto> GetSystemInfo()
        {
            var os = System.OperatingSystem.IsWindows() ? Database.Models.OperatingSystem.Windows
                : System.OperatingSystem.IsMacOS() ? Database.Models.OperatingSystem.MacOS
                : Database.Models.OperatingSystem.Linux;
            return Ok(new SystemInfoDto(Environment.ProcessorCount, _embeddingWorker.MaxConcurrentInstances, os));
        }

        [HttpPost("configure-inference")]
        [AdminOnly]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<ApiError>(StatusCodes.Status403Forbidden)]
        public IActionResult ConfigureInference([FromBody] InferenceConfigRequest request)
        {
            var error = InferenceConcurrency.Apply(_embeddingWorker, request.MaxConcurrentInstances);
            return error == null ? Ok() : BadRequest(new ApiError(error));
        }

        [HttpGet]
        [Route("root-directories")]
        [AdminOnly]
        [ProducesResponseType<List<string>>(StatusCodes.Status200OK)]
        [ProducesResponseType<ApiError>(StatusCodes.Status403Forbidden)]
        public ActionResult<List<string>> RootDirectories()
        {
            return Ok(_fileSystemService.GetRootDirectories());
        }

        [HttpGet]
        [Route("list-directories")]
        [AdminOnly]
        [ProducesResponseType<List<string>>(StatusCodes.Status200OK)]
        [ProducesResponseType<ApiError>(StatusCodes.Status403Forbidden)]
        [EndpointSummary("The folders in a folder of the server, by name. 404: it doesn't exist. 400: Coral can't open it.")]
        [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
        public async Task<ActionResult<List<string>>> DirectoriesInPath([FromQuery] string path, CancellationToken cancellationToken)
        {
            var listing = await _fileSystemService.GetDirectoriesInPath(path, cancellationToken);
            return listing.Problem switch
            {
                null => Ok(listing.Folders),
                { Reason: FolderProblemReason.NotFound } missing => NotFound(new ApiError(missing.Message)),
                var closed => BadRequest(new ApiError(closed.Message)),
            };
        }

        [HttpGet]
        [Route("music-libraries")]
        [AdminOnly]
        [ProducesResponseType<List<MusicLibraryDto>>(StatusCodes.Status200OK)]
        [ProducesResponseType<ApiError>(StatusCodes.Status403Forbidden)]
        public async Task<ActionResult<List<MusicLibraryDto>>> MusicLibraries()
        {
            return Ok(await _libraryService.GetMusicLibraries());
        }

        [HttpPost]
        [Route("register")]
        [AdminOnly]
        [ProducesResponseType<MusicLibrary>(StatusCodes.Status200OK)]
        [ProducesResponseType<ApiError>(StatusCodes.Status403Forbidden)]
        [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
        public async Task<ActionResult<MusicLibrary>> RegisterMusicLibrary([FromQuery] string path)
        {
            var added = await _libraryService.AddMusicFolders([new NewMusicFolder(path)]);
            return added.Problems is [var problem, ..] ? BadRequest(new ApiError(problem.Message)) : Ok(added.Libraries[0]);
        }
    }
}
