using System.Text;
using CliWrap;

namespace Coral.Services.Tests.Tagging;

/// <summary>
/// Tests: ffmpeg's hash of a file's audio packets, a check of the audio by a reader other than Coral's own. Equal
/// hashes mean equal audio. Null when ffmpeg can't read the file.
/// </summary>
public class FfmpegAudioHash(string ffmpeg = "ffmpeg")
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
