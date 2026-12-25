using System.Reflection;
using System.Security.Cryptography;

namespace Coral.Desktop.Services;

/// <summary>
/// The public keys that sign Coral Desktop's update feeds: ECDSA P-256, SubjectPublicKeyInfo PEM
/// ("-----BEGIN PUBLIC KEY-----"). A feed counts when one of them verifies its signature, so the spare key can take
/// over without an app that rejects its feeds. The app reads keys only from its own assembly: no setting, variable
/// or argument adds or replaces one.
/// </summary>
public static class UpdateKey
{
    /// <summary>
    /// The release keys: the current one first, then the spare. The private half of the current one is the
    /// <c>UPDATE_FEED_KEY</c> secret of the <c>release</c> environment (PKCS#8 PEM); the user keeps the spare's private
    /// half offline. A v* tag fails to publish when the secret's public key is not the current one
    /// (Packaging/sign-feed.sh check). UpdateKeyTests pins both by the SHA-256 of their DER form, so a key never
    /// changes by accident.
    /// </summary>
    public static readonly string[] Release =
    [
        // Current (SHA-256 b8de01e526c5dec5103ac95df4e13cc66c32b0e105382e70471c3264d7d5ed2a)
        """
        -----BEGIN PUBLIC KEY-----
        MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEkwV7ycbfLwAtKPG3PZI9IaERzIe+
        +XqLmv8vyf9/jYf2vnxh+HzW9f1G4uevsMRsuI9FoWNrz2C213/y7HTGyw==
        -----END PUBLIC KEY-----
        """,
        // Spare (SHA-256 397ac8301b4ceaad7d2ca03dc172beeaf31398c6b65e75c0732c4c4ed4123efd)
        """
        -----BEGIN PUBLIC KEY-----
        MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEp8NORzl43JhvDjgMTUaDkCgjcP7Y
        IDccoRIq18q3JfT57/9czhm4ymje+eFV6M/VG5jJ49gWmrtYFv8lAftRnQ==
        -----END PUBLIC KEY-----
        """,
    ];

    /// <summary>The metadata name CI's update test sets on its older test package (<c>-p:CoralUpdateKey=…</c>: the PEM's base64 body).</summary>
    public const string MetadataKey = "CoralUpdateKey";

    /// <summary>This build's keys as PEM; empty when it has none.</summary>
    public static IReadOnlyList<string> Current { get; } = Of(typeof(UpdateKey).Assembly);

    internal static IReadOnlyList<string> Of(Assembly assembly) =>
        assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == MetadataKey)?.Value is { Length: > 0 } baked
            ? [Pem(baked.Trim())]
            : Release;

    /// <summary>A PEM from a SubjectPublicKeyInfo's base64 (an MSBuild property can't hold the PEM's lines).</summary>
    internal static string Pem(string base64) => $"-----BEGIN PUBLIC KEY-----\n{base64}\n-----END PUBLIC KEY-----";

    /// <summary>The first 16 hex digits of the current key's SubjectPublicKeyInfo SHA-256, or "none" (printed by --check-package for CI).</summary>
    public static string Fingerprint(IReadOnlyList<string> keys)
    {
        if (keys.Count == 0) return "none";
        using var ecdsa = ECDsa.Create();
        ecdsa.ImportFromPem(keys[0]);
        return Convert.ToHexString(SHA256.HashData(ecdsa.ExportSubjectPublicKeyInfo()))[..16].ToLowerInvariant();
    }

    /// <summary>True when <paramref name="signature"/> (DER, RFC 3279, as openssl writes it) signs <paramref name="data"/> with one of <paramref name="keys"/>.</summary>
    public static bool Verify(IReadOnlyList<string> keys, byte[] data, byte[] signature) => keys.Any(k => Verify(k, data, signature));

    public static bool Verify(string pem, byte[] data, byte[] signature)
    {
        try
        {
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportFromPem(pem);
            if (ecdsa.KeySize != 256) return false;
            return ecdsa.VerifyData(data, signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        }
        catch (Exception e) when (e is CryptographicException or ArgumentException)
        {
            Console.Error.WriteLine($"[Coral] updates: couldn't check a signature: {e.Message}");
            return false;
        }
    }
}
