using Coral.Inference;
using Coral.Services.Mixes;
using Xunit;

namespace Coral.Services.Tests;

public class MixMatcherTests
{
    private const int Bins = Chroma.Bins;

    /// <summary>A made-up track: chroma that wanders slowly, as music does, scaled to length 1.</summary>
    private static float[] Track(Random random, double seconds)
    {
        var frames = (int)(seconds * Chroma.FingerprintRate);
        var values = new float[frames * Bins];
        var state = Enumerable.Range(0, Bins).Select(_ => random.NextSingle()).ToArray();
        for (var j = 0; j < frames; j++)
        {
            for (var c = 0; c < Bins; c++)
                state[c] = Math.Clamp(state[c] + (random.NextSingle() - 0.5f) * 0.4f, 0, 1);
            state.CopyTo(values, j * Bins);
            Chroma.Normalise(values.AsSpan(j * Bins, Bins));
        }
        return values;
    }

    private static byte[] Bytes(float[] values)
    {
        var bytes = new byte[values.Length];
        Chroma.Quantise(values, bytes);
        return bytes;
    }

    /// <summary>
    /// A mix that plays <paramref name="track"/> from <paramref name="offset"/> s of it, starting at
    /// <paramref name="start"/> s, <paramref name="tempo"/> times as fast; with <paramref name="semitones"/> of pitch.
    /// Silence elsewhere. Its full-rate frames are the track's frames read at the right times.
    /// </summary>
    private static MixChroma Mix(float[] track, double mixSeconds, double start, double offset, double tempo, int semitones)
    {
        var frames = (int)(mixSeconds * Chroma.FrameRate);
        var trackFrames = track.Length / Bins;
        var shifted = new float[2 * Chroma.MaxShift + 1][];
        for (var k = -Chroma.MaxShift; k <= Chroma.MaxShift; k++)
        {
            // Reading the bins k thirds higher undoes k / 3 semitones of pitch; between semitones, the two nearest mix
            var rotate = semitones - k / 3.0;
            var whole = (int)Math.Floor(rotate);
            var part = (float)(rotate - whole);
            var values = new float[frames * Bins];
            for (var i = 0; i < frames; i++)
            {
                var seconds = i / Chroma.FrameRate;
                if (seconds < start) continue;
                // The fingerprint frame j is the mean of full-rate frames 4j..4j+3, so its centre lies 1.5 frames in
                var position = ((seconds - start) * tempo + offset) * Chroma.FingerprintRate - 1.5 / Chroma.FramesPerFingerprintFrame;
                var j = (int)Math.Round(position);
                if (j < 0 || j >= trackFrames) continue;
                for (var c = 0; c < Bins; c++)
                {
                    values[i * Bins + (c + whole + 2 * Bins) % Bins] += (1 - part) * track[j * Bins + c];
                    values[i * Bins + (c + whole + 1 + 2 * Bins) % Bins] += part * track[j * Bins + c];
                }
                Chroma.Normalise(values.AsSpan(i * Bins, Bins));
            }
            shifted[k + Chroma.MaxShift] = values;
        }
        return new MixChroma(shifted);
    }

    private sealed record TestLibrary(FingerprintIndex Index, float[][] Tracks);

    private static TestLibrary Library(int count, int seed = 1)
    {
        var random = new Random(seed);
        var tracks = Enumerable.Range(0, count).Select(_ => Track(random, 300)).ToArray();
        var index = FingerprintIndex.Build(tracks.Select((t, i) => new StoredFingerprint(new Guid(i, 0, 0, new byte[8]), Bytes(t))).ToList());
        return new TestLibrary(index, tracks);
    }

    [Theory]
    [InlineData(1.0, 0)]
    [InlineData(0.97, 0)]       // key lock
    [InlineData(1.0595, 1)]     // a semitone up with the pitch: 2^(1/12)
    [InlineData(0.9439, -1)]    // a semitone down
    public void FindsTheTrack_ItsTempoPitchAndPosition(double tempo, int semitones)
    {
        var (index, tracks) = Library(60);
        var mix = Mix(tracks[17], 240, start: 0, offset: 30, tempo, semitones);

        var search = MixMatcher.Search(mix, index, new MixSearchOptions(Shortlist: 10, Threads: 2));

        Assert.Equal(MixMatcher.StepCount(mix.DurationSeconds), search.Steps.Count);
        foreach (var step in search.Steps.Where(s => s.Start + 20 < 200))
        {
            var best = step.Ranked[0];
            Assert.Equal(17, best.Track);
            Assert.True(best.Score > 0.97, $"score {best.Score} at {step.Start}");
            // A 20 s window tells tempos 2 % apart only by a frame or so
            Assert.Equal(tempo, best.Tempo, 0.025);
            Assert.Equal(semitones != 0, best.Pitch);
            Assert.Equal(30 + step.Start * tempo, best.Position, 1.0);
            Assert.True(step.Ranked[1].Score < best.Score - 0.05);
        }
    }

    [Fact]
    public void LiveMix_FindsTempos8PercentOff()
    {
        var (index, tracks) = Library(30);
        var mix = Mix(tracks[3], 120, start: 0, offset: 0, tempo: 1.08, semitones: 0);

        var normal = MixMatcher.Search(mix, index, new MixSearchOptions(Shortlist: 10, Threads: 1));
        var live = MixMatcher.Search(mix, index, new MixSearchOptions(Live: true, Shortlist: 10, Threads: 1));

        Assert.All(live.Steps, s => Assert.Equal(1.08, s.Ranked[0].Tempo, 0.025));
        Assert.True(live.Steps[0].Ranked[0].Score > normal.Steps[0].Ranked[0].Score);
    }

    [Fact]
    public void AMixIsSearchedInParts_ThatGoOnWhereTheLastEnded()
    {
        var (index, tracks) = Library(5);
        var parts = MixMatcher.Parts(Mix(tracks[3], 290, 0, 0, 1, 0), index, new MixSearchOptions()).ToList();
        Assert.Single(parts);
        parts = MixMatcher.Parts(Mix(tracks[3], 340, 0, 0, 1, 0), index, new MixSearchOptions()).ToList();
        Assert.Equal([20, 2], parts.Select(p => p.Steps.Count));
        Assert.Equal(Enumerable.Range(0, 22), parts.SelectMany(p => p.Steps).Select(s => s.Index));
        Assert.Equal(300, parts[1].Steps[0].Start);
    }

    [Fact]
    public void ShortMix_HasNoSteps()
    {
        var (index, tracks) = Library(5);
        var search = MixMatcher.Search(Mix(tracks[0], 15, 0, 0, 1, 0), index, new MixSearchOptions());
        Assert.Empty(search.Steps);
    }

    [Fact]
    public void TracksShorterThanAWindow_AreSkipped()
    {
        var random = new Random(4);
        var index = FingerprintIndex.Build([
            new StoredFingerprint(Guid.NewGuid(), Bytes(Track(random, 10))),
            new StoredFingerprint(Guid.NewGuid(), Bytes(Track(random, 120))),
        ]);
        var mix = Mix(Track(random, 120), 60, 0, 0, 1, 0);
        var search = MixMatcher.Search(mix, index, new MixSearchOptions(Threads: 1));
        Assert.All(search.Steps, s => Assert.Equal([1], s.Ranked.Select(r => r.Track)));
    }

    [Fact]
    public void ByteScores_AreWithin0Point002OfFloatScores()
    {
        var random = new Random(2);
        var a = Track(random, 20);
        var b = Track(random, 20);
        for (var i = 0; i < a.Length; i++) b[i] = 0.7f * a[i] + 0.3f * b[i];
        for (var j = 0; j < a.Length / Bins; j++) Chroma.Normalise(b.AsSpan(j * Bins, Bins));

        var frames = a.Length / Bins;
        var exact = Enumerable.Range(0, a.Length).Sum(i => (double)a[i] * b[i]) / frames;
        var query = new byte[ByteDot.Padded(a.Length)];
        Chroma.Quantise(b, query);
        var reference = new byte[a.Length + ByteDot.Width];
        Chroma.Quantise(a, reference);
        var bytes = ByteDot.Dot(reference, query) / (double)(frames * Chroma.Levels * Chroma.Levels);

        Assert.True(exact is > 0.8 and < 0.999);
        Assert.Equal(exact, bytes, 0.002);
    }

    [Fact]
    public void ByteDot_MatchesAPlainLoop()
    {
        var random = new Random(3);
        var a = Enumerable.Range(0, 160).Select(_ => (byte)random.Next(128)).ToArray();
        var q = Enumerable.Range(0, 128).Select(_ => (byte)random.Next(128)).ToArray();
        var plain = Enumerable.Range(0, 128).Sum(i => a[i] * q[i]);
        Assert.Equal(plain, ByteDot.Dot(a, q));

        var best = ByteDot.Best(a, Bins, 3, q, out var position);
        var each = Enumerable.Range(0, 3).Select(p => Enumerable.Range(0, 128).Sum(i => a[p * Bins + i] * q[i])).ToArray();
        Assert.Equal(each.Max(), best);
        Assert.Equal(Array.IndexOf(each, each.Max()), position);
    }

    [Fact]
    public void Cancelling_StopsTheSearch()
    {
        var (index, tracks) = Library(20);
        var mix = Mix(tracks[0], 300, 0, 0, 1, 0);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => MixMatcher.Search(mix, index, new MixSearchOptions(), cancel.Token));
    }
}
