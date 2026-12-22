using System.Diagnostics;

namespace Coral.Encoders;

/// <summary>What <see cref="BundledPrograms.UseOwn"/> found in the app's folder.</summary>
/// <param name="Folder">The folder it looked in.</param>
/// <param name="Found">The folder has ffmpeg and ffprobe (a release zip or a Desktop package).</param>
/// <param name="Used">They start, and the folder is first on PATH.</param>
/// <param name="Problem">Why they are not used, when they were found but don't start.</param>
public sealed record BundledProgramsResult(string Folder, bool Found, bool Used, string? Problem);

/// <summary>
/// The ffmpeg and ffprobe a release ships next to the server (Coral's own build, src/tools/libmpv-build). Everything
/// runs them by name from PATH, so the folder goes first on PATH, but only when both start: on Linux with a glibc
/// older than the one they were built for, the ffmpeg already on PATH keeps working.
/// </summary>
public static class BundledPrograms
{
    public static readonly string[] Programs = ["ffmpeg", "ffprobe"];
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(5);

    /// <summary>The result of the last <see cref="UseOwn"/>, for the server's start log.</summary>
    public static BundledProgramsResult? Last { get; private set; }

    /// <summary>
    /// Puts <paramref name="folder"/> (the app's folder by default) first on PATH when it has ffmpeg and ffprobe and
    /// both run <c>-version</c>. Otherwise PATH stays as it is.
    /// </summary>
    public static BundledProgramsResult UseOwn(string? folder = null)
    {
        folder = Path.GetFullPath(folder ?? AppContext.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var files = Programs.Select(p => Path.Combine(folder, OperatingSystem.IsWindows() ? p + ".exe" : p)).ToList();
        BundledProgramsResult result;
        if (!files.All(File.Exists))
        {
            result = new(folder, false, false, null);
        }
        else if (files.Select(Starts).FirstOrDefault(problem => problem != null) is { } problem)
        {
            result = new(folder, true, false, problem);
        }
        else
        {
            PutFirstOnPath(folder);
            result = new(folder, true, true, null);
        }
        Last = result;
        return result;
    }

    private static void PutFirstOnPath(string folder)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        var first = path.Split(Path.PathSeparator).FirstOrDefault()?.Trim('"').TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (string.Equals(first, folder, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            return;
        Environment.SetEnvironmentVariable("PATH", path.Length == 0 ? folder : folder + Path.PathSeparator + path);
    }

    /// <summary>Null when the program runs <c>-version</c> and exits with 0; otherwise why not.</summary>
    private static string? Starts(string file)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(file, "-version")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            if (process is null) return $"{Path.GetFileName(file)} did not start";
            // Read both streams, so a full pipe can't stop it; the first line of stderr says why it failed.
            _ = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(StartTimeout))
            {
                process.Kill(entireProcessTree: true);
                return $"{Path.GetFileName(file)} -version did not exit within {StartTimeout.TotalSeconds:0} s";
            }
            if (process.ExitCode == 0) return null;
            var reason = error.Wait(TimeSpan.FromSeconds(1)) ? error.Result.Trim().Split('\n')[0].Trim() : "";
            return reason.Length > 0
                ? $"{Path.GetFileName(file)} exited with {process.ExitCode}: {reason}"
                : $"{Path.GetFileName(file)} exited with {process.ExitCode}";
        }
        catch (Exception e)
        {
            return $"{Path.GetFileName(file)}: {e.Message}";
        }
    }
}
