using Coral.Configuration;
using Coral.Dto;
using Microsoft.AspNetCore.Mvc;

namespace Coral.Api;

/// <summary>The files of an HLS stream (manifests and segments), for apps and for visitors of a shared album.</summary>
public static class HlsFiles
{
    private const int MaxRetries = 10;
    private const int RetryDelayMs = 50;

    /// <summary>Tries again while a file is being written.</summary>
    public static async Task<ActionResult> Open(Guid jobId, string fileName, HttpResponse response, ILogger logger)
    {
        var contentType = Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".m3u8" => "application/vnd.apple.mpegurl",
            ".m4s" or ".mp4" => "audio/mp4",
            ".ts" => "video/mp2t",
            _ => null,
        };
        // A name alone, never a path: on Windows a backslash or a drive in it leads out of the job's folder
        if (contentType == null || Path.GetFileName(fileName) != fileName)
        {
            return new BadRequestObjectResult(new ApiError("Not an HLS file."));
        }

        var fullPath = Path.Combine(ApplicationConfiguration.HLSDirectory, jobId.ToString(), fileName);
        var attempt = 0;
        while (true)
        {
            try
            {
                var stream = new FileStream(
                    fullPath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite);

                response.Headers.Append("Cache-Control", "no-cache, no-store");
                return new FileStreamResult(stream, contentType) { EnableRangeProcessing = true };
            }
            // No folder: the job was cancelled, or is from before the server started again
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return new NotFoundObjectResult(new ApiError("HLS file not found."));
            }
            catch (IOException ex) when (attempt < MaxRetries)
            {
                attempt++;
                logger.LogDebug(
                    "IOException reading HLS file {FilePath}, attempt {Attempt}/{MaxRetries}: {Message}",
                    fullPath,
                    attempt,
                    MaxRetries,
                    ex.Message);

                await Task.Delay(RetryDelayMs);
            }
        }
    }
}
