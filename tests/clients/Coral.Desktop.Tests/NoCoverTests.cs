using Avalonia.Automation;
using Avalonia.Headless.XUnit;
using Coral.Desktop.Views.Controls;

namespace Coral.Desktop.Tests;

/// <summary>A release without artwork shows "No cover"; the player bar with nothing playing shows the plain tile.</summary>
[Collection(nameof(Snapshots))]
public class NoCoverTests
{
    [AvaloniaFact]
    public void NoSourceIsNoCover()
    {
        var cover = new Cover();
        cover.Source = new Uri("http://203.0.113.5/a.jpg");
        cover.Source = null;
        Assert.True(cover.NoCover);
        Assert.Equal("No cover", AutomationProperties.GetName(cover));
    }

    [AvaloniaFact]
    public void NothingPlayingIsThePlainTile()
    {
        var cover = new Cover { EmptyIsNoCover = false };
        Assert.False(cover.NoCover);
        Assert.Null(AutomationProperties.GetName(cover));
    }

    [AvaloniaFact]
    public void LoadingIsNotNoCover()
    {
        var cover = new Cover { Source = new Uri("http://203.0.113.5/a.jpg") };
        Assert.False(cover.NoCover);
        Assert.Null(AutomationProperties.GetName(cover));
    }
}
