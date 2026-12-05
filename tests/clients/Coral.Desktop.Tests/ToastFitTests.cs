using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Coral.Desktop.Views.Controls;

namespace Coral.Desktop.Tests;

/// <summary>The "&lt;title&gt; isn’t downloaded" toast: full title, two lines at most, then only the title shortens.</summary>
[Collection(nameof(Snapshots))]
public class ToastFitTests
{
    private const string Tail = " isn’t downloaded";

    private static (TailFitText Text, Window Window) Lay(string head, double width)
    {
        var text = new TailFitText { Head = head, Tail = Tail, MaxLines = 2, FontSize = 15, FontWeight = FontWeight.SemiBold, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top };
        var window = new Window { Width = width, Height = 200, Content = new Border { Width = width, Child = text } };
        window.Show();
        window.UpdateLayout();
        return (text, window);
    }

    private static double LineHeight(TailFitText t) =>
        new Avalonia.Media.TextFormatting.TextLayout("X", new Typeface(t.FontFamily, t.FontStyle, t.FontWeight), t.FontSize, null).Height;

    [AvaloniaFact]
    public void AShortTitleStaysWholeOnOneLine()
    {
        var (t, w) = Lay("Lil Souljah (feat. Slay)", 400);
        Assert.Equal("Lil Souljah (feat. Slay) isn’t downloaded", t.Text);
        Assert.True(t.Bounds.Height < LineHeight(t) * 1.5);
        w.Close();
    }

    [AvaloniaFact]
    public void ALongerTitleWrapsToTwoLinesInFull()
    {
        var (t, w) = Lay("Gimmie a Sec (feat. Danny Byrd, Calibre and Friends)", 300);
        Assert.Equal("Gimmie a Sec (feat. Danny Byrd, Calibre and Friends) isn’t downloaded", t.Text);
        Assert.True(t.Bounds.Height > LineHeight(t) * 1.5 && t.Bounds.Height < LineHeight(t) * 2.5);
        w.Close();
    }

    [AvaloniaFact]
    public void ATitleTooLongForTwoLinesShortensButKeepsTheTail()
    {
        var head = "For Your Sampling Pleasure A. B. C. D. E. F. G. H. I. J. K. L. M. N. O. P. Q. R. S. T. U. V. W. X. Y. Z. Remix";
        var (t, w) = Lay(head, 300);
        Assert.EndsWith("… isn’t downloaded", t.Text);
        Assert.StartsWith("For Your Sampling Pleasure", t.Text);
        Assert.True(t.Bounds.Height < LineHeight(t) * 2.5);
        w.Close();
    }
}
