using System.Text.Json;
using System.Text.Json.Serialization;

namespace Coral.Desktop.Services;

/// <summary>How wide a bar can be. <paramref name="Normal"/> is what a double-click puts back; <paramref name="Narrow"/> the narrow form's width, for a bar that has one.</summary>
public sealed record BarLimits(double Min, double Max, double Normal, double? Narrow = null)
{
    /// <summary>
    /// The nearest allowed width, with <paramref name="room"/> as the most that fits beside the content. Under halfway
    /// between the narrow form and the minimum it is the narrow form. A bar always gets its minimum, so the narrow
    /// sidebar can be pulled out.
    /// </summary>
    public double Fit(double width, double room = double.PositiveInfinity)
    {
        if (Narrow is { } narrow && width < (narrow + Min) / 2) return narrow;
        // The room rounds down: at most zoom levels it is a fraction, and a width rounded up from it wouldn't fit.
        return Math.Max(Min, Math.Min(Math.Round(width), Math.Min(Max, Math.Floor(room))));
    }

    /// <summary>The width after an arrow key: the narrow form is one step below the minimum.</summary>
    public double Step(double width, double by, double room = double.PositiveInfinity)
    {
        if (width == Narrow) return by > 0 ? Min : width;
        if (width == Min && by < 0 && Narrow is { } narrow) return narrow;
        // Never the narrow form from further out.
        return Fit(Math.Max(Min, width + by), room);
    }

    /// <summary>A width from prefs.json, which can hold anything (null: the normal width).</summary>
    public double Saved(double? width) => width is { } w && double.IsFinite(w) ? Fit(w) : Normal;
}

/// <summary>The widths the sidebar and Up next show at.</summary>
public sealed record ShownBars(double Sidebar, double UpNext);

/// <summary>The widths of the sidebar and Up next, as the web app has them (Coral.Web's barWidths.ts and index.css).</summary>
public static class BarWidths
{
    /// <summary>76 is the sidebar's narrow form: icons with their names under them, as in the tablet window.</summary>
    public static readonly BarLimits Sidebar = new(200, 420, 240, 76);
    public static readonly BarLimits UpNext = new(300, 560, 360);

    /// <summary>The content is never narrower.</summary>
    public const double ContentMin = 420;

    /// <summary>Under this window width Up next stays at its normal width, with no edge.</summary>
    public const double UpNextMovesFrom = 1100;

    /// <summary>
    /// What shows of the chosen widths in a window (1024 and wider): with no room for both, Up next gives way first,
    /// down to its minimum, then the sidebar. Always whole numbers, as <see cref="BarLimits.Fit"/> gives, so an edge that
    /// didn't move is seen as that; the content takes the fraction a zoomed window can have.
    /// </summary>
    public static ShownBars Show(double window, double sidebar, double upNext, bool upNextOpen)
    {
        if (!upNextOpen) return new(sidebar, 0);
        var room = Math.Floor(window - ContentMin);
        if (window < UpNextMovesFrom) return new(Math.Min(sidebar, room - UpNext.Normal), UpNext.Normal);
        return new(Math.Min(sidebar, room - UpNext.Min), Math.Max(UpNext.Min, Math.Min(upNext, room - sidebar)));
    }
}

/// <summary>A width in prefs.json: anything but a number reads as null, so it can't take the other preferences with it.</summary>
public sealed class WidthConverter : JsonConverter<double?>
{
    public override double? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number) return reader.TryGetDouble(out var width) ? width : null;
        reader.Skip();
        return null;
    }

    public override void Write(Utf8JsonWriter writer, double? value, JsonSerializerOptions options)
    {
        if (value is { } width) writer.WriteNumberValue(width);
        else writer.WriteNullValue();
    }
}
