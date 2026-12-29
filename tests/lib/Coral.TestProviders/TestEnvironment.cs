using System.Globalization;

namespace Coral.TestProviders;

/// <summary>
/// Gives a test run its own data folder, so tests never write to /config and /data (in a container) or the developer's
/// real Coral folder. Each test project that uses these providers calls <see cref="UseScratchDataFolder"/> from a
/// [ModuleInitializer], before any test reads ApplicationConfiguration.
/// </summary>
public static class TestEnvironment
{
    private const string DataVariable = "CORAL_Paths__Data";

    /// <summary>True when the user set CORAL_Paths__Data themselves (opt-in tests, like the transcoder's, run then).</summary>
    public static bool UserSetDataFolder { get; private set; }

    private static bool _initialised;

    public static void UseScratchDataFolder()
    {
        if (_initialised) return;
        _initialised = true;
        // As the server does at its start.
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;

        UserSetDataFolder = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(DataVariable));
        if (UserSetDataFolder) return;

        var folder = Path.Combine(Path.GetTempPath(), $"coral-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        Environment.SetEnvironmentVariable(DataVariable, folder);
    }
}
