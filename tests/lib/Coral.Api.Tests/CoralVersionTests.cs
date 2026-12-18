using Coral.Configuration;
using Xunit;

namespace Coral.Api.Tests;

/// <summary>Coral's version rule (docs/versioning.md): an app on X.Y works with a server on X.Z when Z >= Y.</summary>
public class CoralVersionTests
{
    [Theory]
    [InlineData("1.2.3", 1, 2, 3)]
    [InlineData("v1.2.3", 1, 2, 3)]
    [InlineData(" 10.0.12 ", 10, 0, 12)]
    [InlineData("1.2.3-beta.1", 1, 2, 3)]
    [InlineData("1.2.3+4e4eeea", 1, 2, 3)]
    public void TryParse_Versions(string text, int major, int minor, int patch)
    {
        Assert.True(CoralVersion.TryParse(text, out var v));
        Assert.Equal(new CoralVersion(major, minor, patch), v);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1.2")]
    [InlineData("1.2.3.4")]
    [InlineData("a.b.c")]
    [InlineData("1.-2.3")]
    [InlineData("nightly")]
    public void TryParse_NotAVersion(string? text) => Assert.False(CoralVersion.TryParse(text, out _));

    [Theory]
    [InlineData("1.1.0", "1.0.0", true)]
    [InlineData("1.0.1", "1.0.0", true)]
    [InlineData("2.0.0", "1.9.9", true)]
    [InlineData("1.10.0", "1.9.0", true)]
    [InlineData("1.0.0", "1.0.0", false)]
    [InlineData("0.9.0", "1.0.0", false)]
    public void IsNewerThan(string a, string b, bool newer) => Assert.Equal(newer, V(a).IsNewerThan(V(b)));

    [Theory]
    [InlineData("1.3.0", "1.3.0", true)]
    [InlineData("1.5.2", "1.3.0", true)]
    [InlineData("1.3.0", "1.3.7", true)]
    [InlineData("1.2.9", "1.3.0", false)]
    [InlineData("2.0.0", "1.3.0", false)]
    [InlineData("1.3.0", "2.0.0", false)]
    public void Supports_SameMajorAndAtLeastTheAppsMinor(string server, string app, bool works) =>
        Assert.Equal(works, V(server).Supports(V(app)));

    private static CoralVersion V(string s) => CoralVersion.TryParse(s, out var v) ? v : throw new ArgumentException(s);
}
