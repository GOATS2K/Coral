namespace Coral.Dto.EncodingModels;

public class EncoderFrontendAttribute : Attribute
{
    public string Name;
    public OutputFormat OutputFormat;
    public Platform[] SupportedPlatforms;

    /// <summary>Used on a platform only when its other encoders for the format aren't installed (qaac before FFmpeg).</summary>
    public bool Fallback { get; set; }

    public EncoderFrontendAttribute(string name, OutputFormat outputFormat, params Platform[] supportedPlatforms)
    {
        Name = name;
        OutputFormat = outputFormat;
        SupportedPlatforms = supportedPlatforms;
    }
}