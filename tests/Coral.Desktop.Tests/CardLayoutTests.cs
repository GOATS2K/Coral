using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;

namespace Coral.Desktop.Tests;

/// <summary>The 2026-12-04 album card line: the artist truncates, the year stays whole beside it.</summary>
[Collection(nameof(Snapshots))]
public class CardLayoutTests
{
    private sealed record Line(TextBlock Artist, TextBlock Year);

    private static Line Lay(string artist)
    {
        var card = new CardViewModel("Title", artist, null, null, () => { }) { Year = " · 2024" };
        var window = new Window { Width = 169, Height = 260, Content = new CardTile { DataContext = card, Width = 169 } };
        window.Show();
        window.UpdateLayout();
        var blocks = window.GetVisualDescendants().OfType<TextBlock>().ToList();
        var result = new Line(blocks.Single(b => b.Text == artist), blocks.Single(b => b.Text == " · 2024"));
        if (Environment.GetEnvironmentVariable("CORAL_SNAPSHOT_OUT") is { Length: > 0 } dir)
            window.CaptureRenderedFrame()?.Save(Path.Combine(dir, $"card-{artist.Length}.png"));
        return result;
    }

    [AvaloniaFact]
    public void ALongArtistTruncatesAndTheYearStaysWhole()
    {
        var (artist, year) = Lay("Unknown Artist & Loopmasters & Friends");
        Assert.Equal(year.DesiredSize.Width, year.Bounds.Width, 1);
        Assert.True(artist.Bounds.Width < artist.DesiredSize.Width + 1 && artist.Bounds.Right <= year.Bounds.Left + 0.5);
        Assert.True(year.Bounds.Right <= 169.5);
    }

    [AvaloniaFact]
    public void AShortArtistKeepsTheYearBesideIt()
    {
        var (artist, year) = Lay("Satl");
        Assert.Equal(artist.Bounds.Right, year.Bounds.Left, 1);
        Assert.True(year.Bounds.Right < 120);
    }
}
