using Velopack;
using Velopack.Locators;

namespace Coral.Desktop.Services;

/// <summary>Starts Coral again after it closes, with Velopack's own program (Update.exe, UpdateMac or UpdateNix).</summary>
public static class AppRestart
{
    /// <summary>
    /// That program waits until this process has ended, so its locks and files are free, then starts Coral with the same
    /// environment. The caller closes Coral. False, with nothing started, for a copy Velopack didn't install (a
    /// development build), or when the program didn't start: then the user has to start Coral.
    /// </summary>
    /// <param name="locator">For tests; the app's own by default.</param>
    public static bool StartAgainOnExit(IVelopackLocator? locator = null)
    {
        try
        {
            locator ??= VelopackLocator.Current;
            if (locator.UpdateExePath is not { } program || !File.Exists(program))
            {
                Console.Error.WriteLine("[Coral] can't restart by itself: this copy was not installed by Coral's installer");
                return false;
            }
            UpdateExe.Start(locator, locator.Process.GetCurrentProcessId());
            return true;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[Coral] can't restart by itself: {e.Message}");
            return false;
        }
    }
}
