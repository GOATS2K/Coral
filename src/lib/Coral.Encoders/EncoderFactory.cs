using Coral.Dto.EncodingModels;

namespace Coral.Encoders;

public interface IEncoderFactory
{
    public Platform GetPlatform();
    public IEncoder? GetEncoder(OutputFormat format);
    /// <summary>The programs that can encode the format on this platform, preferred first (for "not installed" errors).</summary>
    public IReadOnlyList<string> GetPrograms(OutputFormat format);
}

public class EncoderFactory : IEncoderFactory
{
    // it must be overrideable so it can be mocked
    public virtual Platform GetPlatform()
    {
        if (OperatingSystem.IsMacOS())
        {
            return Platform.MacOS;
        }

        if (OperatingSystem.IsLinux())
        {
            return Platform.Linux;
        }

        if (OperatingSystem.IsWindows())
        {
            return Platform.Windows;
        }

        throw new PlatformNotSupportedException("Only Windows, Linux and macOS are currently supported platforms.");
    }

    /// <summary>Whether the encoder's program is installed. Overridable so tests don't depend on the machine.</summary>
    public virtual bool IsAvailable(IEncoder encoder) => encoder.EnsureEncoderExists();

    /// <summary>
    /// The format's encoder on this platform: the first installed one, preferred before fallbacks (qaac, then FFmpeg's
    /// AAC on Windows). When none is installed, the preferred one, so the caller's check reports what's missing.
    /// </summary>
    public IEncoder? GetEncoder(OutputFormat format)
    {
        var candidates = Candidates(format);
        return candidates.FirstOrDefault(IsAvailable) ?? candidates.FirstOrDefault();
    }

    public IReadOnlyList<string> GetPrograms(OutputFormat format) =>
        Candidates(format).Select(e => e.ExecutableName).Distinct().ToList();

    private List<IEncoder> Candidates(OutputFormat format)
    {
        var platform = GetPlatform();
        return typeof(IEncoder).Assembly
            .GetTypes()
            // concrete IEncoder classes (not shared base classes)
            .Where(x => x is { IsClass: true, IsAbstract: false } && x.GetInterface(nameof(IEncoder)) != null)
            .Select(type => new
            {
                Type = type,
                Attribute = (EncoderFrontendAttribute?)Attribute.GetCustomAttribute(type, typeof(EncoderFrontendAttribute)),
            })
            .Where(x => x.Attribute != null
                        && x.Attribute.OutputFormat == format
                        && x.Attribute.SupportedPlatforms.Contains(platform))
            .OrderBy(x => x.Attribute!.Fallback)
            .ThenBy(x => x.Type.Name, StringComparer.Ordinal)
            .Select(x => (IEncoder)Activator.CreateInstance(x.Type)!)
            .ToList();
    }
}