using Coral.Desktop.Services;

namespace Coral.Desktop.Tests;

/// <summary>The rules for the widths of the sidebar and Up next (task 494), the same as Coral.Web's barWidths.test.ts.</summary>
public class BarWidthsTests
{
    [Theory]
    [InlineData(500, 420)]
    [InlineData(261.4, 261)]
    [InlineData(150, 200)]
    [InlineData(138, 200)]
    [InlineData(137, 76)]
    [InlineData(-50, 76)]
    public void TheSidebarKeepsItsLimitsAndSnaps(double width, double shown) => Assert.Equal(shown, BarWidths.Sidebar.Fit(width));

    [Theory]
    [InlineData(900, 560)]
    [InlineData(10, 300)]
    public void UpNextKeepsItsLimits(double width, double shown) => Assert.Equal(shown, BarWidths.UpNext.Fit(width));

    [Fact]
    public void ADragStopsAtTheRoomThereIsButTheMinimumAlwaysFits()
    {
        Assert.Equal(380, BarWidths.Sidebar.Fit(420, 380));
        Assert.Equal(200, BarWidths.Sidebar.Fit(250, 120));
        Assert.Equal(380, BarWidths.Sidebar.Fit(420, 380.9));
        Assert.Equal(380, BarWidths.Sidebar.Step(380, 16, 380.9));
        Assert.Equal(76, BarWidths.Sidebar.Fit(80, 120));
    }

    [Theory]
    [InlineData(240, 16, 256)]
    [InlineData(410, 16, 420)]
    [InlineData(210, -16, 200)]
    [InlineData(200, -16, 76)]
    [InlineData(76, -16, 76)]
    [InlineData(76, 16, 200)]
    public void AnArrowKeyMovesTheSidebar(double width, double by, double to) => Assert.Equal(to, BarWidths.Sidebar.Step(width, by));

    [Theory]
    [InlineData(1500, 420, 560, 420, 560)]
    [InlineData(1280, 420, 560, 420, 440)]
    [InlineData(1100, 420, 560, 380, 300)]
    [InlineData(1099, 420, 560, 319, 360)]
    [InlineData(1024, 420, 560, 244, 360)]
    [InlineData(1100, 76, 560, 76, 560)]
    [InlineData(1211 / 1.1, 420, 560, 380, 300)]
    [InlineData(1280 / 1.1, 240, 560, 240, 503)]
    [InlineData(1200 / 1.1, 420, 560, 310, 360)]
    public void UpNextGivesWayFirstAndTheContentKeepsItsMinimum(double window, double sidebar, double upNext, double shownSidebar, double shownUpNext)
    {
        var shown = BarWidths.Show(window, sidebar, upNext, upNextOpen: true);
        Assert.Equal(new ShownBars(shownSidebar, shownUpNext), shown);
        Assert.True(window - shown.Sidebar - shown.UpNext >= BarWidths.ContentMin);
    }

    [Theory]
    [InlineData("5000", 420)]
    [InlineData("-3", 76)]
    [InlineData("1e999", 240)]
    [InlineData("\"x\"", 240)]
    [InlineData("null", 240)]
    [InlineData("{\"a\":[1]}", 240)]
    public void ABrokenSavedWidthGivesAnAllowedOneAndKeepsTheOtherPreferences(string json, double shown)
    {
        var folder = TestTemp.Dir("bar-widths").FullName;
        File.WriteAllText(Path.Combine(folder, "prefs.json"), $$"""{"sidebarWidth":{{json}},"upNextWidth":410,"volume":33}""");
        var prefs = new PreferencesStore(folder).Load();
        Assert.Equal(shown, BarWidths.Sidebar.Saved(prefs.SidebarWidth));
        Assert.Equal(410, prefs.UpNextWidth);
        Assert.Equal(33, prefs.Volume);
    }
}
