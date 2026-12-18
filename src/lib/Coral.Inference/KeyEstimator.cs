namespace Coral.Inference;

/// <summary>A key: <see cref="Tonic"/> is the pitch class of the tonic (0 = C, 9 = A).</summary>
/// <param name="Strength">How well the best key's profile fits the track (Pearson correlation, at most 1).</param>
public sealed record KeyEstimate(int Tonic, bool Minor, float Strength);

/// <summary>
/// Estimates a track's key from 16 kHz mono audio, pushed in chunks of any size. The method follows two papers:
/// E. Gómez, "Tonal description of polyphonic audio for music content processing", INFORMS Journal on Computing
/// 18(3), 2006 (harmonic pitch class profiles, HPCP), and Á. Faraldo, E. Gómez, S. Jordà and P. Herrera, "Key
/// estimation in electronic dance music", ECIR 2016 (the edma key profiles). The spectral whitening and the peak
/// picking are general signal processing; their constants were chosen by measuring against DJ software's key tags
/// (see docs/plans/289-plan-only-recommendations-stay-too-close.md). An earlier version followed another project's
/// code too closely and was replaced by this one.
/// <list type="number">
/// <item>4096-sample frames (0.26 s), hop 4096, Hann window, power spectrum in dB.</item>
/// <item>Whitening: each bin's level is taken against the mean dB level of the bins within 100 Hz of it (never
/// lower than 60 dB under the frame's loudest bin), so a peak's weight is how far it stands out from the spectrum
/// around it, whatever the mix's overall tilt.</item>
/// <item>Peaks: local maxima between 50 and 5000 Hz that stand at least 6 dB above that mean, placed between bins
/// by a parabola through the three dB values around them.</item>
/// <item>HPCP (Gómez 2006): each peak may be harmonic 1 to 4 of a note and credits that note's pitch class with
/// weight 0.6^(h − 1), through a cos² window 4/3 semitones wide, by the peak's power over the local mean.
/// Each frame is scaled to a top bin of 1 (Gómez 2006) and the frames are summed.</item>
/// <item>The sum is scaled to a top bin of 1 and bins under 0.2 are set to zero.</item>
/// <item>Pearson correlation with the edma major and minor profiles (Faraldo et al. 2016) at all 12 tonics. Minor
/// keys get +0.1: most tracks in the dance music this was measured on are minor (251 of 270 key tags).</item>
/// </list>
/// Owns its buffers and reuses them across tracks. Not thread-safe: one track at a time per instance.
/// </summary>
public sealed class KeyEstimator
{
    private const int SampleRate = EmbeddingModel.SampleRate;
    private const int FrameSize = 4096;
    private const int Bins = FrameSize / 2 + 1;
    private const double HzPerBin = (double)SampleRate / FrameSize;
    private const double Gate = 0.2;
    private const double MinorBias = 0.1;

    // Peaks are read from 50 Hz (the lowest bass notes) to 5000 Hz. Gómez 2006 starts at 100 Hz; on the tagged
    // tracks 50 Hz did as well or better, since bass lines carry the key in electronic music.
    private const double MinHz = 50;
    private const double MaxHz = 5000;

    // Whitening: half width of the running mean, in Hz. Narrow enough to follow the spectrum between harmonics of
    // a bass note, wide enough (about 50 bins) to average over several peaks.
    private const double WhitenHalfWidthHz = 100;

    // The whitening mean is never taken lower than this far (dB) under the frame's loudest bin. Quieter content is
    // treated as silence, so a lone tone over digital silence (test tones, fade-outs) gets a bounded weight.
    private const double FloorBelowTopDb = 60;

    // A peak must stand this far (dB) above the running mean, so noise and the skirts of louder peaks are left out.
    private const double MinContrastDb = 6;

    // Gómez 2006: a peak may be one of the first harmonics of a note; harmonic h is weighted s^(h − 1), s = 0.6.
    private const int Harmonics = 4;
    private const double HarmonicDecay = 0.6;

    // Gómez 2006: the weighting window is cos² over l = 4/3 semitones, centred on each pitch class.
    private const double WindowSemitones = 4.0 / 3;

    // Faraldo's edma profiles, from the tonic up.
    private static readonly double[] MajorProfile = [1.00, 0.29, 0.50, 0.40, 0.60, 0.56, 0.32, 0.80, 0.31, 0.45, 0.42, 0.39];
    private static readonly double[] MinorProfile = [1.00, 0.31, 0.44, 0.58, 0.33, 0.49, 0.29, 0.78, 0.43, 0.29, 0.53, 0.32];

    /// <summary>Harmonic h (index h − 1) lies 12·log2(h) semitones above its note and weighs 0.6^(h − 1).</summary>
    private static readonly HarmonicWeight[] HarmonicWeights = Enumerable.Range(1, Harmonics)
        .Select(h => new HarmonicWeight(12 * Math.Log2(h), Math.Pow(HarmonicDecay, h - 1)))
        .ToArray();

    private static readonly int WhitenHalfBins = (int)Math.Ceiling(WhitenHalfWidthHz / HzPerBin);
    private static readonly int FirstBin = (int)Math.Ceiling(MinHz / HzPerBin);
    private static readonly int LastBin = Math.Min(Bins - 2, (int)Math.Floor(MaxHz / HzPerBin));

    // The last bin whose dB level is read: by the peak search (bin k + 1) or its whitening mean (k + half width).
    private static readonly int LastDbBin = Math.Min(Bins - 1, LastBin + Math.Max(1, WhitenHalfBins));

    private static readonly float[] Window = Enumerable.Range(0, FrameSize)
        .Select(i => (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / FrameSize)))
        .ToArray();

    private static readonly Fft FrameFft = new(FrameSize);

    private readonly float[] _samples = new float[FrameSize];
    private readonly float[] _re = new float[FrameSize];
    private readonly float[] _im = new float[FrameSize];
    private readonly double[] _db = new double[Bins];
    private readonly double[] _dbPrefix = new double[Bins + 1];
    private readonly double[] _frame = new double[12];
    private readonly double[] _sum = new double[12];

    private int _count;
    private int _frames;

    private readonly record struct HarmonicWeight(double Semitones, double Weight);

    public KeyEstimator() => Reset();

    /// <summary>Starts a new track.</summary>
    public void Reset()
    {
        _count = 0;
        _frames = 0;
        Array.Clear(_sum);
    }

    /// <summary>Adds 16 kHz mono samples.</summary>
    public void PushMono(ReadOnlySpan<float> samples)
    {
        while (!samples.IsEmpty)
        {
            var take = Math.Min(FrameSize - _count, samples.Length);
            samples[..take].CopyTo(_samples.AsSpan(_count, take));
            _count += take;
            samples = samples[take..];
            if (_count < FrameSize) continue;
            AddFrame();
            _count = 0;
        }
    }

    /// <summary>
    /// Ends the track and returns its key, or null when there is no pitch to read (shorter than two frames,
    /// about half a second, or silent). The last partial frame is dropped.
    /// </summary>
    public KeyEstimate? Complete()
    {
        if (_frames < 2) return null;
        var top = _sum.Max();
        if (top <= 0) return null;

        Span<double> chroma = stackalloc double[12];
        for (var i = 0; i < 12; i++)
        {
            var value = _sum[i] / top;
            chroma[i] = value < Gate ? 0 : value;
        }

        return Match(chroma);
    }

    /// <summary>Matches a 12-bin profile (index 0 = C) against the edma major and minor profiles at every tonic.</summary>
    internal static KeyEstimate Match(ReadOnlySpan<double> chroma)
    {
        var best = new KeyEstimate(0, false, 0);
        var bestScore = double.MinValue;
        for (var tonic = 0; tonic < 12; tonic++)
        {
            var major = Correlate(chroma, MajorProfile, tonic);
            if (major > bestScore)
            {
                bestScore = major;
                best = new KeyEstimate(tonic, false, (float)major);
            }

            var minor = Correlate(chroma, MinorProfile, tonic);
            if (minor + MinorBias > bestScore)
            {
                bestScore = minor + MinorBias;
                best = new KeyEstimate(tonic, true, (float)minor);
            }
        }

        return best;
    }

    private static double Correlate(ReadOnlySpan<double> chroma, double[] profile, int tonic)
    {
        double meanC = 0, meanP = 0;
        for (var i = 0; i < 12; i++)
        {
            meanC += chroma[i];
            meanP += profile[i];
        }

        meanC /= 12;
        meanP /= 12;
        double cov = 0, varC = 0, varP = 0;
        for (var i = 0; i < 12; i++)
        {
            var c = chroma[(tonic + i) % 12] - meanC;
            var p = profile[i] - meanP;
            cov += c * p;
            varC += c * c;
            varP += p * p;
        }

        return varC == 0 ? 0 : cov / Math.Sqrt(varC * varP);
    }

    private void AddFrame()
    {
        _frames++;
        for (var i = 0; i < FrameSize; i++)
        {
            _re[i] = _samples[i] * Window[i];
            _im[i] = 0;
        }

        FrameFft.Transform(_re, _im);

        // Power spectrum in dB, with a running sum for the whitening mean. Only the bins the peak search and its
        // whitening mean read get a dB value; the frame's loudest bin is found on the power, as dB is monotonic.
        _dbPrefix[0] = 0;
        var topPower = 0.0;
        for (var k = 0; k < Bins; k++)
        {
            var power = (double)_re[k] * _re[k] + (double)_im[k] * _im[k];
            if (k > 0 && power > topPower) topPower = power;
            if (k > LastDbBin) continue;
            _db[k] = 10 * Math.Log10(power + 1e-10);
            _dbPrefix[k + 1] = _dbPrefix[k] + _db[k];
        }

        var floorDb = 10 * Math.Log10(topPower + 1e-10) - FloorBelowTopDb;

        Array.Clear(_frame);
        for (var k = FirstBin; k <= LastBin; k++)
        {
            var level = _db[k];
            var below = _db[k - 1];
            var above = _db[k + 1];
            if (level <= below || level < above) continue;

            // Quadratic interpolation of the peak on the dB spectrum: the vertex of the parabola through the
            // three bins gives the peak's position between bins and its level.
            var curvature = below - 2 * level + above;
            var offset = curvature < 0 ? 0.5 * (below - above) / curvature : 0;
            var peakDb = level - 0.25 * (below - above) * offset;

            var contrast = peakDb - Math.Max(LocalMeanDb(k), floorDb);
            if (contrast < MinContrastDb) continue;

            AddPeak((k + offset) * HzPerBin, Math.Pow(10, contrast / 10));
        }

        // Gómez 2006: each frame's HPCP is scaled by its largest value, so loud frames don't outweigh quiet ones.
        var top = _frame.Max();
        if (top <= 0) return;
        for (var i = 0; i < 12; i++) _sum[i] += _frame[i] / top;
    }

    /// <summary>The mean dB level of the bins within <see cref="WhitenHalfWidthHz"/> of bin k.</summary>
    private double LocalMeanDb(int k)
    {
        var from = Math.Max(0, k - WhitenHalfBins);
        var to = Math.Min(Bins - 1, k + WhitenHalfBins);
        return (_dbPrefix[to + 1] - _dbPrefix[from]) / (to - from + 1);
    }

    /// <summary>Adds a peak (Hz, power over the local mean) to the frame's 12 pitch classes, as in Gómez 2006.</summary>
    private void AddPeak(double hz, double weight)
    {
        // Pitch in semitones on the MIDI scale (A4 = 440 Hz = 69), so pitch class 0 is C.
        var pitch = 69 + 12 * Math.Log2(hz / 440.0);
        foreach (var harmonic in HarmonicWeights)
        {
            var note = pitch - harmonic.Semitones;
            var nearest = (int)Math.Round(note);
            // The window is 4/3 semitones wide, so it reaches at most the nearest semitone and one neighbour.
            for (var semitone = nearest - 1; semitone <= nearest + 1; semitone++)
            {
                var distance = note - semitone;
                if (Math.Abs(distance) >= WindowSemitones / 2) continue;
                var cos = Math.Cos(Math.PI * distance / WindowSemitones);
                _frame[((semitone % 12) + 12) % 12] += weight * harmonic.Weight * cos * cos;
            }
        }
    }
}
