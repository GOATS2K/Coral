using Xunit;

namespace Coral.Services.Tests;

/// <summary>Whether ffmpeg and ffprobe are on PATH; tests that run them are skipped, not failed, without them.</summary>
internal static class Ffmpeg
{
    private static readonly Lazy<bool> Available = new(() => OnPath("ffmpeg") && OnPath("ffprobe"));

    public static void SkipUnlessInstalled() =>
        Skip.IfNot(Available.Value, "ffmpeg and ffprobe must be on PATH to run this test.");

    private static bool OnPath(string program)
    {
        var names = OperatingSystem.IsWindows() ? [program + ".exe"] : new[] { program };
        return (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Any(dir => names.Any(name => File.Exists(Path.Combine(dir, name))));
    }
}
