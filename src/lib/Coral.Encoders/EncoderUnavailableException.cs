using Coral.Dto.EncodingModels;

namespace Coral.Encoders;

/// <summary>The server has no installed program that encodes the format (e.g. AAC on Windows without qaac or FFmpeg).</summary>
public class EncoderUnavailableException(OutputFormat format, string? program)
    : ApplicationException(program == null
        ? $"This server can't encode {format}."
        : $"This server can't encode {format}: {program} isn't installed.")
{
    public OutputFormat Format { get; } = format;
}
