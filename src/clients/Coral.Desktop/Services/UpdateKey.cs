using System.Reflection;
using System.Security.Cryptography;

namespace Coral.Desktop.Services;

/// <summary>
/// The public key that signs Coral Desktop's update feeds (an ECDSA P-256 key, base64 of its SubjectPublicKeyInfo).
/// The app reads it only from its own assembly: no setting, variable or argument adds or replaces it.
/// </summary>
public static class UpdateKey
{
    /// <summary>
    /// The release key. The private half is the <c>UPDATE_FEED_KEY</c> secret of the <c>release</c> environment. Empty
    /// until the user makes the pair: a build without a key never updates itself, and a v* tag fails to publish.
    /// Make it with <c>openssl ec -in key.pem -pubout -outform DER | base64 -w0</c>.
    /// </summary>
    public const string Release = "";

    /// <summary>The metadata name CI's update test sets on its older test package (<c>-p:CoralUpdateKey=…</c>).</summary>
    public const string MetadataKey = "CoralUpdateKey";

    /// <summary>This build's key, or null when it has none.</summary>
    public static string? Current { get; } = Of(typeof(UpdateKey).Assembly);

    internal static string? Of(Assembly assembly) =>
        assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == MetadataKey)?.Value is { Length: > 0 } baked
            ? baked.Trim()
            : Release.Length > 0 ? Release : null;

    /// <summary>The first 16 hex digits of the key's SHA-256, or "none" (printed by --check-package for CI).</summary>
    public static string Fingerprint(string? key) =>
        key is null ? "none" : Convert.ToHexString(SHA256.HashData(Convert.FromBase64String(key)))[..16].ToLowerInvariant();

    /// <summary>True when <paramref name="signature"/> (DER, as openssl writes it) signs <paramref name="data"/> with <paramref name="key"/>.</summary>
    public static bool Verify(string key, byte[] data, byte[] signature)
    {
        try
        {
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(key), out _);
            return ecdsa.VerifyData(data, signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        }
        catch (Exception e) when (e is CryptographicException or FormatException)
        {
            return false;
        }
    }
}
