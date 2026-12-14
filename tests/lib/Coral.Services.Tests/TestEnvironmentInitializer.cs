using System.Runtime.CompilerServices;
using Coral.TestProviders;

namespace Coral.Services.Tests;

internal static class TestEnvironmentInitializer
{
    /// <summary>A scratch data folder for this test run (see <see cref="TestEnvironment"/>).</summary>
    [ModuleInitializer]
    internal static void Initialise() => TestEnvironment.UseScratchDataFolder();
}
