using System.Globalization;
using System.Reflection;

namespace Coral.Configuration;

/// <summary>
/// A build's version (the repo's VERSION file), its commit and the commit's date (Settings › About). The commit and
/// date are null for a build without git. Coral.Desktop links this file.
/// </summary>
public sealed record BuildInfo(string Version, string? Commit, DateTimeOffset? Date)
{
    /// <summary>The build of an assembly: its informational version (0.2.0+&lt;sha&gt;) and its CoralCommitDate metadata.</summary>
    public static BuildInfo Of(Assembly assembly) => Parse(
        assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString(3) ?? "0.0.0",
        assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "CoralCommitDate")?.Value);

    /// <summary>"0.2.0+4e4eeea…" and "2026-12-16T10:00:00+01:00" → 0.2.0, 4e4eeea…, the date. Each part may be missing.</summary>
    public static BuildInfo Parse(string informationalVersion, string? date)
    {
        var plus = informationalVersion.IndexOf('+');
        var version = plus < 0 ? informationalVersion : informationalVersion[..plus];
        var commit = plus < 0 ? null : informationalVersion[(plus + 1)..];
        if (string.IsNullOrWhiteSpace(commit) || !commit.All(Uri.IsHexDigit)) commit = null;
        DateTimeOffset? when = DateTimeOffset.TryParse(date, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
        return new BuildInfo(version.Trim(), commit, when);
    }

    /// <summary>"0.2.0 · 4e4eeea · 16 Dec 2026": the version, the short commit and the date (this computer's day).</summary>
    public static string Text(string version, string? commit, DateTimeOffset? date) => string.Join(" · ",
        new[]
        {
            version,
            commit is { Length: > 0 } c ? c[..Math.Min(7, c.Length)] : null,
            date?.ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture),
        }.Where(s => !string.IsNullOrEmpty(s)));

    public override string ToString() => Text(Version, Commit, Date);
}
