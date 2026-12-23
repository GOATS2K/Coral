using System.Globalization;
using Avalonia.Data.Converters;
using Coral.Desktop.Api;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;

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

    /// <summary>The artist page's tracklist: padding 24 24 16 under a card row (option A), 16 16 8 in the side column (B).</summary>
    public static readonly IValueConverter SidePadding = new FuncValueConverter<bool, Avalonia.Thickness>(side => side ? new(16, 16, 16, 8) : new(24, 24, 24, 16));
    /// <summary>Its tracks: one column across the side column (B), or the left of two columns (A).</summary>
    public static readonly IValueConverter SideSpan = new FuncValueConverter<bool, int>(side => side ? 3 : 1);

    /// <summary>True when the value equals the parameter (enum sections, filters).</summary>
    public static readonly IValueConverter Is = new FuncValueConverter<object?, object?, bool>((v, p) => Equals(v, p));

    /// <summary>
    /// Offline: .4 for anything with nothing on disk. Values: the store's Offline and Version (so it re-reads),
    /// then the item's menu target.
    /// </summary>
    /// <summary>Server-only actions dim to .4 offline.</summary>
    public static readonly IValueConverter DimWhen = new FuncValueConverter<bool, double>(b => b ? 0.4 : 1.0);

    /// <summary>The other way round: .4 unless it can be used (Play/Shuffle offline with nothing downloaded).</summary>
    public static readonly IValueConverter DimUnless = new FuncValueConverter<bool, double>(b => b ? 1.0 : 0.4);

    public static readonly IMultiValueConverter Dim = new FuncMultiValueConverter<object?, double>(values =>
    {
        var v = values.ToList();
        return v is [true, _, MenuTarget target] && DownloadStore.Current is { } store && store.Missing(target) ? 0.4 : 1.0;
    });

    /// <summary>Offline: true while the item can play (or online). Same values as <see cref="Dim"/>.</summary>
    public static readonly IMultiValueConverter Available = new FuncMultiValueConverter<object?, bool>(values =>
        Dim.Convert(values.ToList(), typeof(double), null, CultureInfo.InvariantCulture) is not 0.4);

    /// <summary>A track row's key cell: values are the track and the notation ("8A", "≈ A minor", or empty).</summary>
    public static readonly IMultiValueConverter KeyText = new FuncMultiValueConverter<object?, string>(values =>
        values.ToList() is [SimpleTrackDto t, KeyNotation n] ? MusicalKey.KeyText(t, n) : "");

    /// <summary>The key cell's tooltip: "Key 8A" or "Estimated key 8A"; null (no tooltip) with no key.</summary>
    public static readonly IMultiValueConverter KeyLabel = new FuncMultiValueConverter<object?, string?>(values =>
        values.ToList() is [SimpleTrackDto t, KeyNotation n] ? MusicalKey.KeyLabel(t, n) : null);

    /// <summary>A track row's screen reader description: values are the track, Show key, Show BPM and the notation.</summary>
    public static readonly IMultiValueConverter RowDescription = new FuncMultiValueConverter<object?, string>(values =>
        values.ToList() switch
        {
            [SimpleTrackDto t, bool key, bool bpm, KeyNotation n, bool movable] => MusicalKey.RowDescription(t, key, bpm, n, movable),
            [SimpleTrackDto t, bool key, bool bpm, KeyNotation n, ..] => MusicalKey.RowDescription(t, key, bpm, n),
            _ => "Actions: Shift+F10",
        });

    /// <summary>A track row's BPM cell: "174 BPM", "≈ 174 BPM", or empty.</summary>
    public static readonly IValueConverter BpmText = new FuncValueConverter<SimpleTrackDto?, string>(t => t is null ? "" : MusicalKey.BpmText(t));

    /// <summary>
    /// A track row's download mark: values are the store's Version and the track id; the parameter is "done"
    /// (the ↓ once on disk) or "busy" (the ring while it downloads now).
    /// </summary>
    public static readonly IMultiValueConverter TrackMark = new TrackMarkConverter();

    private sealed class TrackMarkConverter : IMultiValueConverter
    {
        public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
        {
            if (values is not [_, Guid id] || DownloadStore.Current is not { } store) return false;
            var state = store.TrackState(id);
            return parameter as string == "busy" ? state == DownloadState.Downloading : state == DownloadState.Downloaded;
        }
    }
}
