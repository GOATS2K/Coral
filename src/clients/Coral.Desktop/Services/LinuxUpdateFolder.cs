using System.Runtime.Versioning;
using Velopack.Locators;

namespace Coral.Desktop.Services;

/// <summary>
/// Linux: updates download to the user's own cache. Velopack's folder, /var/tmp/velopack, is shared by all users of the
/// computer: a second user couldn't update, and whoever may write there could swap a package after its check.
/// </summary>
[SupportedOSPlatform("linux")]
internal sealed class LinuxUpdateFolder(string folder) : LinuxVelopackLocator(null, null)
{
    private const UnixFileMode OnlyTheUser = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    /// <summary>Velopack also gives this folder to its program that installs the update.</summary>
    public override string? PackagesDir => Make(folder);

    internal static string Make(string folder)
    {
        Directory.CreateDirectory(folder);
        // Also a folder that was there: the mode of a new one follows the user's umask (775 on Ubuntu).
        File.SetUnixFileMode(folder, OnlyTheUser);
        return folder;
    }
}
