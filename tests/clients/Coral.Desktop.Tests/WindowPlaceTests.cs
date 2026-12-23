using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Coral.Desktop.Services;
using Avalonia.Threading;

namespace Coral.Desktop.Tests;

/// <summary>The main window opens where it was closed, on a screen that is still there.</summary>
[Collection(nameof(Snapshots))]
public class WindowPlaceTests
{
    private static readonly Size Minimum = new(768, 640);
    private static readonly WindowPlace.Screen Main = new(new PixelRect(0, 0, 1920, 1040), 1);
    private static readonly WindowPlace.Screen Left = new(new PixelRect(-2560, 0, 2560, 1400), 1.25);

    [Fact]
    public void AVisiblePlaceStays()
    {
        var place = new WindowPlace(300, 100, 1200, 800);
        Assert.Equal(place, place.Fit([Main, Left], Minimum));
        var other = new WindowPlace(-2000, 50, 1200, 800, Maximized: true);
        Assert.Equal(other, other.Fit([Main, Left], Minimum));
        // Half off the side is still easy to grab.
        var partly = new WindowPlace(1500, 200, 1200, 800);
        Assert.Equal(partly, partly.Fit([Main], Minimum));
    }

    [Theory]
    [InlineData(-2000, 50)] // on a screen that is gone
    [InlineData(1900, 100)] // a sliver at the right edge
    [InlineData(300, -500)] // the top strip above the screen
    [InlineData(300, 1035)]
    public void APlaceThatCantBeGrabbedMovesToTheMiddle(int x, int y) =>
        Assert.Equal(new WindowPlace(360, 120, 1200, 800, true), new WindowPlace(x, y, 1200, 800, true).Fit([Main], Minimum));

    [Fact]
    public void ALargeWindowShrinksToItsScreen()
    {
        var small = new WindowPlace.Screen(new PixelRect(0, 0, 1366, 728), 1);
        Assert.Equal(new WindowPlace(0, 0, 1366, 728), new WindowPlace(100, 40, 1800, 1000).Fit([small], Minimum));
        // Never under the minimum, also on a tiny screen.
        var tiny = new WindowPlace.Screen(new PixelRect(0, 0, 640, 480), 1);
        Assert.Equal(new WindowPlace(0, 0, 768, 640), new WindowPlace(0, 0, 900, 700).Fit([tiny], Minimum));
    }

    [AvaloniaFact]
    public async Task TheNextStartOpensTheWindowWhereItWas()
    {
        var store = new PreferencesStore(Path.Combine(TestTemp.Root, "window-place", Guid.NewGuid().ToString("N")));
        var first = new Views.MainWindow { DataContext = (await ViewShell.Create(preferences: store)).Shell };
        first.Show();
        first.Position = new PixelPoint(140, 90);
        first.Width = 1100;
        first.Height = 760;
        Dispatcher.UIThread.RunJobs();
        first.Close();
        Assert.Equal(new WindowPlace(140, 90, 1100, 760), store.Load().Window);

        var second = new Views.MainWindow { DataContext = (await ViewShell.Create(preferences: store)).Shell };
        second.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(new PixelPoint(140, 90), second.Position);
        Assert.Equal(new Size(1100, 760), second.ClientSize);
        second.WindowState = WindowState.Maximized;
        second.Close();
        Assert.Equal(new WindowPlace(140, 90, 1100, 760, Maximized: true), store.Load().Window);

        var third = new Views.MainWindow { DataContext = (await ViewShell.Create(preferences: store)).Shell };
        Assert.Equal(WindowState.Maximized, third.WindowState);
        third.Close();
    }
}
