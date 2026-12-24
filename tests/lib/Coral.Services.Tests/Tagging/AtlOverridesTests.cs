using Coral.Services.Indexer;
using Coral.Services.Tagging;
using Coral.TestProviders;
using Xunit;

namespace Coral.Services.Tests.Tagging;

/// <summary>Values changed only in Coral reach the scan's own readings of a file, the full date too.</summary>
public class AtlOverridesTests
{
    private static string AnyFlac() => Directory.GetFiles(TestDataRepository.GetTestFolder("Neptune - Discovery - 2022 - FLAC"), "*.flac")[0];

    [Fact]
    public void Apply_ADateOnlyInCoral_IsTheDateTheScanReads()
    {
        var track = AtlFile.Read(AnyFlac());

        AtlOverrides.Apply(track, new Dictionary<string, string?> { ["date"] = "2021-05-14" });

        Assert.Equal("2021-05-14", AtlFile.DateText(track));
        Assert.Equal(2021, track.Year);
    }

    [Fact]
    public void Apply_ADateRemovedInCoral_GivesNoDate()
    {
        var track = AtlFile.Read(AnyFlac());

        AtlOverrides.Apply(track, new Dictionary<string, string?> { ["date"] = null });

        Assert.Null(AtlFile.DateText(track));
    }

    [Fact]
    public void Apply_LabelCatalogueNumberAndUpc_AreWhatTheScanReads()
    {
        var track = AtlFile.Read(AnyFlac());

        AtlOverrides.Apply(track, new Dictionary<string, string?> { ["label"] = "Tide Records", ["catalognumber"] = "TIDE001", ["upc"] = "5054289467998" });

        var release = ReleaseTags.Read(track);
        Assert.Equal("Tide Records", release.Label);
        Assert.Equal("TIDE001", release.CatalogNumber);
        Assert.Equal("5054289467998", release.Upc);
    }

    [Theory]
    [InlineData("CATALOGNUMBER")]
    [InlineData("CATALOG")]
    [InlineData("LABELNO")]
    [InlineData("catalognumber")]
    public void Apply_ACatalogueNumberRemovedInCoral_LeavesNoOtherNameOfIt(string name)
    {
        var track = AtlFile.Read(AnyFlac());
        track.AdditionalFields[name] = "FILE001";

        AtlOverrides.Apply(track, new Dictionary<string, string?> { ["catalognumber"] = null });

        Assert.Null(ReleaseTags.Read(track).CatalogNumber);
    }
}
