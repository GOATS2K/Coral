using Coral.Dto.EncodingModels;

namespace Coral.Services.Helpers;

public static class MimeTypeHelper
{
    public static string GetMimeTypeForExtension(string fileExtension)
    {
        return fileExtension switch
        {
            ".flac" => "audio/flac",
            ".mp3" => "audio/mpeg",
            ".m4a" => "audio/mp4",
            ".wav" => "audio/wav",
            ".aif" or ".aiff" => "audio/aiff",
            ".ogg" or ".oga" => "audio/ogg",
            ".opus" => "audio/opus",
            ".wv" => "audio/x-wavpack",
            ".ape" => "audio/x-ape",
            ".wma" => "audio/x-ms-wma",
            ".dsf" => "audio/x-dsf",
            ".dff" => "audio/x-dff",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png" => "image/png",
            ".webp" => "image/webp",
            _ => "application/octet-stream"
        };
    }

    public static string GetMimeTypeForCodec(OutputFormat codec)
    {
        return codec switch
        {
            OutputFormat.MP3 => "audio/mpeg",
            OutputFormat.AAC => "audio/x-m4a",
            OutputFormat.Ogg => "audio/ogg",
            OutputFormat.Opus => "audio/webm;codecs=\"opus\"",
            _ => "application/octet-stream"
        };
    }
}