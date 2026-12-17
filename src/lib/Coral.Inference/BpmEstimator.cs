namespace Coral.Inference;

/// <summary>A tempo in beats per minute, rounded to 0.1.</summary>
/// <param name="Confidence">How much the best tempo's pulse stands out from the other tempos (0 to 1).</param>
public sealed record BpmEstimate(double Bpm, float Confidence);

/// <summary>
/// Estimates a track's tempo from the mel frames <see cref="TrackEmbedder"/> computes (96 log-mel bands, 62.5 frames
/// per second). Own code following two papers: D. Ellis, "Beat tracking by dynamic programming", JNMR 36(1), 2007
/// (the onset envelope: spectral flux on a log-mel spectrum) and G. Percival and G. Tzanetakis, "Streamlined tempo
/// estimation based on autocorrelation and cross-correlation with pulses", IEEE/ACM TASLP 22(12), 2014 (the
/// autocorrelation, then pulse trains to pick and refine the tempo).
/// <list type="number">
/// <item>Onset strength per frame: the sum over the bands of the rise since the frame before.</item>
/// <item>The slow trend (a 1 s moving mean) is taken away.</item>
/// <item>Autocorrelation of that envelope. Each tempo in the range [<see cref="MinBpm"/>, 2 × MinBpm) scores the
/// autocorrelation at its beat period and at 2 to 8 periods, read between lags by linear interpolation. Taking
/// one octave folds half and double tempos into the range, as DJ software does.</item>
/// <item>Refine: around the best coarse tempo, each tempo in steps of 0.02 BPM scores the strongest pulse train
/// over the whole track (the best phase). A constant tempo lines up with the onsets over minutes, so the result is
/// precise to well under 1 BPM.</item>
/// </list>
/// Owns its buffer (up to 4 bytes per frame) and reuses it across tracks. Not thread-safe: one track at a time.
/// </summary>
internal sealed class BpmEstimator : IMelSink
{
    /// <summary>Mel frames per second.</summary>
    internal const double FrameRate = (double)EmbeddingModel.SampleRate / EmbeddingModel.FrameHop;

    /// <summary>The low end of the tempo range. Tempos are folded into [MinBpm, 2 × MinBpm): 90 to 180 matched the
    /// most BPM tags (drum and bass at 174, house at 124, hip hop at 90). <see cref="LibraryTempo"/> then matches the
    /// library's own tags.</summary>
    public const double MinBpm = 90;

    /// <summary>Shorter tracks get no tempo.</summary>
    private const double MinSeconds = 10;

    private const double TrendSeconds = 1;
    private const double CoarseStep = 0.25;
    private const double RefineSpan = 0.02;
    private const double RefineStep = 0.02;
    private const int Harmonics = 8;

    // Mean onset strength (summed log-mel rise per frame) under which a track counts as having no pulse.
    private const double MinMeanFlux = 0.05;

    // Under this confidence the pulse is too weak to trust (intros, skits, ambient tracks): no tempo. On the tagged
    // library this left out 7 tracks, 6 of them wrong.
    private const float MinConfidence = 0.03f;

    private readonly float[] _previous = new float[EmbeddingModel.Bands];
    private float[] _envelope = new float[1 << 14];
    private int _count;

    public BpmEstimator() => Reset();

    /// <summary>The current track's onset envelope so far.</summary>
    internal ReadOnlySpan<float> Envelope => _envelope.AsSpan(0, _count);

    /// <summary>Starts a new track.</summary>
    public void Reset() => _count = 0;

    public void PushFrame(int frame, ReadOnlySpan<float> bands)
    {
        float flux = 0;
        if (_count > 0)
        {
            for (var b = 0; b < bands.Length; b++)
            {
                var rise = bands[b] - _previous[b];
                if (rise > 0) flux += rise;
            }
        }

        bands.CopyTo(_previous);
        if (_count == _envelope.Length) Array.Resize(ref _envelope, _envelope.Length * 2);
        _envelope[_count++] = flux;
    }

    /// <summary>Ends the track: its tempo, or null when it is too short or has no clear pulse.</summary>
    public BpmEstimate? Complete() => Estimate(Envelope);

    /// <summary>The tempo of an onset envelope at <see cref="FrameRate"/> frames per second.</summary>
    internal static BpmEstimate? Estimate(ReadOnlySpan<float> flux)
    {
        var n = flux.Length;
        if (n < MinSeconds * FrameRate) return null;

        double mean = 0;
        foreach (var f in flux) mean += f;
        mean /= n;
        if (mean < MinMeanFlux) return null;

        var envelope = Detrend(flux);

        // Autocorrelation up to Harmonics periods of the slowest tempo.
        var maxLag = (int)Math.Ceiling(Harmonics * Lag(MinBpm)) + 2;
        var acf = new double[maxLag + 1];
        for (var lag = 0; lag <= maxLag; lag++)
        {
            double sum = 0;
            for (var t = 0; t + lag < n; t++)
                sum += envelope[t] * envelope[t + lag];
            acf[lag] = sum / (n - lag);
        }

        if (acf[0] <= 0) return null;

        // Coarse: the best tempo by the autocorrelation at its first periods.
        double best = MinBpm, bestScore = double.NegativeInfinity, scoreSum = 0;
        var candidates = 0;
        for (var bpm = MinBpm; bpm < 2 * MinBpm; bpm += CoarseStep)
        {
            double score = 0;
            for (var h = 1; h <= Harmonics; h++)
                score += Interpolate(acf, h * Lag(bpm));
            scoreSum += score;
            candidates++;
            if (score > bestScore)
            {
                bestScore = score;
                best = bpm;
            }
        }

        // Refine: the strongest pulse train over the whole track near the coarse tempo.
        double refined = best, refinedScore = double.NegativeInfinity;
        for (var bpm = best * (1 - RefineSpan); bpm <= best * (1 + RefineSpan); bpm += RefineStep)
        {
            var score = PulseScore(envelope, Lag(bpm));
            if (score > refinedScore)
            {
                refinedScore = score;
                refined = bpm;
            }
        }

        if (refined >= 2 * MinBpm) refined /= 2;
        else if (refined < MinBpm) refined *= 2;

        var spread = bestScore - scoreSum / candidates;
        var confidence = (float)Math.Clamp(spread / (Harmonics * acf[0]), 0, 1);
        return confidence < MinConfidence ? null : new BpmEstimate(Math.Round(refined, 1), confidence);
    }

    /// <summary>Frames per beat at this tempo.</summary>
    private static double Lag(double bpm) => 60 * FrameRate / bpm;

    /// <summary>The envelope minus its moving mean over <see cref="TrendSeconds"/>.</summary>
    private static float[] Detrend(ReadOnlySpan<float> flux)
    {
        var n = flux.Length;
        var half = (int)(TrendSeconds * FrameRate / 2);
        var result = new float[n];
        double sum = 0;
        int from = 0, to = 0; // the window is [from, to)
        for (var t = 0; t < n; t++)
        {
            while (to < n && to <= t + half) sum += flux[to++];
            while (from < t - half) sum -= flux[from++];
            result[t] = (float)(flux[t] - sum / (to - from));
        }

        return result;
    }

    private static double Interpolate(double[] values, double at)
    {
        var i = (int)at;
        if (i + 1 >= values.Length) return values[^1];
        var fraction = at - i;
        return values[i] * (1 - fraction) + values[i + 1] * fraction;
    }

    /// <summary>The mean envelope value at the beats of the best phase for this period (frames per beat).</summary>
    private static double PulseScore(float[] envelope, double period)
    {
        var best = double.NegativeInfinity;
        var phases = (int)period;
        for (var phase = 0; phase < phases; phase++)
        {
            double sum = 0;
            var beats = 0;
            for (var at = (double)phase; at < envelope.Length - 1; at += period)
            {
                var i = (int)at;
                var fraction = at - i;
                sum += envelope[i] * (1 - fraction) + envelope[i + 1] * fraction;
                beats++;
            }

            if (beats > 0 && sum / beats > best) best = sum / beats;
        }

        return best;
    }
}
