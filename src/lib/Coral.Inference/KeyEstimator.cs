namespace Coral.Inference;

/// <summary>A key: <see cref="Tonic"/> is the pitch class of the tonic (0 = C, 9 = A).</summary>
/// <param name="Strength">How well the best key's profile fits the track (Pearson correlation, at most 1).</param>
public sealed record KeyEstimate(int Tonic, bool Minor, float Strength);

/// <summary>
/// Estimates a track's key from 16 kHz mono audio, pushed in chunks of any size. The method is the one rbxport
/// uses ("edmkey", crates/rbl-analysis/docs/algorithms/key.md): Essentia's KeyExtractor front end (Gómez 2006,
/// harmonic pitch class profiles) with Faraldo's edma profiles (Faraldo et al. 2016) and a bias toward minor keys.
/// Written for Coral from those descriptions; rbxport (GPL) and Essentia (AGPL) code is not included.
/// <list type="number">
/// <item>4096-sample frames, hop 4096, Hann window, magnitude spectrum.</item>
/// <item>The 60 strongest spectral peaks between 25 and 3500 Hz, placed between bins by a parabola.</item>
/// <item>Whitening: each peak becomes its level against the spectrum's energy envelope around it (−30 to 0 dB),
/// tilted down 5 dB per kHz.</item>
/// <item>A 12-bin HPCP: each peak credits the pitch classes its fundamental could have (harmonics 1 to 5), with a
/// cosine window one semitone wide, by its squared whitened magnitude.</item>
/// <item>Frames are summed, scaled to a top bin of 1, and bins under 0.2 are set to zero.</item>
/// <item>Pearson correlation with the edma major and minor profiles at all 12 tonics; minor keys get +0.1.</item>
/// </list>
/// Owns its buffers and reuses them across tracks. Not thread-safe: one track at a time per instance.
/// </summary>
public sealed class KeyEstimator
{
    private const int SampleRate = EmbeddingModel.SampleRate;
    private const int FrameSize = 4096;
    private const int Bins = FrameSize / 2 + 1;
    private const double HzPerBin = (double)SampleRate / FrameSize;
    private const double MinHz = 25;
    private const double MaxHz = 3500;
    private const int MaxPeaks = 60;
    private const double MinMagnitude = 1e-4;
    private const double Gate = 0.2;
    private const double MinorBias = 0.1;

    /// <summary>Spacing of the whitening envelope's points.</summary>
    private const double EnvelopeStepHz = 100;

    // Faraldo's edma profiles, from the tonic up.
    private static readonly double[] MajorProfile = [1.00, 0.29, 0.50, 0.40, 0.60, 0.56, 0.32, 0.80, 0.31, 0.45, 0.42, 0.39];
    private static readonly double[] MinorProfile = [1.00, 0.31, 0.44, 0.58, 0.33, 0.49, 0.29, 0.78, 0.43, 0.29, 0.53, 0.32];

    /// <summary>
    /// A peak may be harmonic 1 to 5 of a note. Each entry is how far that note sits below the peak (in semitones,
    /// within one octave) and its squared weight. Harmonics 1, 2 and 4 are the same pitch class (weight 3 in all);
    /// harmonic 3 is a fifth above the note, harmonic 5 a major third above it (weight 1 / (log2(5) / 2)).
    /// </summary>
    private static readonly Subharmonic[] Subharmonics = CreateSubharmonics();

    private static readonly float[] Window = Enumerable.Range(0, FrameSize)
        .Select(i => (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / FrameSize)))
        .ToArray();

    private static readonly Fft FrameFft = new(FrameSize);

    private readonly float[] _samples = new float[FrameSize];
    private readonly float[] _re = new float[FrameSize];
    private readonly float[] _im = new float[FrameSize];
    private readonly double[] _magnitude = new double[Bins];
    private readonly double[] _envelope = new double[(int)(MaxHz / EnvelopeStepHz) + 1];
    private readonly List<Peak> _peaks = new(Bins / 2);
    private readonly double[] _sum = new double[12];

    private int _count;
    private int _frames;

    private readonly record struct Peak(double Hz, double Magnitude);

    /// <param name="Ratio">The note's frequency over the peak's: 2^(−Semitones / 12).</param>
    private readonly record struct Subharmonic(double Semitones, double Weight, double Ratio);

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
        for (var i = 0; i < FrameSize; i++)
        {
            _re[i] = _samples[i] * Window[i];
            _im[i] = 0;
        }

        FrameFft.Transform(_re, _im);
        for (var k = 0; k < Bins; k++)
            _magnitude[k] = Math.Sqrt((double)_re[k] * _re[k] + (double)_im[k] * _im[k]);

        _frames++;
        FindPeaks();
        if (_peaks.Count == 0) return;
        ComputeEnvelope();

        foreach (var peak in _peaks)
        {
            var magnitude = Whiten(peak);
            foreach (var sub in Subharmonics)
                AddPitch(peak.Hz * sub.Ratio, magnitude * magnitude * sub.Weight);
        }
    }

    /// <summary>Credits the pitch class nearest to <paramref name="hz"/> (both, when exactly between two).</summary>
    private void AddPitch(double hz, double weight)
    {
        // Semitones from C: A4 (440 Hz) is MIDI note 69.
        var position = 12 * Math.Log2(hz / 440) + 69;
        var first = (int)Math.Ceiling(position - 0.5);
        var last = (int)Math.Floor(position + 0.5);
        for (var note = first; note <= last; note++)
        {
            var c = Math.Cos(Math.PI * Math.Abs(position - note));
            _sum[((note % 12) + 12) % 12] += c * weight;
        }
    }

    private void FindPeaks()
    {
        _peaks.Clear();
        for (var k = 1; k < Bins - 1; k++)
        {
            double left = _magnitude[k - 1], m = _magnitude[k], right = _magnitude[k + 1];
            if (m <= left || m < right || m < MinMagnitude) continue;

            var curve = left - 2 * m + right;
            var shift = Math.Abs(curve) > double.Epsilon ? 0.5 * (left - right) / curve : 0;
            var hz = (k + Math.Clamp(shift, -0.5, 0.5)) * HzPerBin;
            if (hz < MinHz || hz > MaxHz) continue;
            _peaks.Add(new Peak(hz, m - 0.25 * (left - right) * shift));
        }

        if (_peaks.Count <= MaxPeaks) return;
        _peaks.Sort((a, b) => b.Magnitude.CompareTo(a.Magnitude));
        _peaks.RemoveRange(MaxPeaks, _peaks.Count - MaxPeaks);
    }

    /// <summary>
    /// The spectrum's level, in dB, every 100 Hz from 0 to 3500 Hz: the energy-weighted mean energy of the bins
    /// from 0.66× to 1.58× the frequency (at least 50 Hz either side), with a weight that falls off as the fourth
    /// power toward the band's edges. The top point repeats the one below it.
    /// </summary>
    private void ComputeEnvelope()
    {
        const double rangeHz = (Bins - 1) * HzPerBin;
        for (var p = 0; p < _envelope.Length; p++)
        {
            var hz = p * EnvelopeStepHz;
            var low = hz - Math.Max(hz * 0.34, 50);
            var high = hz + Math.Max(hz * 0.58, 50);
            var first = Math.Clamp((int)(low / rangeHz * (Bins - 1) + 0.5), 0, Bins - 1);
            var end = Math.Min(Math.Max((int)(high / rangeHz * (Bins - 1) + 0.5), first + 1), Bins);
            var centre = (first + end) / 2.0;
            var half = end - centre;

            double weighted = 0, weights = 0;
            for (var k = first; k < end; k++)
            {
                var shape = 1 - Math.Abs(k - centre) / half;
                shape *= shape;
                shape *= shape;
                var energy = _magnitude[k] * _magnitude[k];
                var weight = shape * energy;
                weighted += energy * weight;
                weights += weight;
            }

            var mean = weights > 0 ? weighted / weights : 0;
            _envelope[p] = 20 * Math.Log10(Math.Max(Math.Sqrt(mean), 1e-12));
        }

        _envelope[^1] = _envelope[^2];
    }

    /// <summary>The peak's level against the envelope: 0 dB at or above it, down to −30 dB, else nothing.</summary>
    private double Whiten(Peak peak)
    {
        var at = Math.Min(peak.Hz, MaxHz - EnvelopeStepHz) / EnvelopeStepHz;
        var i = Math.Min((int)at, _envelope.Length - 2);
        var envelope = _envelope[i] + (_envelope[i + 1] - _envelope[i]) * (at - i);
        var level = 20 * Math.Log10(Math.Max(peak.Magnitude, 1e-12)) - envelope;
        var white = level > 0 ? 0 : level > -30 ? level : -200;
        white -= 5 * peak.Hz / 1000;
        return Math.Pow(10, white / 20);
    }

    private static Subharmonic[] CreateSubharmonics()
    {
        var list = new List<Subharmonic>();
        for (var harmonic = 1; harmonic <= 5; harmonic++)
        {
            var semitones = 12 * Math.Log2(harmonic);
            var strength = 1 / Math.Max(Math.Log2(harmonic) / 2, 1);
            while (semitones >= 12 - 1e-5) semitones -= 12;
            var same = list.FindIndex(s => Math.Abs(s.Semitones - semitones) < 1e-5);
            if (same >= 0) list[same] = list[same] with { Weight = list[same].Weight + strength };
            else list.Add(new Subharmonic(semitones, strength, Math.Pow(2, -semitones / 12)));
        }

        // The weight multiplies the squared magnitude, so it is squared too.
        return list.Select(s => s with { Weight = s.Weight * s.Weight }).ToArray();
    }
}
