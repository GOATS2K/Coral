using Coral.Configuration.Models;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>How many tracks a new install analyses at once.</summary>
public class InferenceSettingsTests
{
    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(4, 2)]
    [InlineData(8, 4)]
    [InlineData(20, 10)]
    [InlineData(64, 32)]
    public void DefaultConcurrentInstances_IsHalfTheProcessors(int processors, int expected) =>
        Assert.Equal(expected, InferenceSettings.DefaultConcurrentInstances(processors));

    [Fact]
    public void NewSettings_UseThisMachinesDefault() =>
        Assert.Equal(InferenceSettings.DefaultConcurrentInstances(Environment.ProcessorCount),
            new InferenceSettings().MaxConcurrentInstances);

    [Fact]
    public void StoredValue_IsKept()
    {
        var config = System.Text.Json.JsonSerializer.Deserialize<ServerConfiguration>(
            """{ "Inference": { "MaxConcurrentInstances": 4 } }""")!;

        Assert.Equal(4, config.Inference.MaxConcurrentInstances);
    }
}
