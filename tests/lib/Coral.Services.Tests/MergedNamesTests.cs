using Xunit;

namespace Coral.Services.Tests;

/// <summary>
/// The user (task 510): genres that differ only in case, spaces, hyphens and signs are one, labels that differ only in
/// case and signs, named as most tracks have them. Nothing beyond that.
/// </summary>
public class MergedNamesTests
{
    private static readonly DateTime Start = new(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static NameSpelling Spelling(string name, int tracks, int age = 0) =>
        new(Guid.NewGuid(), name, Start.AddDays(age), tracks);

    [Theory]
    [InlineData("Hip Hop", "Hip-Hop")]
    [InlineData("Hip Hop", "hip hop")]
    [InlineData("Hip Hop", "HipHop")]
    [InlineData("Drum & Bass", "drum&bass")]
    [InlineData("R&B", "R & B")]
    [InlineData("Lo-Fi", "lofi!")]
    [InlineData("Électronique", "électronique")]
    public void Genres_DifferingInCaseSpacesHyphensAndSigns_AreOne(string a, string b) =>
        Assert.Equal(MergedNames.GenreKey(a), MergedNames.GenreKey(b));

    [Theory]
    [InlineData("Drum & Bass", "Drum and Bass")]
    [InlineData("House", "Deep House")]
    [InlineData("Électronique", "Electronique")]
    // Thai and Hindi: the vowel signs are part of the word
    [InlineData("ลูกทุ่ง", "ลกทง")]
    [InlineData("भजन", "भजना")]
    [InlineData("?", "!")]
    public void Genres_DifferingInMore_StayApart(string a, string b) =>
        Assert.NotEqual(MergedNames.GenreKey(a), MergedNames.GenreKey(b));

    [Theory]
    [InlineData("Soul:r", "Soul:R")]
    [InlineData("Exit Records", "EXIT RECORDS")]
    [InlineData("Hospital Records", "Hospital Records.")]
    public void Labels_DifferingInCaseAndSigns_AreOne(string a, string b) =>
        Assert.Equal(MergedNames.LabelKey(a), MergedNames.LabelKey(b));

    [Theory]
    [InlineData("Hospital Records", "Hospital Records Limited")]
    [InlineData("Med School", "Med-School")]
    [InlineData("Med School", "MedSchool")]
    public void Labels_DifferingInMore_StayApart(string a, string b) =>
        Assert.NotEqual(MergedNames.LabelKey(a), MergedNames.LabelKey(b));

    [Fact]
    public void Merged_IsNamedAsMostTracksHaveIt_WithTheOldestId()
    {
        var oldest = Spelling("hip hop", tracks: 3, age: 0);
        var most = Spelling("Hip Hop", tracks: 104, age: 1);
        var other = Spelling("Hip-Hop", tracks: 69, age: 2);
        var rap = Spelling("Rap", tracks: 27);

        var names = new MergedNames([most, other, oldest, rap], []);

        foreach (var spelling in new[] { oldest, most, other })
        {
            Assert.Equal(oldest.Id, names.Genres[spelling.Id].Id);
            Assert.Equal("Hip Hop", names.Genres[spelling.Id].Name);
        }
        Assert.Equal(new[] { oldest.Id, most.Id, other.Id }.Order(), names.GenreSpellings[oldest.Id].Order());
        Assert.Equal("Rap", names.Genres[rap.Id].Name);
    }

    [Fact]
    public void Merged_KeepsItsIdWhenAnotherSpellingBecomesTheMostUsed()
    {
        var first = Spelling("Exit Records", tracks: 50, age: 0);
        var later = Spelling("EXIT RECORDS", tracks: 10, age: 5);

        var before = new MergedNames([], [first, later]);
        var after = new MergedNames([], [first with { Tracks = 5 }, later with { Tracks = 80 }]);

        Assert.Equal("Exit Records", before.Labels[later.Id].Name);
        Assert.Equal("EXIT RECORDS", after.Labels[first.Id].Name);
        Assert.Equal(first.Id, before.Labels[later.Id].Id);
        Assert.Equal(first.Id, after.Labels[later.Id].Id);
    }

    [Fact]
    public void Merged_ATie_GoesToTheFirstNameInOrdinalOrder()
    {
        var names = new MergedNames([Spelling("hip hop", 5), Spelling("Hip Hop", 5)], []);
        Assert.All(names.Genres.Values, g => Assert.Equal("Hip Hop", g.Name));
    }

    [Fact]
    public void Labels_WithAnEmptyName_AreLeftOut()
    {
        var empty = Spelling(" ", tracks: 9);
        var names = new MergedNames([], [empty]);
        Assert.False(names.Labels.ContainsKey(empty.Id));
    }
}
