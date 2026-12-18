using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Coral.Desktop.Theme;

namespace Coral.Desktop.Views.Controls;

/// <summary>
/// A 24×24 icon (<see cref="Icons"/>) drawn at <see cref="Size"/> in the inherited foreground: stroked at
/// 1.75, or filled for the solid glyphs.
/// </summary>
public sealed class Icon : Control
{
    public static readonly StyledProperty<string?> DataProperty = AvaloniaProperty.Register<Icon, string?>(nameof(Data));
    public static readonly StyledProperty<double> SizeProperty = AvaloniaProperty.Register<Icon, double>(nameof(Size), 22);
    public static readonly StyledProperty<IBrush?> ForegroundProperty = TextElement.ForegroundProperty.AddOwner<Icon>();
    public static readonly StyledProperty<double> StrokeWidthProperty = AvaloniaProperty.Register<Icon, double>(nameof(StrokeWidth), 1.75);
    /// <summary>Fills an outline glyph (the favourited heart); the solid glyphs in <see cref="Icons.Filled"/> always fill.</summary>
    public static readonly StyledProperty<bool> FilledProperty = AvaloniaProperty.Register<Icon, bool>(nameof(Filled));

    private static readonly Dictionary<string, Geometry> Cache = [];

    static Icon()
    {
        AffectsRender<Icon>(DataProperty, ForegroundProperty, StrokeWidthProperty, FilledProperty);
        AffectsMeasure<Icon>(SizeProperty);
    }

    public string? Data { get => GetValue(DataProperty); set => SetValue(DataProperty, value); }
    public double Size { get => GetValue(SizeProperty); set => SetValue(SizeProperty, value); }
    public IBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    public double StrokeWidth { get => GetValue(StrokeWidthProperty); set => SetValue(StrokeWidthProperty, value); }
    public bool Filled { get => GetValue(FilledProperty); set => SetValue(FilledProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => new(Size, Size);

    public override void Render(DrawingContext context)
    {
        if (string.IsNullOrEmpty(Data) || Foreground is not { } brush) return;
        if (!Cache.TryGetValue(Data, out var geometry)) Cache[Data] = geometry = Geometry.Parse(Data);
        var scale = Size / 24;
        var offset = new Point((Bounds.Width - Size) / 2, (Bounds.Height - Size) / 2);
        using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(offset.X, offset.Y)))
        {
            if (Filled && Icons.FillAndStroke.Contains(Data))
                context.DrawGeometry(brush, new Pen(brush, StrokeWidth, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), geometry);
            else if (Filled || Icons.Filled.Contains(Data))
                context.DrawGeometry(brush, null, geometry);
            else
                context.DrawGeometry(null, new Pen(brush, StrokeWidth, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), geometry);
        }
    }
}
