using System.Text.Json.Serialization;
using Coral.Dto;
using Coral.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coral.Api.Controllers;

[JsonConverter(typeof(JsonStringEnumConverter<GpuStateDto>))]
public enum GpuStateDto
{
    None,
    DriverTooOld,
    Available,
    Downloading,
    RestartNeeded,
    InUse,
    NotUsed,
    Failed,
    RemoveRestart,
}

[JsonConverter(typeof(JsonStringEnumConverter<GpuFailureDto>))]
public enum GpuFailureDto
{
    Download,
    Checksum,
    Space,
}

/// <summary>One archive Coral downloads, as the user sees it before the download.</summary>
/// <param name="Title">"cuBLAS".</param>
/// <param name="Does">What it does, one short sentence.</param>
/// <param name="Owner">"NVIDIA" or "Microsoft".</param>
/// <param name="Source">The host it comes from.</param>
/// <param name="Bytes">The archive's size.</param>
public record GpuFileDto(string Title, string Does, string Owner, string Source, long Bytes);

/// <summary>The archive being downloaded.</summary>
/// <param name="Item">Its title.</param>
/// <param name="Index">1 to Count.</param>
public record GpuDownloadDto(string Item, int Index, int Count, long DoneBytes, long TotalBytes);

/// <summary>The GPU and its files (Settings › Sound analysis › GPU).</summary>
public record GpuStatusDto
{
    public GpuStateDto State { get; init; }

    /// <summary>The GPU's name, null for None.</summary>
    public string? Gpu { get; init; }

    /// <summary>The oldest NVIDIA driver the files run on ("580").</summary>
    public string MinDriver { get; init; } = "";

    /// <summary>All archives together, from the pinned file.</summary>
    public long DownloadBytes { get; init; }

    public List<GpuFileDto> Files { get; init; } = [];

    /// <summary>While downloading, the current archive.</summary>
    public GpuDownloadDto? Download { get; init; }

    /// <summary>For Failed, why.</summary>
    public GpuFailureDto? Reason { get; init; }

    /// <summary>Folders whose scans wait for the GPU answer or the restart.</summary>
    public int HeldScans { get; init; }

    /// <summary>
    /// The GPU of an Apple Silicon Mac, used with no files (InUse, or NotUsed when the check put analysis on the
    /// CPU): nothing to download or remove.
    /// </summary>
    public bool BuiltIn { get; init; }
}

[Route("api/gpu")]
[ApiController]
[Authorize]
[AdminOnly]
[Produces("application/json")]
[ProducesResponseType<ApiError>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ApiError>(StatusCodes.Status403Forbidden)]
public class GpuController(GpuRuntimeService gpu, IHostApplicationLifetime lifetime, ILogger<GpuController> logger)
    : ControllerBase
{
    [HttpGet]
    [EndpointSummary("The NVIDIA GPU files: none (no usable GPU), driverTooOld, available, downloading, restartNeeded, inUse, notUsed, failed or removeRestart.")]
    [ProducesResponseType<GpuStatusDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<GpuStatusDto>> GetGpu() => Ok(ToDto(gpu.Status(), await gpu.HeldScanCount()));

    [HttpPost("download")]
    [EndpointSummary("Downloads the GPU files from nuget.org and NVIDIA. Held scans wait for the restart; a failed or cancelled download lets them run on the CPU.")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Download() => await gpu.StartDownload() switch
    {
        GpuStartResult.Started => Accepted(),
        GpuStartResult.NotUsable => BadRequest(new ApiError("This server has no NVIDIA GPU Coral can use.")),
        _ => Conflict(new ApiError("The GPU files are already downloading or installed.")),
    };

    [HttpPost("cancel")]
    [EndpointSummary("Stops the download. Nothing stays on disk. Held scans run on the CPU.")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Cancel()
    {
        await gpu.CancelDownload();
        return NoContent();
    }

    [HttpDelete]
    [EndpointSummary("Removes the GPU files: now (204), or at the next start when they are loaded (202). 409 while they download: cancel first.")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ApiError>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Remove() => await gpu.Remove() switch
    {
        GpuRemoveResult.Removed => NoContent(),
        GpuRemoveResult.AtRestart => Accepted(),
        _ => Conflict(new ApiError("The GPU files are downloading. Cancel the download first.")),
    };

    [HttpPost("offer/decline")]
    [EndpointSummary("No to the GPU offer: Coral doesn't offer again and the held scans run now on the CPU.")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Decline()
    {
        await gpu.Decline();
        return NoContent();
    }

    [HttpPost("restart")]
    [EndpointSummary("Stops Coral so it starts again with the GPU files. Docker brings it back with a restart policy (unless-stopped or always); a server started by hand stays stopped.")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    public IActionResult Restart()
    {
        logger.LogWarning("Restarting for the GPU files");
        // Not 0, so a restart policy of on-failure also brings it back.
        Environment.ExitCode = 3;
        // After the response is sent.
        HttpContext.Response.OnCompleted(() =>
        {
            lifetime.StopApplication();
            return Task.CompletedTask;
        });
        return Accepted();
    }

    private static GpuStatusDto ToDto(GpuStatus status, int heldScans) => new()
    {
        State = Enum.Parse<GpuStateDto>(status.State.ToString()),
        Gpu = status.Gpu,
        MinDriver = status.MinDriver,
        DownloadBytes = status.DownloadBytes,
        Files = status.Files.Select(a => new GpuFileDto(a.Title, a.Does, a.Owner, a.Source, a.Size)).ToList(),
        Download = status.Download is { } d ? new GpuDownloadDto(d.Item, d.Index, d.Count, d.DoneBytes, d.TotalBytes) : null,
        Reason = status.Reason is { } r ? Enum.Parse<GpuFailureDto>(r.ToString()) : null,
        HeldScans = heldScans,
        BuiltIn = status.BuiltIn,
    };
}
