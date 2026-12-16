using NSubstitute;

namespace Coral.Services.Tests.Helpers;

public static class EmbeddingSubstitutes
{
    /// <summary>The seed's DuckDB neighbours, in order; any other seed has none.</summary>
    public static void SimilarTo(this IEmbeddingService embeddings, Guid seed, IEnumerable<(Guid TrackId, double Distance)> neighbours)
    {
        var list = neighbours.Select(n => new SimilarTrack(n.TrackId, n.Distance)).ToList();
        embeddings.GetSimilarTracksForTracksAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<int>(), Arg.Any<double>())
            .Returns(call => call.Arg<IReadOnlyCollection<Guid>>()
                .Distinct()
                .ToDictionary(id => id, id => id == seed ? list : new List<SimilarTrack>()));
    }
}
