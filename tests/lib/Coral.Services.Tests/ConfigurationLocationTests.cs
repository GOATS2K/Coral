using Coral.Configuration;
using Coral.Database;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>Where config.json and the data go: Docker installs as before, a set CORAL_Paths__Data wins elsewhere.</summary>
public class ConfigurationLocationTests
{
    private const string Shared = "/config";
    private const string Scratch = "/tmp/coral-scratch";

    [Fact]
    public void DockerInstall_NoDataVariable_ConfigStaysInConfigVolume()
    {
        var data = ApplicationConfiguration.DataDirectoryOverrideFor(null, runningInDocker: true, dockerConfigDirectoryExists: true);

        Assert.Null(data);
        Assert.Equal(Shared, ApplicationConfiguration.ConfigurationDirectoryFor(data, Shared));
        Assert.True(ApplicationConfiguration.HasConfigurationLocationFor(data, runningInDocker: true, dockerConfigDirectoryExists: true));
    }

    [Fact]
    public void DockerInstall_WithDataVariable_ConfigStaysInConfigVolume()
    {
        // A compose file that sets CORAL_Paths__Data keeps its config.json (and JWT secret) in /config: no copy.
        var data = ApplicationConfiguration.DataDirectoryOverrideFor("/data", runningInDocker: true, dockerConfigDirectoryExists: true);

        Assert.Null(data);
        Assert.Equal(Shared, ApplicationConfiguration.ConfigurationDirectoryFor(data, Shared));
    }

    [Fact]
    public void ContainerWithoutConfigVolume_WithDataVariable_UsesThatFolderForConfigAndData()
    {
        var data = ApplicationConfiguration.DataDirectoryOverrideFor(Scratch, runningInDocker: true, dockerConfigDirectoryExists: false);

        Assert.Equal(Scratch, data);
        Assert.Equal(Scratch, ApplicationConfiguration.ConfigurationDirectoryFor(data, Shared));
        Assert.True(ApplicationConfiguration.HasConfigurationLocationFor(data, runningInDocker: true, dockerConfigDirectoryExists: false));
    }

    [Fact]
    public void ContainerWithoutConfigVolume_NoDataVariable_HasNoConfigurationLocation()
    {
        var data = ApplicationConfiguration.DataDirectoryOverrideFor(null, runningInDocker: true, dockerConfigDirectoryExists: false);

        Assert.Null(data);
        Assert.False(ApplicationConfiguration.HasConfigurationLocationFor(data, runningInDocker: true, dockerConfigDirectoryExists: false));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData(Scratch, Scratch)]
    public void NotInDocker_DataVariableWins_AsBefore(string? variable, string? expected)
    {
        var data = ApplicationConfiguration.DataDirectoryOverrideFor(variable, runningInDocker: false, dockerConfigDirectoryExists: false);

        Assert.Equal(expected, data);
        Assert.True(ApplicationConfiguration.HasConfigurationLocationFor(data, runningInDocker: false, dockerConfigDirectoryExists: false));
    }

    [Fact]
    public void DesignTimeFactory_WithConfigurationLocation_UsesTheConfiguredDatabase()
    {
        // The test run sets CORAL_Paths__Data (TestEnvironment), so the configured database is in that folder.
        var data = Environment.GetEnvironmentVariable("CORAL_Paths__Data")!;

        Assert.Equal(Path.Combine(data, "coral.db"), CoralDbContextFactory.DatabasePath(hasConfigurationLocation: true));
    }

    [Fact]
    public void DesignTimeFactory_WithoutConfigurationLocation_UsesAScratchFile()
    {
        var path = CoralDbContextFactory.DatabasePath(hasConfigurationLocation: false);

        Assert.Equal(Path.Combine(Path.GetTempPath(), "coral-design-time", "coral.db"), path);
    }
}
