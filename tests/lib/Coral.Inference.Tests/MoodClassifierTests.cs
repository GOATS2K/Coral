using static Coral.Inference.MoodModel;

namespace Coral.Inference.Tests;

/// <summary>Which mel frames the mood model reads, and how the scores are averaged, with a fake model.</summary>
public class MoodClassifierTests
{
    [Fact]
    public void PatchEnds_SpreadOverTheMiddle80Percent()
    {
        var ends = MoodClassifier.PatchEnds(10_000).ToList();

        Assert.Equal(PatchesPerTrack, ends.Count);
        Assert.Equal(1_000 + PatchFrames - 1, ends[0]);
        Assert.Equal(9_000 - 1, ends[^1]);
        Assert.Equal(ends.Order(), ends);
    }

    [Fact]
    public void PatchEnds_ShortTrack_UsesAllOfIt()
    {
        // The middle 80 % of 220 frames is shorter than one patch
        var ends = MoodClassifier.PatchEnds(220).ToList();

        Assert.Equal(PatchFrames - 1, ends[0]);
        Assert.Equal(219, ends[^1]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(PatchFrames - 1)]
    public void PatchEnds_TooShortOrUnknown_None(long frames) => Assert.Empty(MoodClassifier.PatchEnds(frames));

    [Fact]
    public void Patches_AreConsecutiveFramesInOrder()
    {
        var backend = new FakeMoodBackend();
        var classifier = new MoodClassifier(backend);
        classifier.Reset(2_000);

        var bands = new float[EmbeddingModel.Bands];
        for (var frame = 0; frame < 2_000; frame++)
        {
            Array.Fill(bands, frame);
            classifier.PushFrame(frame, bands);
        }

        var result = classifier.Complete();

        Assert.NotNull(result);
        var mood = result.Mood;
        var ends = MoodClassifier.PatchEnds(2_000).ToList();
        Assert.Equal(ends.Count, backend.Patches.Count);
        for (var p = 0; p < ends.Count; p++)
        for (var f = 0; f < PatchFrames; f++)
            Assert.Equal(ends[p] - PatchFrames + 1 + f, backend.Patches[p][f * EmbeddingModel.Bands]);

        // The fake model scores a patch by its first frame: the mood is the mean over the patches.
        Assert.Equal(backend.Scores.Average(s => s[0]), mood.Aggressive, 4);
        Assert.Equal(backend.Scores.Average(s => s[1]), mood.Relaxed, 4);
        Assert.Equal(backend.Scores.Average(s => s[2]), mood.Happy, 4);
        Assert.Null(result.ValenceEnergy);
    }

    [Fact]
    public void ValenceEnergy_IsTheMeanOverThePatches()
    {
        var backend = new FakeMoodBackend(valenceEnergy: true);
        var classifier = new MoodClassifier(backend);
        classifier.Reset(2_000);

        var bands = new float[EmbeddingModel.Bands];
        for (var frame = 0; frame < 2_000; frame++)
        {
            Array.Fill(bands, frame);
            classifier.PushFrame(frame, bands);
        }

        var result = classifier.Complete();

        Assert.NotNull(result?.ValenceEnergy);
        Assert.Equal(backend.Scores.Average(s => s[3]), result.ValenceEnergy.Valence, 4);
        Assert.Equal(backend.Scores.Average(s => s[4]), result.ValenceEnergy.Energy, 4);
        // The mood is the same as without the DEAM head
        Assert.Equal(backend.Scores.Average(s => s[0]), result.Mood.Aggressive, 4);
    }

    [Fact]
    public void UnknownLength_NoMood()
    {
        var classifier = new MoodClassifier(new FakeMoodBackend());
        classifier.Reset(0);
        for (var frame = 0; frame < 500; frame++)
            classifier.PushFrame(frame, new float[EmbeddingModel.Bands]);

        Assert.Null(classifier.Complete());
    }

    /// <summary>Scores a patch by its first frame. With <paramref name="valenceEnergy"/>, valence and energy run 1 to 9.</summary>
    private sealed class FakeMoodBackend(bool valenceEnergy = false) : IMoodBackend
    {
        public bool HasValenceEnergy => valenceEnergy;

        public List<float[]> Patches { get; } = new();
        public List<float[]> Scores { get; } = new();

        public void Run(float[] patches, int count, float[] moods)
        {
            for (var p = 0; p < count; p++)
            {
                var patch = patches.AsSpan(p * PatchSize, PatchSize).ToArray();
                Patches.Add(patch);
                var first = patch[0] / 10_000f;
                float[] scores = [first, 1 - first, first / 2, 1 + 8 * first, 9 - 8 * first];
                Scores.Add(scores);
                scores.AsSpan(0, valenceEnergy ? ScoresPerPatch : 3).CopyTo(moods.AsSpan(p * ScoresPerPatch));
            }
        }

        public void Dispose()
        {
        }
    }
}
