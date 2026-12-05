using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace Coral.Desktop.Views.Controls;

/// <summary>
/// Text made of a head and a tail ("&lt;title&gt;" + " isn’t downloaded") that wraps to at most
/// <see cref="TextBlock.MaxLines"/> lines; when it still doesn't fit, only the head is shortened with "…", so the
/// tail always shows (shared toast rule, README 2026-12-04).
/// </summary>
public sealed class TailFitText : TextBlock
{
    public static readonly StyledProperty<string?> HeadProperty = AvaloniaProperty.Register<TailFitText, string?>(nameof(Head));
    public static readonly StyledProperty<string?> TailProperty = AvaloniaProperty.Register<TailFitText, string?>(nameof(Tail));

    static TailFitText() => AffectsMeasure<TailFitText>(HeadProperty, TailProperty);

    public TailFitText() => TextWrapping = TextWrapping.Wrap;

    public string? Head { get => GetValue(HeadProperty); set => SetValue(HeadProperty, value); }
    public string? Tail { get => GetValue(TailProperty); set => SetValue(TailProperty, value); }

    protected override Size MeasureOverride(Size availableSize)
    {
        var fitted = Fit(Head ?? "", Tail ?? "", availableSize.Width - Padding.Left - Padding.Right);
        if (Text != fitted) SetCurrentValue(TextProperty, fitted);
        return base.MeasureOverride(availableSize);
    }

    /// <summary>The longest head (whole words where it can) that, with "…" and the tail, fits in the lines.</summary>
    internal string Fit(string head, string tail, double width)
    {
        var lines = MaxLines > 0 ? MaxLines : int.MaxValue;
        if (double.IsInfinity(width) || Fits(head + tail, width, lines)) return head + tail;
        int lo = 0, hi = head.Length;
        while (lo < hi)
        {
            var mid = (lo + hi + 1) / 2;
            if (Fits(Cut(head, mid) + tail, width, lines)) lo = mid;
            else hi = mid - 1;
        }
        return Cut(head, lo) + tail;
    }

    private static string Cut(string head, int length) => head[..length].TrimEnd() + "…";

    private bool Fits(string text, double width, int lines)
    {
        using var layout = new TextLayout(text, new Typeface(FontFamily, FontStyle, FontWeight, FontStretch), FontSize, null,
            textWrapping: TextWrapping.Wrap, maxWidth: width);
        return layout.TextLines.Count <= lines;
    }
}
