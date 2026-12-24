using System.Text;
using CliWrap;

namespace Coral.Services.Tagging;

/// <summary>Hashes a file's audio packets, as ffmpeg reads them, without decoding: equal hashes mean equal audio.</summary>
public interface IAudioHash
{
    /// <summary>The hash, or null when ffmpeg can't read the file.</summary>
    Task<string?> HashAsync(string path, CancellationToken cancellationToken);
}

public class FfmpegAudioHash(string ffmpeg = "ffmpeg") : IAudioHash
{
    public async Task<string?> HashAsync(string path, CancellationToken cancellationToken)
    {
        var output = new StringBuilder();
        var result = await Cli.Wrap(ffmpeg)
            .WithArguments(["-v", "error", "-nostdin", "-i", path, "-map", "0:a", "-c", "copy", "-f", "md5", "-"])
            .WithValidation(CommandResultValidation.None)
            .WithStandardOutputPipe(PipeTarget.ToStringBuilder(output))
            .ExecuteAsync(cancellationToken);
        var line = output.ToString().Trim();
        return result.ExitCode == 0 && line.StartsWith("MD5=", StringComparison.Ordinal) ? line : null;
    }
}
