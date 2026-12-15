using Coral.Dto.EncodingModels;

namespace Coral.Encoders;

/// <summary>The server has no installed program that encodes the format (e.g. AAC on Windows without qaac or FFmpeg).</summary>
public class EncoderUnavailableException(OutputFormat format, IReadOnlyList<string> programs)
    : ApplicationException(Describe(format, programs))
{
    public OutputFormat Format { get; } = format;

    private static string Describe(OutputFormat format, IReadOnlyList<string> programs)
    {
        // Remux copies the audio into another container (HLS of a lossless source): nothing is encoded
        var what = format == OutputFormat.Remux ? "This server can’t prepare this track" : $"This server can’t encode {format}";
        return programs.Count switch
        {
            0 => $"{what}.",
            1 => $"{what}. Install {programs[0]} on the server.",
            2 => $"{what}. Install {programs[0]} or {programs[1]} on the server.",
            _ => $"{what}. Install one of these on the server: {string.Join(", ", programs)}.",
        };
    }
}
