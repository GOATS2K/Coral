using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Coral.Desktop.Views.Controls;

/// <summary>
/// W7's download ring: a 24-unit circle (r 9, stroke 2.4) with the done part drawn from 12 o'clock, scaled to the
/// control's size; <see cref="Stop"/> adds the 5-unit stop square in the middle (album circle, Downloads page).
/// </summary>
public sealed class ProgressRing : Control
{
    public static readonly StyledProperty<double> ValueProperty = AvaloniaProperty.Register<ProgressRing, double>(nameof(Value));
    public static readonly StyledProperty<IBrush?> ForegroundProperty = AvaloniaProperty.Register<ProgressRing, IBrush?>(nameof(Foreground));
    public static readonly StyledProperty<IBrush?> TrackProperty = AvaloniaProperty.Register<ProgressRing, IBrush?>(nameof(Track));
    public static readonly StyledProperty<bool> StopProperty = AvaloniaProperty.Register<ProgressRing, bool>(nameof(Stop));

    static ProgressRing() => AffectsRender<ProgressRing>(ValueProperty, ForegroundProperty, TrackProperty, StopProperty);

    /// <summary>0...1.</summary>
    public double Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public IBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    public IBrush? Track { get => GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    public bool Stop { get => GetValue(StopProperty); set => SetValue(StopProperty, value); }

    public override void Render(DrawingContext context)
    {
        var size = Math.Min(Bounds.Width, Bounds.Height);
        if (size <= 0) return;
        var k = size / 24;
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var r = 9 * k;
        var thickness = 2.4 * k;
        if (Track is { } track) context.DrawEllipse(null, new Pen(track, thickness), center, r, r);
        var value = Math.Clamp(Value, 0, 1);
        if (Foreground is { } fg && value > 0)
        {
            var pen = new Pen(fg, thickness, lineCap: PenLineCap.Round);
            if (value >= 0.999)
            {
                context.DrawEllipse(null, pen, center, r, r);
            }
            else
            {
                var angle = value * 2 * Math.PI;
                var start = new Point(center.X, center.Y - r);
                var end = new Point(center.X + r * Math.Sin(angle), center.Y - r * Math.Cos(angle));
                var geometry = new StreamGeometry();
                using (var g = geometry.Open())
                {
                    g.BeginFigure(start, false);
                    g.ArcTo(end, new Size(r, r), 0, angle > Math.PI, SweepDirection.Clockwise);
                    g.EndFigure(false);
                }
                context.DrawGeometry(null, pen, geometry);
            }
        }
        if (Stop && Foreground is { } stop)
            context.DrawRectangle(stop, null, new RoundedRect(new Rect(center.X - 2.5 * k, center.Y - 2.5 * k, 5 * k, 5 * k), k));
    }
}
