namespace Coral.Desktop.Playback;

/// <summary>
/// How long a play was really heard, from the engine's position reports. mpv reports time-pos many times a second
/// while audio plays and never while paused or buffering, so only small forward steps are added. Any other step (a
/// seek, a loop back to the start, a late report from before a seek) adds nothing and only moves the last position.
/// </summary>
public sealed class ListenedTime
{
    /// <summary>The largest step between two reports that counts as playing (larger: a seek).</summary>
    public const double MaxStep = 1.0;

    private double _total;

    /// <summary>The position last reported; null at the start and after a seek.</summary>
    public double? Last { get; private set; }

    /// <summary>The last report was a playing step: audio was flowing up to <see cref="Last"/>.</summary>
    public bool Flowing { get; private set; }

    /// <summary>Whole seconds heard (rounded down).</summary>
    public int Seconds => (int)Math.Floor(_total + 1e-9);

    /// <param name="from">The position the play starts at (0 for a track from its start).</param>
    public ListenedTime(double? from = null) => Last = from;

    public void Heard(double position)
    {
        var step = Last is { } last ? position - last : double.NaN;
        Flowing = step is > 0 and <= MaxStep;
        if (Flowing) _total += step;
        Last = position;
    }

    /// <summary>The user seeked: the next report is a new starting point.</summary>
    public void Jumped()
    {
        Last = null;
        Flowing = false;
    }
}
