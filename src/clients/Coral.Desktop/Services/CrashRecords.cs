using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Xml.Linq;

namespace Coral.Desktop.Services;

/// <summary>
/// The system's own record of a crash. It is the proof that native code (libmpv, Skia) ended Coral: .NET sees nothing
/// then. No system records a kill, a power cut or a log out here.
/// </summary>
internal static class CrashRecords
{
    /// <summary>For tests: replaces the system's records.</summary>
    internal static Func<Run, Task<string?>>? Override { get; set; }

    /// <summary>What the system recorded about the crash of <paramref name="run"/>, for the log. Null when there is nothing.</summary>
    public static async Task<string?> Find(Run run)
    {
        try
        {
            if (Override is { } fake) return await fake(run);
            // Reading can take a moment, and the window has just opened.
            return await Task.Run(async () =>
                OperatingSystem.IsWindows() ? FromEventLog(run)
                : OperatingSystem.IsMacOS() ? FromReports(run, MacReports)
                : OperatingSystem.IsLinux() ? await FromCoredumpctl(run)
                : null);
        }
        catch (Exception e)
        {
            Guard.Log("couldn't look for a crash of the last run", e);
            return null;
        }
    }

    // MARK: Windows

    /// <summary>The Application log's "Application Error" events (id 1000). Every user may read them.</summary>
    [SupportedOSPlatform("windows")]
    private static string? FromEventLog(Run run)
    {
        var since = run.Started.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
        using var reader = new EventLogReader(new EventLogQuery("Application", PathType.LogName,
            $"*[System[Provider[@Name='Application Error'] and EventID=1000 and TimeCreated[@SystemTime>='{since}']]]"));
        while (reader.ReadEvent() is { } record)
            using (record)
                if (FromEvent(record.ToXml(), run.ProcessId) is { } found) return found;
        return null;
    }

    /// <summary>
    /// The event's data has names on Windows 11 and only an order on Windows 10: the program, its version and time, the
    /// module, its version and time, the exception code, the offset, the process id. The id is hexadecimal.
    /// </summary>
    internal static string? FromEvent(string xml, int processId)
    {
        var data = XElement.Parse(xml).Descendants().Where(d => d.Name.LocalName == "Data").ToList();
        string? Value(string name, int index) =>
            (data.FirstOrDefault(d => (string?)d.Attribute("Name") == name) ?? data.ElementAtOrDefault(index))?.Value;
        var id = Value("ProcessId", 8) ?? "";
        if (id.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) id = id[2..];
        return int.TryParse(id, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var found) && found == processId
            ? $"exception {Value("ExceptionCode", 6)} in {Value("ModuleName", 3)} (Windows event log)"
            : null;
    }

    // MARK: macOS

    private static string MacReports =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Logs", "DiagnosticReports");

    internal static string? FromReports(Run run, string folder) => !Directory.Exists(folder) ? null :
        new DirectoryInfo(folder).EnumerateFiles("*.ips").Where(f => f.LastWriteTimeUtc >= run.Started.UtcDateTime)
            .FirstOrDefault(f => IsCrashReport(File.ReadAllText(f.FullName), run.ProcessId)) is { } report ? report.FullName : null;

    /// <summary>An .ips file is one line of JSON about the report, then the report in JSON. A crash has the type 309.</summary>
    internal static bool IsCrashReport(string text, int processId)
    {
        var line = text.IndexOf('\n');
        if (line < 0) return false;
        try
        {
            using var about = JsonDocument.Parse(text[..line]);
            if (!about.RootElement.TryGetProperty("bug_type", out var type) || type.ValueKind != JsonValueKind.String || type.GetString() != "309") return false;
            using var report = JsonDocument.Parse(text[line..]);
            return report.RootElement.TryGetProperty("pid", out var id) && id.TryGetInt32(out var found) && found == processId;
        }
        catch (JsonException e)
        {
            Guard.Log("a crash report that isn't JSON", e);
            return false;
        }
    }

    // MARK: Linux

    /// <summary>systemd's list of crashes, on the systems that keep one. It exits with 1 when it has none.</summary>
    private static async Task<string?> FromCoredumpctl(Run run)
    {
        if (!OnPath("coredumpctl")) return null;
        using var process = Process.Start(new ProcessStartInfo("coredumpctl",
            ["list", "--json=short", "--no-pager", $"--since=@{run.Started.ToUnixTimeSeconds()}", $"COREDUMP_PID={run.ProcessId}"])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        })!;
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try
        {
            var errors = process.StandardError.ReadToEndAsync(limit.Token);
            var list = await process.StandardOutput.ReadToEndAsync(limit.Token);
            await errors;
            await process.WaitForExitAsync(limit.Token);
            return process.ExitCode == 0 ? FromList(list, run.ProcessId) : null;
        }
        catch (OperationCanceledException)
        {
            process.Kill();
            throw new TimeoutException("coredumpctl didn't answer in 20 s");
        }
    }

    /// <summary>The signals of a crash (signal.h). A user can make a program dump its core with others, such as SIGQUIT.</summary>
    private static readonly Dictionary<int, string> CrashSignals =
        new() { [4] = "SIGILL", [5] = "SIGTRAP", [6] = "SIGABRT", [7] = "SIGBUS", [8] = "SIGFPE", [11] = "SIGSEGV" };

    internal static string? FromList(string json, int processId)
    {
        using var list = JsonDocument.Parse(json);
        foreach (var dump in list.RootElement.EnumerateArray())
            if (dump.GetProperty("pid").GetInt32() == processId && CrashSignals.TryGetValue(dump.GetProperty("sig").GetInt32(), out var signal))
                return $"{signal} (coredumpctl info {processId})";
        return null;
    }

    internal static bool OnPath(string program) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Any(d => d.Length > 0 && File.Exists(Path.Combine(d, program)));
}
