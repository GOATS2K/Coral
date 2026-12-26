using System.Diagnostics;
using Coral.Inference;

namespace Coral.Services.Mixes;

/// <summary>How a mix is searched.</summary>
/// <param name="Live">A live mix: tempos up to ±10 % (else ±6 %).</param>
/// <param name="Shortlist">Tracks per step the exact pass scores.</param>
/// <param name="Threads">Threads the search runs on; null: the processor count minus one.</param>
public sealed record MixSearchOptions(bool Live = false, int Shortlist = 300, int? Threads = null)
{
    public const double WindowSeconds = 20;
    public const double StepSeconds = 15;
    public double MaxTempo => Live ? 0.10 : 0.06;
}

/// <summary>One track's best match in one step.</summary>
/// <param name="Track">The track's index in the <see cref="FingerprintIndex"/>.</param>
/// <param name="Score">The mean of the frames' dot products: 1 is identical.</param>
/// <param name="Tempo">How fast the mix plays the track: 1.02 is 2 % faster.</param>
/// <param name="Pitch">The pitch moves with the tempo (no key lock).</param>
/// <param name="Position">Where in the track the step's window starts, in seconds.</param>
public sealed record TrackScore(int Track, float Score, float Tempo, bool Pitch, float Position);

/// <summary>The scores of one 20 s window of the mix, best first.</summary>
public sealed record StepScores(int Index, double Start, double End, IReadOnlyList<TrackScore> Ranked);

/// <summary>How long each part of a search took.</summary>
public sealed record MixSearchTimes(TimeSpan Rough, TimeSpan Exact);

/// <summary>What a search gives before the naming.</summary>
public sealed record MixSearch(IReadOnlyList<StepScores> Steps, MixSearchTimes Times)
{
    public static readonly MixSearch Empty = new([], new MixSearchTimes(TimeSpan.Zero, TimeSpan.Zero));

    /// <summary>This search and its next part.</summary>
    public MixSearch With(MixSearch part) =>
        new([..Steps, ..part.Steps], new MixSearchTimes(Times.Rough + part.Times.Rough, Times.Exact + part.Times.Exact));
}

/// <summary>
/// Scores every window of a mix against every fingerprint, following the audio matching of M. Müller, F. Kurth and
/// M. Clausen (ISMIR 2005): a window's CENS frames slide over each track's, and the score at a position is the mean
/// of the frames' dot products.
/// <list type="bullet">
/// <item>A window of 20 s every 15 s.</item>
/// <item>Tempo: the mix plays a track s times as fast, so its window is read at s frames per track frame.</item>
/// <item>Pitch: without key lock the pitch rises with the tempo by 12 · log2(s) semitones; the window is read from
/// the mix's chroma shifted by the nearest third of a semitone. Both are tried.</item>
/// <item>The mix is searched in parts of <see cref="PartSteps"/> steps (5 min), so what is found can show on the way.</item>
/// <item>A rough pass against every track (5 frames averaged, 4 tempos, 5 phases of the averaging), then an exact
/// pass against the best <see cref="MixSearchOptions.Shortlist"/> of the step at every 1 % of tempo.</item>
/// </list>
/// Runs on threads of below-normal priority. Each thread writes only its own tracks' or steps' results.
/// </summary>
public static class MixMatcher
{
    private const int Bins = Chroma.Bins;
    private const int Coarse = FingerprintIndex.CoarseFrames;
    private const int Phases = Coarse;

    /// <summary>Steps in one part of a search.</summary>
    public const int PartSteps = 20;

    /// <summary>Fingerprint frames in one window (20 s).</summary>
    public static readonly int WindowFrames = (int)Math.Round(MixSearchOptions.WindowSeconds * Chroma.FingerprintRate);

    /// <summary>Rough frames in one window.</summary>
    private static readonly int CoarseWindow = (WindowFrames - Phases + 1) / Coarse;

    /// <summary>Searches the whole mix.</summary>
    public static MixSearch Search(MixChroma mix, FingerprintIndex index, MixSearchOptions options,
        CancellationToken cancellationToken = default) =>
        Parts(mix, index, options, cancellationToken).Aggregate(MixSearch.Empty, (all, part) => all.With(part));

    /// <summary>Searches the mix part by part, from its start. Each part is searched when it is asked for.</summary>
    public static IEnumerable<MixSearch> Parts(MixChroma mix, FingerprintIndex index, MixSearchOptions options,
        CancellationToken cancellationToken = default)
    {
        var all = index.Count == 0 ? 0 : StepCount(mix.DurationSeconds);
        for (var first = 0; first < all; first += PartSteps)
            yield return SearchPart(mix, index, options, first, Math.Min(PartSteps, all - first), cancellationToken);
    }

    private static MixSearch SearchPart(MixChroma mix, FingerprintIndex index, MixSearchOptions options, int first, int steps,
        CancellationToken cancellationToken)
    {
        var threads = options.Threads ?? Math.Max(1, Environment.ProcessorCount - 1);
        var clock = Stopwatch.StartNew();
        var roughTempos = RoughTempos(options.MaxTempo);
        var roughQueries = RoughQueries(mix, first, steps, roughTempos);
        var rough = new float[steps * index.Count];
        BackgroundWork.For(index.Count, threads, t => RoughTrack(index, t, steps, roughQueries, rough), cancellationToken);
        var roughTime = clock.Elapsed;

        clock.Restart();
        var exactTempos = ExactTempos(options.MaxTempo);
        var results = new StepScores[steps];
        BackgroundWork.For(steps, threads, k =>
        {
            var shortlist = Shortlist(rough.AsSpan(k * index.Count, index.Count), options.Shortlist);
            var ranked = ExactStep(mix, index, first + k, shortlist, exactTempos);
            var start = (first + k) * MixSearchOptions.StepSeconds;
            results[k] = new StepScores(first + k, start, start + MixSearchOptions.WindowSeconds, ranked);
        }, cancellationToken);
        return new MixSearch(results, new MixSearchTimes(roughTime, clock.Elapsed));
    }

    public static int StepCount(double durationSeconds) => durationSeconds < MixSearchOptions.WindowSeconds
        ? 0
        : (int)Math.Floor((durationSeconds - MixSearchOptions.WindowSeconds) / MixSearchOptions.StepSeconds) + 1;

    /// <summary>4 tempos spread over the range: ±0.75 and ±0.25 of the largest.</summary>
    internal static double[] RoughTempos(double max) => [1 - 0.75 * max, 1 - 0.25 * max, 1 + 0.25 * max, 1 + 0.75 * max];

    /// <summary>Every 1 % from −max to +max.</summary>
    internal static double[] ExactTempos(double max)
    {
        var steps = (int)Math.Round(max * 100);
        return Enumerable.Range(-steps, 2 * steps + 1).Select(i => 1 + i / 100.0).ToArray();
    }

    /// <summary>A query: the bytes of one tempo and pitch variant of a window.</summary>
    private sealed record Query(byte[] Bytes, double Tempo, bool Pitch);

    /// <summary>Per step, the rough queries: each tempo with and without pitch, at each phase of the averaging.</summary>
    private static byte[][][] RoughQueries(MixChroma mix, int first, int steps, double[] tempos)
    {
        var length = ByteDot.Padded(CoarseWindow * Bins);
        var frames = new float[WindowFrames * Bins];
        var coarse = new float[Bins];
        var all = new byte[steps][][];
        for (var k = 0; k < steps; k++)
        {
            var list = new List<byte[]>();
            foreach (var tempo in tempos)
                foreach (var pitch in new[] { false, true })
                {
                    Window(mix, first + k, tempo, pitch, frames);
                    for (var phase = 0; phase < Phases; phase++)
                    {
                        var bytes = new byte[length];
                        for (var i = 0; i < CoarseWindow; i++)
                        {
                            Array.Clear(coarse);
                            for (var j = phase + i * Coarse; j < phase + (i + 1) * Coarse; j++)
                                for (var c = 0; c < Bins; c++) coarse[c] += frames[j * Bins + c];
                            Chroma.Normalise(coarse);
                            Chroma.Quantise(coarse, bytes.AsSpan(i * Bins, Bins));
                        }
                        list.Add(bytes);
                    }
                }
            all[k] = list.ToArray();
        }
        return all;
    }

    private static void RoughTrack(FingerprintIndex index, int t, int steps, byte[][][] queries, float[] rough)
    {
        var positions = index.CoarseCounts[t] - CoarseWindow + 1;
        var tracks = index.Count;
        if (positions <= 0)
        {
            for (var k = 0; k < steps; k++) rough[k * tracks + t] = float.MinValue;
            return;
        }
        var frames = index.Coarse[t];
        var scale = 1f / (CoarseWindow * Chroma.Levels * Chroma.Levels);
        for (var k = 0; k < steps; k++)
        {
            var best = int.MinValue;
            foreach (var query in queries[k])
                best = Math.Max(best, ByteDot.Best(frames, Bins, positions, query, out _));
            rough[k * tracks + t] = best * scale;
        }
    }

    /// <summary>The indices of the <paramref name="count"/> highest scores.</summary>
    private static int[] Shortlist(ReadOnlySpan<float> scores, int count)
    {
        var order = new int[scores.Length];
        for (var i = 0; i < order.Length; i++) order[i] = i;
        var keys = scores.ToArray();
        for (var i = 0; i < keys.Length; i++) keys[i] = -keys[i];
        Array.Sort(keys, order);
        var kept = 0;
        while (kept < Math.Min(count, order.Length) && keys[kept] < float.MaxValue) kept++;
        return order[..kept];
    }

    private static TrackScore[] ExactStep(MixChroma mix, FingerprintIndex index, int k, int[] shortlist, double[] tempos)
    {
        var length = ByteDot.Padded(WindowFrames * Bins);
        var frames = new float[WindowFrames * Bins];
        var queries = new List<Query>();
        foreach (var tempo in tempos)
            foreach (var pitch in tempo == 1 ? new[] { false } : new[] { false, true })
            {
                Window(mix, k, tempo, pitch, frames);
                var bytes = new byte[length];
                Chroma.Quantise(frames, bytes);
                queries.Add(new Query(bytes, tempo, pitch));
            }

        var scale = 1f / (WindowFrames * Chroma.Levels * Chroma.Levels);
        var scores = new TrackScore[shortlist.Length];
        for (var i = 0; i < shortlist.Length; i++)
        {
            var t = shortlist[i];
            var positions = index.FrameCounts[t] - WindowFrames + 1;
            if (positions <= 0)
            {
                scores[i] = new TrackScore(t, 0, 1, false, 0);
                continue;
            }
            var best = int.MinValue;
            var bestPosition = 0;
            var bestQuery = queries[0];
            foreach (var query in queries)
            {
                var sum = ByteDot.Best(index.Frames[t], Bins, positions, query.Bytes, out var position);
                if (sum <= best) continue;
                best = sum;
                bestPosition = position;
                bestQuery = query;
            }
            scores[i] = new TrackScore(t, best * scale, (float)bestQuery.Tempo, bestQuery.Pitch,
                (float)(bestPosition / Chroma.FingerprintRate));
        }
        Array.Sort(scores, (a, b) => b.Score.CompareTo(a.Score));
        return scores;
    }

    /// <summary>
    /// Step <paramref name="k"/>'s window as a track at normal speed would hold it: fingerprint frame j is the mean of
    /// the mix's full-rate frames at 4j to 4j + 3 track frames, which the mix plays at (4j + m) / s. With
    /// <paramref name="pitch"/>, the frames are read from the chroma shifted 12 · log2(s) semitones higher.
    /// </summary>
    internal static void Window(MixChroma mix, int k, double tempo, bool pitch, Span<float> frames)
    {
        var start = k * MixSearchOptions.StepSeconds * Chroma.FrameRate;
        var thirds = pitch ? (int)Math.Round(3 * 12 * Math.Log2(tempo)) : 0;
        var source = mix.Frames(Math.Clamp(thirds, -Chroma.MaxShift, Chroma.MaxShift));
        for (var j = 0; j < WindowFrames; j++)
        {
            var frame = frames.Slice(j * Bins, Bins);
            frame.Clear();
            for (var m = 0; m < Chroma.FramesPerFingerprintFrame; m++)
                AddInterpolated(source, start + (Chroma.FramesPerFingerprintFrame * j + m) / tempo, frame);
            Chroma.Normalise(frame);
        }
    }

    private static void AddInterpolated(float[] frames, double position, Span<float> target)
    {
        var count = frames.Length / Bins;
        var low = (int)Math.Floor(position);
        var fraction = (float)(position - low);
        for (var side = 0; side < 2; side++)
        {
            var frame = low + side;
            if (frame < 0 || frame >= count) continue;
            var weight = side == 0 ? 1 - fraction : fraction;
            var row = frames.AsSpan(frame * Bins, Bins);
            for (var c = 0; c < Bins; c++) target[c] += weight * row[c];
        }
    }
}

/// <summary>Runs work items on threads of below-normal priority, so a search leaves room for playback and the rest.</summary>
internal static class BackgroundWork
{
    public static void For(int count, int threads, Action<int> body, CancellationToken cancellationToken)
    {
        var next = -1;
        Exception? failure = null;
        var workers = Enumerable.Range(0, Math.Max(1, Math.Min(threads, count))).Select(_ => new Thread(() =>
        {
            try
            {
                int item;
                while ((item = Interlocked.Increment(ref next)) < count && Volatile.Read(ref failure) == null)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    body(item);
                }
            }
            catch (Exception ex)
            {
                Interlocked.CompareExchange(ref failure, ex, null);
            }
        })
        {
            IsBackground = true,
            Priority = ThreadPriority.BelowNormal,
            Name = "Coral mix search",
        }).ToList();
        workers.ForEach(w => w.Start());
        workers.ForEach(w => w.Join());
        if (failure is OperationCanceledException) cancellationToken.ThrowIfCancellationRequested();
        if (failure != null) throw new AggregateException(failure);
    }
}
