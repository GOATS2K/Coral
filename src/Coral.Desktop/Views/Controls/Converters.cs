using System.Globalization;
using Avalonia.Data.Converters;

namespace Coral.Desktop.Views.Controls;

public static class Converters
{
    public static readonly IValueConverter PlayPauseLabel = new FuncValueConverter<bool, string>(playing => playing ? "Pause" : "Play");

    /// <summary>0...100 ↔ 0...1 (volume).</summary>
    public static readonly IValueConverter Percent = new PercentConverter();

    private sealed class PercentConverter : IValueConverter
    {
        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is double d ? d / 100 : 0d;
        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => value is double d ? d * 100 : 0d;
    }

    /// <summary>Search's Tracks column: beside Top result, or across both columns without one.</summary>
    public static readonly IValueConverter Column = new FuncValueConverter<bool, int>(top => top ? 1 : 0);
    public static readonly IValueConverter Span = new FuncValueConverter<bool, int>(top => top ? 1 : 2);

    /// <summary>True when the value equals the parameter (enum sections, filters).</summary>
    public static readonly IValueConverter Is = new FuncValueConverter<object?, object?, bool>((v, p) => Equals(v, p));
}
