using System.Text.Json.Serialization;
using Coral.Desktop.Api;

namespace Coral.Desktop.Services;

/// <summary>What happens to a track whose file is in the folder already.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ExistingFile>))]
public enum ExistingFile { Ask, Skip, Replace }

/// <summary>Everything a preset sets. The app keeps the presets in the order they were last used.</summary>
/// <param name="Vbr">MP3: the VBR level, 0 for V0. Null: <paramref name="Bitrate"/> counts.</param>
/// <param name="Bitrate">MP3 and AAC, in kbps.</param>
/// <param name="Bits">AIFF, WAV, FLAC and ALAC: 16 or 24. Null: as the source.</param>
/// <param name="CopyLossy">A source that is lossy already keeps its audio and its format.</param>
/// <param name="Folder">Null: ask each time.</param>
/// <param name="OtherFiles">Files to copy from the source's folder ("*.jpg", several with ";"). Empty: none.</param>
/// <param name="Id3">MP3 and AIFF: ID3v2.3 or 2.4.</param>
public sealed record ConvertPreset(string Name, ConvertFormat Format, int? Vbr = null, int? Bitrate = null, int? Bits = null, bool CopyLossy = true,
    string? Folder = null, string Template = "{track? - }{artist} - {title}", ExistingFile Existing = ExistingFile.Ask, bool Tags = true, bool Cover = true,
    int Id3 = 3, string OtherFiles = "", bool OpenFolder = false)
{
    /// <summary>What Coral starts with. All of them can be changed and deleted.</summary>
    public static readonly IReadOnlyList<ConvertPreset> ReadyMade =
    [
        new("MP3 V0", ConvertFormat.Mp3, Vbr: 0),
        new("MP3 320", ConvertFormat.Mp3, Bitrate: 320),
        new("AIFF", ConvertFormat.Aiff),
        new("WAV", ConvertFormat.Wav),
        new("FLAC", ConvertFormat.Flac),
        new("AAC 256", ConvertFormat.Aac, Bitrate: 256),
    ];

    /// <summary>The name as lists show it: a preset whose name was cleared has its format.</summary>
    [JsonIgnore] public string Label => string.IsNullOrWhiteSpace(Name) ? FormatName : Name;
    [JsonIgnore] public string FormatName => Format.ToString().ToUpperInvariant();
    [JsonIgnore] public string FileType => Format is ConvertFormat.Alac or ConvertFormat.Aac ? ".m4a" : $".{Format.ToString().ToLowerInvariant()}";
    [JsonIgnore] public IReadOnlyList<string> OtherFilePatterns => OtherFiles.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
