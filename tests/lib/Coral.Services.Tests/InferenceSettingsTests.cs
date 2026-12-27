using Coral.Configuration.Models;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>How many tracks a new install analyses at once.</summary>
public class InferenceSettingsTests
{
    [Theory]
    [InlineData(1, 16384, 1)]
    [InlineData(2, 16384, 1)]
    [InlineData(8, 16384, 4)]
    [InlineData(20, 65536, 10)]
    [InlineData(64, 65536, 32)]
    [InlineData(8, 3800, 4)] // a NAS with 4 GB
    [InlineData(8, 1536, 3)] // a container with a 2 GB limit
    [InlineData(20, 4096, 8)]
    [InlineData(4, 256, 1)]
    public void DefaultConcurrentInstances_FitsTheProcessorsAndTheMemory(int processors, long megabytes, int expected) =>
        Assert.Equal(expected, InferenceSettings.DefaultConcurrentInstances(processors, megabytes * 1024 * 1024));

    [Fact]
    public void NewSettings_UseThisMachinesDefault() =>
        Assert.Equal(InferenceSettings.DefaultConcurrentInstances(Environment.ProcessorCount,
                GC.GetGCMemoryInfo().TotalAvailableMemoryBytes),
            new InferenceSettings().MaxConcurrentInstances);

    [Fact]
    public void StoredValue_IsKept()
    {
        var config = System.Text.Json.JsonSerializer.Deserialize<ServerConfiguration>(
            """{ "Inference": { "MaxConcurrentInstances": 4 } }""")!;

        Assert.Equal(4, config.Inference.MaxConcurrentInstances);
    }
}
