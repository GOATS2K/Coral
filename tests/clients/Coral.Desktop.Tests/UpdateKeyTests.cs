using System.Diagnostics;
using System.Security.Cryptography;
using Coral.Desktop.Services;

namespace Coral.Desktop.Tests;

/// <summary>
/// The update feed's public keys (Services/UpdateKey.cs), pinned by the SHA-256 of their DER form as the user gave
/// them (2026-12-22): a key changed by accident would make every installed Coral refuse the release feeds.
/// </summary>
public class UpdateKeyTests
{
    private const string Current = "b8de01e526c5dec5103ac95df4e13cc66c32b0e105382e70471c3264d7d5ed2a";
    private const string Spare = "397ac8301b4ceaad7d2ca03dc172beeaf31398c6b65e75c0732c4c4ed4123efd";

    private static string Sha256(string pem)
    {
        using var key = ECDsa.Create();
        key.ImportFromPem(pem);
        Assert.Equal(256, key.KeySize);
        Assert.Equal(ECCurve.NamedCurves.nistP256.Oid.Value, key.ExportParameters(false).Curve.Oid.Value);
        return Convert.ToHexString(SHA256.HashData(key.ExportSubjectPublicKeyInfo())).ToLowerInvariant();
    }

    [Fact]
    public void TheReleaseKeysAreTheCurrentAndTheSpare() =>
        Assert.Equal([Current, Spare], UpdateKey.Release.Select(Sha256));

    /// <summary>The release job (sign-feed.sh check) compares UPDATE_FEED_KEY with the key it reads from UpdateKey.cs: the current one.</summary>
    [Fact]
    public void TheReleaseJobReadsTheCurrentKey()
    {
        if (OperatingSystem.IsWindows()) return;
        var repo = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(repo, "Coral.sln"))) repo = Path.GetDirectoryName(repo)!;
        var start = new ProcessStartInfo("bash")
        {
            RedirectStandardOutput = true, RedirectStandardError = true,
            ArgumentList = { Path.Combine(repo, "src/clients/Coral.Desktop/Packaging/sign-feed.sh"), "release-key",
                Path.Combine(repo, "src/clients/Coral.Desktop/Services/UpdateKey.cs") },
        };
        using var process = Process.Start(start)!;
        var pem = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
        Assert.Equal(Current, Sha256(pem));
    }
}
