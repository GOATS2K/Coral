namespace Coral.Inference;

/// <summary>A tempo in beats per minute, rounded to 0.1.</summary>
/// <param name="Confidence">How much the best tempo's pulse stands out from the other tempos (0 to 1).</param>
/// <param name="Faster">The tempo at 3/2 of <paramref name="Bpm"/> (folded into the range), when its pulse is almost as
/// strong. Drum and bass often has its strongest pulse every 1.5 beats (the kick before the second snare), so 175 BPM
/// can come out as 116.7. <see cref="LibraryTempo"/> takes this tempo when the library's tags agree with it.</param>
public sealed record BpmEstimate(double Bpm, float Confidence, double? Faster = null);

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
/// <item>The tempo at 3/2 of the best one is refined too and kept as <see cref="BpmEstimate.Faster"/> when its
/// autocorrelation score is at least <see cref="FasterMinScore"/> of the best one's.</item>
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

    // The 3/2 tempo is kept when its score is at least this share of the best tempo's. Measured on 797 tagged tracks
    // with the library's tags (LibraryTempo): any value from 0.6 to 0.8 fixed 17 tracks (drum and bass and jungle at 2/3,
    // techno at 4/3); 0.8 broke one. The 2/3 tempo was measured too and left out: it broke more tracks than it fixed.
    private const double FasterMinScore = 0.8;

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
            var score = Score(acf, bpm);
            scoreSum += score;
            candidates++;
            if (score > bestScore)
            {
                bestScore = score;
                best = bpm;
            }
        }

        var spread = bestScore - scoreSum / candidates;
        var confidence = (float)Math.Clamp(spread / (Harmonics * acf[0]), 0, 1);
        if (confidence < MinConfidence) return null;

        var faster = Fold(best * 1.5);
        double? fasterBpm = bestScore > 0 && Score(acf, faster) >= FasterMinScore * bestScore
            ? Math.Round(Fold(Refine(envelope, faster)), 1)
            : null;
        return new BpmEstimate(Math.Round(Fold(Refine(envelope, best)), 1), confidence, fasterBpm);
    }

    /// <summary>The autocorrelation at the first <see cref="Harmonics"/> periods of this tempo.</summary>
    private static double Score(double[] acf, double bpm)
    {
        double score = 0;
        for (var h = 1; h <= Harmonics; h++)
            score += Interpolate(acf, h * Lag(bpm));
        return score;
    }

    /// <summary>The tempo near <paramref name="around"/> whose pulse train lines up best with the whole track.</summary>
    private static double Refine(float[] envelope, double around)
    {
        double refined = around, refinedScore = double.NegativeInfinity;
        for (var bpm = around * (1 - RefineSpan); bpm <= around * (1 + RefineSpan); bpm += RefineStep)
        {
            var score = PulseScore(envelope, Lag(bpm));
            if (score > refinedScore)
            {
                refinedScore = score;
                refined = bpm;
            }
        }

        return refined;
    }

    /// <summary>The tempo halved or doubled into [<see cref="MinBpm"/>, 2 × MinBpm).</summary>
    private static double Fold(double bpm)
    {
        if (bpm >= 2 * MinBpm) return bpm / 2;
        if (bpm < MinBpm) return bpm * 2;
        return bpm;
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
