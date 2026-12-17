using static Coral.Inference.MoodModel;

namespace Coral.Inference;

/// <summary>Receives the mel frames <see cref="TrackEmbedder"/> computes, in order.</summary>
internal interface IMelSink
{
    void PushFrame(int frame, ReadOnlySpan<float> bands);
}

/// <summary>
/// A track's mood from <see cref="MoodModel.PatchesPerTrack"/> MusiCNN patches spread over the middle 80 % of the
/// track: the mean of each head's score over the patches (valence and energy too, with the DEAM head). Not thread-safe: one track at a time per instance.
/// </summary>
internal sealed class MoodClassifier : IMelSink
{
    private const int Bands = EmbeddingModel.Bands;

    private readonly IMoodBackend _backend;
    private readonly float[] _ring = new float[PatchSize];                // last 187 frames; slot = frame % 187
    private readonly float[] _patches = new float[PatchesPerTrack * PatchSize];
    private readonly float[] _moods = new float[PatchesPerTrack * ScoresPerPatch];
    private readonly List<int> _ends = new(PatchesPerTrack);              // last frame of each patch to take

    private int _taken;
    private int _next;

    public MoodClassifier(IMoodBackend backend) => _backend = backend;

    /// <summary>Starts a new track of about <paramref name="expectedFrames"/> mel frames (0 when unknown: no mood).</summary>
    public void Reset(long expectedFrames)
    {
        _taken = 0;
        _next = 0;
        _ends.Clear();
        _ends.AddRange(PatchEnds(expectedFrames));
    }

    /// <summary>The last frame of each patch to read, in order: evenly spread over the middle 80 % of the track.</summary>
    internal static IEnumerable<int> PatchEnds(long frames)
    {
        long first = frames / 10, last = frames * 9 / 10 - PatchFrames;
        if (last < first)
        {
            first = 0;
            last = frames - PatchFrames;
        }

        if (last < 0) return [];
        return Enumerable.Range(0, PatchesPerTrack)
            .Select(i => (int)(first + (last - first) * i / (PatchesPerTrack - 1)) + PatchFrames - 1)
            .Distinct()
            .ToList();
    }

    public void PushFrame(int frame, ReadOnlySpan<float> bands)
    {
        bands.CopyTo(_ring.AsSpan(frame % PatchFrames * Bands, Bands));
        if (_next >= _ends.Count || frame != _ends[_next]) return;

        // Frames frame-186..frame, oldest first.
        var destination = _patches.AsSpan(_taken * PatchSize, PatchSize);
        var start = (frame + 1) % PatchFrames * Bands;
        var tail = PatchSize - start;
        _ring.AsSpan(start, tail).CopyTo(destination);
        _ring.AsSpan(0, start).CopyTo(destination[tail..]);
        _taken++;
        _next++;
    }

    /// <summary>
    /// Ends the track: its mood (and valence and energy with the DEAM head), or null when it was too short for one
    /// patch or its length was unknown.
    /// </summary>
    public MoodResult? Complete()
    {
        if (_taken == 0) return null;
        _backend.Run(_patches, _taken, _moods);
        var sums = new float[ScoresPerPatch];
        for (var p = 0; p < _taken; p++)
        for (var s = 0; s < ScoresPerPatch; s++)
            sums[s] += _moods[p * ScoresPerPatch + s];

        var mood = new Mood(sums[0] / _taken, sums[1] / _taken, sums[2] / _taken);
        var valenceEnergy = _backend.HasValenceEnergy ? new ValenceEnergy(sums[3] / _taken, sums[4] / _taken) : null;
        return new MoodResult(mood, valenceEnergy);
    }
}
