using System.Globalization;

namespace Coral.Configuration;

/// <summary>
/// A Coral version, major.minor.patch (docs/versioning.md). An app on X.Y works with a server on X.Z when Z >= Y;
/// the server's patch and the app's own third number never matter. Coral.Desktop can link this file.
/// </summary>
public sealed record CoralVersion(int Major, int Minor, int Patch) : IComparable<CoralVersion>
{
    /// <summary>"1.2.3", "v1.2.3", "1.2.3-beta.1" or "1.2.3+sha" (the suffix is dropped). Anything else is false.</summary>
    public static bool TryParse(string? text, out CoralVersion version)
    {
        version = new CoralVersion(0, 0, 0);
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = text.Trim();
        if (s.StartsWith('v') || s.StartsWith('V')) s = s[1..];
        var end = s.IndexOfAny(['-', '+']);
        if (end >= 0) s = s[..end];
        var parts = s.Split('.');
        if (parts.Length != 3) return false;
        var n = new int[3];
        for (var i = 0; i < 3; i++)
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out n[i])) return false;
        version = new CoralVersion(n[0], n[1], n[2]);
        return true;
    }

    public int CompareTo(CoralVersion? other) => other is null ? 1
        : Major != other.Major ? Major.CompareTo(other.Major)
        : Minor != other.Minor ? Minor.CompareTo(other.Minor)
        : Patch.CompareTo(other.Patch);

    public bool IsNewerThan(CoralVersion other) => CompareTo(other) > 0;

    /// <summary>True when an app built for <paramref name="app"/>'s major.minor works with this server.</summary>
    public bool Supports(CoralVersion app) => Major == app.Major && Minor >= app.Minor;

    public override string ToString() => $"{Major}.{Minor}.{Patch}";
}
