using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;
using Coral.Desktop.Views.Controls;

namespace Coral.Desktop.Tests;

/// <summary>The desktop values that follow the platform or the window (#230).</summary>
[Collection(nameof(Snapshots))]
public class PlatformDesignTests
{
    [Theory]
    [InlineData(1200, 6)] // 1440 wide
    [InlineData(840, 4)]  // 1440 with Up next open
    [InlineData(784, 4)]  // the 1024 minimum
    [InlineData(1680, 9)] // 1920 wide
    public void CardColumnsFillTheContentWidth(double width, int columns) => Assert.Equal(columns, ShellViewModel.Columns(width));

    [AvaloniaFact]
    public void DialogButtonsPutThePrimaryFirstOnWindowsOnly()
    {
        try
        {
            foreach (var windows in new[] { false, true })
            {
                Chrome.ForceWindows = windows;
                var row = new DialogButtons();
                row.Children.Add(new Button { Content = "Cancel" });
                row.Children.Add(new Button { Content = "Save" });
                var window = new Window { Content = row };
                window.Show();
                window.Close();
                var order = row.Children.Select(c => ((Button)c).Content as string).ToList();
                Assert.Equal(windows || OperatingSystem.IsWindows() ? ["Save", "Cancel"] : new[] { "Cancel", "Save" }, order);
            }
        }
        finally
        {
            Chrome.ForceWindows = false;
        }
    }
}
