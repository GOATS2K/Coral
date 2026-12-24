using Avalonia;
using Avalonia.Input;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views.Controls;

namespace Coral.Desktop.Tests;

/// <summary>Zoom's steps, the screen's limit, what is saved, the toasts and the keys (no views).</summary>
public class ZoomTests
{
    private readonly string _dir = Path.Combine(TestTemp.Root, "coral-zoom-tests", Guid.NewGuid().ToString("N"));

    private ShellViewModel Shell(Preferences? prefs = null)
    {
        var store = new PreferencesStore(_dir);
        if (prefs is not null) store.Save(prefs);
        return new ShellViewModel(new Player(new FakeEngine(), () => null) { Autoplay = false },
            new SessionStore(Path.Combine(_dir, "session")), null, store);
    }

    private double? Saved() => new PreferencesStore(_dir).Load().Zoom;

    [Fact]
    public void ZoomInStepsUpToTwoHundredAndStops()
    {
        var shell = Shell();
        Assert.Equal(1, shell.ShownZoom);
        var seen = new List<string>();
        for (var i = 0; i < 6; i++)
        {
            shell.ZoomIn();
            seen.Add(shell.Toast!.Text);
        }
        Assert.Equal(["110 %", "125 %", "150 %", "175 %", "200 %", "200 %"], seen);
        Assert.Equal(2, shell.ShownZoom);
        Assert.Equal(2, Saved());
    }

    [Fact]
    public void ZoomOutStepsDownToEightyAndResetGoesBack()
    {
        var shell = Shell();
        shell.ZoomOut();
        Assert.Equal("90 %", shell.Toast!.Text);
        shell.ZoomOut();
        shell.ZoomOut();
        Assert.Equal(0.8, shell.ShownZoom);
        Assert.Equal("80 %", shell.Toast!.Text);
        shell.ResetZoom();
        Assert.Equal(1, shell.ShownZoom);
        Assert.Equal("100 %", shell.Toast!.Text);
        Assert.Null(Saved());
    }

    [Fact]
    public void ZoomInStopsAtWhatTheScreenHolds()
    {
        var shell = Shell();
        shell.MaxZoom = 1.5;
        shell.ZoomIn();
        shell.ZoomIn();
        shell.ZoomIn();
        Assert.Equal(1.5, shell.ShownZoom);
        Assert.Equal("150 %", shell.Toast!.Text);
        shell.ZoomIn();
        Assert.Equal(1.5, shell.ShownZoom);
        Assert.Equal("150 %. That is the most this screen can hold.", shell.Toast!.Text);
        Assert.Equal(1.5, Saved());
    }

    [Fact]
    public void ASmallerScreenShowsLessAndKeepsTheChoice()
    {
        var shell = Shell(new Preferences(Zoom: 2));
        var changes = 0;
        shell.PropertyChanged += (_, e) => changes += e.PropertyName == nameof(ShellViewModel.ShownZoom) ? 1 : 0;
        shell.MaxZoom = 1.25;
        Assert.Equal(1.25, shell.ShownZoom);
        Assert.Equal(2, shell.Zoom);
        Assert.Equal(2, Saved());
        Assert.Equal(1, changes);
        // Back on the larger screen.
        shell.MaxZoom = 2;
        Assert.Equal(2, shell.ShownZoom);
        // Zoom Out from the step shown goes one under it, and that is the choice now.
        shell.MaxZoom = 1.25;
        shell.ZoomOut();
        Assert.Equal(1.1, shell.ShownZoom);
        Assert.Equal(1.1, Saved());
    }

    [Fact]
    public void TheScreenNeverTakesItUnderAHundred()
    {
        var shell = Shell(new Preferences(Zoom: 1.5));
        shell.MaxZoom = 0.8;
        Assert.Equal(1, shell.ShownZoom);
    }

    [Fact]
    public void ASavedZoomThatIsNoStepIsAHundred() => Assert.Equal(1, Shell(new Preferences(Zoom: 3)).ShownZoom);

    [Theory]
    [InlineData(1366, 728, 1.1)]  // a laptop with a 40 px taskbar
    [InlineData(1366, 690, 1)]    // the same with a 38 px title bar
    [InlineData(1920, 1040, 1.5)] // a 1080p screen
    [InlineData(1920, 1280, 2)]
    [InlineData(2560, 1400, 2)]
    [InlineData(1100, 900, 1.25)]
    [InlineData(700, 600, 1)]     // smaller than 100 % needs: still 100 %
    public void LargestZoomFitsTheSmallestLayout(double width, double height, double zoom) =>
        Assert.Equal(zoom, ShellViewModel.LargestZoom(new Size(width, height)));

    [Theory]
    [InlineData(1366, 728, 1.5)]  // 456 × 1.75 is too tall
    [InlineData(1920, 1040, 2)]
    [InlineData(300, 400, 1)]
    public void LargestZoomForTheMiniPlayer(double width, double height, double zoom) =>
        Assert.Equal(zoom, ShellViewModel.LargestZoom(new Size(width, height), Views.MiniPlayerWindow.Layout));

    [Fact]
    public void KeysAnInputMethodTakesAreLeftAlone() =>
        Assert.Null(ShellViewModel.ZoomKey(Key.ImeProcessed, "+", ShellViewModel.QuickSearchModifier));

    [Theory]
    [InlineData(Key.OemPlus, "=", KeyModifiers.Meta | KeyModifiers.Alt)] // macOS Zoom (⌥⌘ =)
    [InlineData(Key.OemPlus, "=", KeyModifiers.Control | KeyModifiers.Alt)]
    [InlineData(Key.OemPlus, "=", KeyModifiers.Control | KeyModifiers.Meta)]
    [InlineData(Key.OemMinus, "-", KeyModifiers.Meta | KeyModifiers.Control | KeyModifiers.Shift)]
    public void MagnifierKeysStayWithTheSystem(Key key, string symbol, KeyModifiers modifiers) =>
        Assert.Null(ShellViewModel.ZoomKey(key, symbol, modifiers));

    [Fact]
    public void WindowsMagnifierKeysStayWithTheSystem()
    {
        // Win + and Win − on Windows, Super with + in GNOME: Meta is the Windows key there.
        if (Views.Chrome.Mac) return;
        Assert.Null(ShellViewModel.ZoomKey(Key.OemPlus, "=", KeyModifiers.Meta));
        Assert.Null(ShellViewModel.ZoomKey(Key.OemMinus, "-", KeyModifiers.Meta));
    }

    [Theory]
    [InlineData(Key.OemPlus, "=", KeyModifiers.Control, ZoomAction.In)]
    [InlineData(Key.OemPlus, "+", KeyModifiers.Control | KeyModifiers.Shift, ZoomAction.In)]
    [InlineData(Key.Add, "+", KeyModifiers.Control, ZoomAction.In)]
    [InlineData(Key.None, "+", KeyModifiers.Control, ZoomAction.In)]           // + on a key of its own
    [InlineData(Key.D0, "=", KeyModifiers.Control | KeyModifiers.Shift, ZoomAction.In)] // German = is Shift 0
    [InlineData(Key.OemMinus, "-", KeyModifiers.Control, ZoomAction.Out)]
    [InlineData(Key.Subtract, "-", KeyModifiers.Control, ZoomAction.Out)]
    [InlineData(Key.D0, "0", KeyModifiers.Control, ZoomAction.Reset)]
    [InlineData(Key.NumPad0, "0", KeyModifiers.Control, ZoomAction.Reset)]
    [InlineData(Key.OemPlus, "=", KeyModifiers.None, null)]
    [InlineData(Key.OemPlus, "=", KeyModifiers.Alt | KeyModifiers.Control, null)]
    [InlineData(Key.OemMinus, "-", KeyModifiers.Shift, null)]
    [InlineData(Key.A, "a", KeyModifiers.Control, null)]
    public void ZoomKeys(Key key, string symbol, KeyModifiers modifiers, ZoomAction? action)
    {
        if (Views.Chrome.Mac) modifiers = modifiers.HasFlag(KeyModifiers.Control) ? (modifiers & ~KeyModifiers.Control) | KeyModifiers.Meta : modifiers;
        Assert.Equal(action, ShellViewModel.ZoomKey(key, symbol, modifiers));
    }

    [Theory]
    [InlineData("http://coral/api/artwork/1?size=Small", 80, "http://coral/api/artwork/1?size=Small")]
    [InlineData("http://coral/api/artwork/1?size=Small", 160, "http://coral/api/artwork/1?size=Medium")]
    [InlineData("http://coral/api/artwork/1?size=Small", 320, "http://coral/api/artwork/1?size=Original")]
    [InlineData("http://coral/api/artwork/1?size=Medium", 186, "http://coral/api/artwork/1?size=Medium")] // a card at 110 %
    [InlineData("http://coral/api/artwork/1?size=Medium", 338, "http://coral/api/artwork/1?size=Original")] // at 200 %
    [InlineData("http://coral/api/Artwork?albumId=2&size=Small", 160, "http://coral/api/Artwork?albumId=2&size=Medium")]
    [InlineData("http://coral/api/Artwork?size=Small&albumId=2", 160, "http://coral/api/Artwork?size=Medium&albumId=2")]
    [InlineData("http://coral/api/artwork/1?size=Original", 2000, "http://coral/api/artwork/1?size=Original")]
    [InlineData("http://coral/cover.jpg", 2000, "http://coral/cover.jpg")]
    public void ZoomedCoversAskForALargerPictureWhenDrawnLarger(string url, int width, string expected) =>
        Assert.Equal(expected, CoverSizes.Sized(new Uri(url), width).ToString());
}
