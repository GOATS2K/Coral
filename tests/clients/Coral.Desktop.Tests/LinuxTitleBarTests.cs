using Avalonia.Styling;
using Coral.Desktop.Views;

namespace Coral.Desktop.Tests;

public class LinuxTitleBarTests
{
    private static string Scheme(bool dark) => dark ? "BreezeDark" : "BreezeLight";

    [Fact]
    public void ThePickedThemeGoesToGtkAndKde()
    {
        Assert.Equal(new LinuxTitleBar.Look("dark", "BreezeDark"), LinuxTitleBar.LookFor(ThemeVariant.Dark, ThemeVariant.Dark, Scheme));
        Assert.Equal(new LinuxTitleBar.Look("light", "BreezeLight"), LinuxTitleBar.LookFor(ThemeVariant.Light, ThemeVariant.Light, Scheme));
    }

    /// <summary>KDE's title bar already follows the system, with the user's own colours.</summary>
    [Fact]
    public void MatchSystemLeavesKdesOwnScheme()
    {
        Assert.Equal(new LinuxTitleBar.Look("dark", null), LinuxTitleBar.LookFor(ThemeVariant.Dark, ThemeVariant.Default, Scheme));
        Assert.Equal(new LinuxTitleBar.Look("light", null), LinuxTitleBar.LookFor(ThemeVariant.Light, null, Scheme));
    }

    [Fact]
    public void KdesSchemeIsAFileOnThisComputer()
    {
        const string file = "/usr/share/color-schemes/BreezeDark.colors";
        Assert.Equal(file, LinuxTitleBar.KdeScheme(true, "/opt/share/:/usr/share/", f => f == file));
        Assert.Equal(file, LinuxTitleBar.KdeScheme(true, null, f => f == file));
        Assert.Null(LinuxTitleBar.KdeScheme(true, "/usr/share", _ => false));
    }
}
