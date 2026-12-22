using System.Diagnostics;

namespace Coral.Encoders;

/// <summary>What <see cref="BundledPrograms.UseOwn"/> found in the app's folder.</summary>
/// <param name="Folder">The folder it looked in.</param>
/// <param name="Found">The folder has ffmpeg and ffprobe (a release zip or a Desktop package).</param>
/// <param name="Used">They start, and the folder is first on PATH.</param>
/// <param name="Problem">Why they are not used, when they were found but one fails to start or exits with an error.</param>
/// <param name="Slow">The programs whose <c>-version</c> did not end in time. They are still used: a first start can wait
/// for a virus scan (Windows) or a slow SD card.</param>
public sealed record BundledProgramsResult(string Folder, bool Found, bool Used, string? Problem, string? Slow = null);

/// <summary>How one program's <c>-version</c> went: null Problem and false Slow when it ran and exited with 0.</summary>
internal sealed record ProgramStart(string Name, string? Problem, bool Slow);

/// <summary>
/// The ffmpeg and ffprobe a release ships next to the server (Coral's own build, src/tools/libmpv-build). Everything
/// runs them by name from PATH, so the folder goes first on PATH, unless one fails to start or exits with an error: on
/// Linux with a glibc older than the one they were built for, the ffmpeg already on PATH keeps working. A program that
/// is only slow to answer is still used.
/// </summary>
public static class BundledPrograms
{
    public static readonly string[] Programs = ["ffmpeg", "ffprobe"];
    /// <summary>How long a start check waits. Longer only delays the server's start; a slow program is still used.</summary>
    public static TimeSpan StartTimeout { get; set; } = TimeSpan.FromSeconds(20);

    /// <summary>The result of the last <see cref="UseOwn"/>, for the server's start log.</summary>
    public static BundledProgramsResult? Last { get; private set; }

    /// <summary>
    /// Puts <paramref name="folder"/> (the app's folder by default) first on PATH when it has ffmpeg and ffprobe and
    /// neither fails to run <c>-version</c>. Both are checked at the same time, for at most <see cref="StartTimeout"/>.
    /// Otherwise PATH stays as it is.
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
        else
        {
            var starts = Task.WhenAll(files.Select(file => Task.Run(() => Start(file)))).GetAwaiter().GetResult();
            var slow = starts.Where(s => s.Slow).Select(s => s.Name).ToList();
            if (starts.FirstOrDefault(s => s.Problem != null) is { Problem: { } problem })
            {
                result = new(folder, true, false, problem);
            }
            else
            {
                PutFirstOnPath(folder);
                result = new(folder, true, true, null, slow.Count > 0 ? string.Join(" and ", slow) : null);
            }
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

    /// <summary>Runs <c>-version</c>: it failed to start, exited with an error, or did not end in time.</summary>
    private static ProgramStart Start(string file)
    {
        var name = Path.GetFileName(file);
        try
        {
            using var process = Process.Start(new ProcessStartInfo(file, "-version")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            if (process is null) return new(name, $"{name} did not start", false);
            // Read both streams, so a full pipe can't stop it; the first line of stderr says why it failed.
            _ = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(StartTimeout))
            {
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                return new(name, null, true);
            }
            if (process.ExitCode == 0) return new(name, null, false);
            var reason = error.Wait(TimeSpan.FromSeconds(1)) ? error.Result.Trim().Split('\n')[0].Trim() : "";
            return new(name, reason.Length > 0
                ? $"{name} exited with {process.ExitCode}: {reason}"
                : $"{name} exited with {process.ExitCode}", false);
        }
        catch (Exception e)
        {
            return new(name, $"{name}: {e.Message}", false);
        }
    }
}
