using Coral.Services.Mixes;
using Xunit;

namespace Coral.Services.Tests;

public class TracklistTextTests
{
    [Theory]
    [InlineData("04:15 Odd Lantern - Slow Harbour", 255, "Odd Lantern", "Slow Harbour")]
    [InlineData("[04:15] Odd Lantern – Slow Harbour (VIP)", 255, "Odd Lantern", "Slow Harbour (VIP)")]
    [InlineData("(1:04:15) Odd Lantern - Slow Harbour", 3855, "Odd Lantern", "Slow Harbour")]
    [InlineData("64:15 Odd Lantern - Slow Harbour", 3855, "Odd Lantern", "Slow Harbour")]
    [InlineData("12. Odd Lantern - Slow Harbour 04:15", 255, "Odd Lantern", "Slow Harbour")]
    [InlineData("3) 04:15 | Odd Lantern — Slow Harbour - Dub", 255, "Odd Lantern", "Slow Harbour - Dub")]
    [InlineData("04:15 Slow Harbour", 255, "", "Slow Harbour")]
    [InlineData("04:15 ID - ID", 255, null, null)]
    [InlineData("04:15 ID", 255, null, null)]
    [InlineData("04:15 ?ID? - ?ID?", 255, null, null)]
    [InlineData("04:15", 255, null, null)]
    public void ALine(string line, int start, string? artist, string? title)
    {
        var read = TracklistText.Parse(line, 7200);
        Assert.Equal(new TextTune(start, false, artist, title), Assert.Single(read.Tunes));
        Assert.Equal(0, read.WithoutTime);
    }

    [Theory]
    [InlineData("[03:38] Odd Lantern - Slow Harbour (North Quay Remix) [Tidewater]", "Slow Harbour (North Quay Remix) [Tidewater]", "Slow Harbour (North Quay Remix)", false)]
    [InlineData("03:38 Odd Lantern - Slow Harbour [Tidewater] [TW 012]", "Slow Harbour [Tidewater] [TW 012]", "Slow Harbour", false)]
    [InlineData("03:38 Odd Lantern - Slow Harbour [Dub Works]", "Slow Harbour [Dub Works]", "Slow Harbour", false)]
    [InlineData("03:38 Odd Lantern - Slow Harbour [VIP]", "Slow Harbour [VIP]", "Slow Harbour [VIP]", false)]
    [InlineData("03:38 Odd Lantern - Slow Harbour [North Quay Remix] [Tidewater]", "Slow Harbour [North Quay Remix] [Tidewater]", "Slow Harbour [North Quay Remix]", false)]
    [InlineData("07. [03:38] Odd Lantern - Slow Harbour (?)", "Slow Harbour", "Slow Harbour", true)]
    [InlineData("03:38 Odd Lantern - Slow Harbour (?) [Tidewater]", "Slow Harbour [Tidewater]", "Slow Harbour", true)]
    public void TheLabelTheNumberAndTheQuestionMark_AreNoPartOfTheName(string line, string title, string withoutLabel, bool maybe)
    {
        var tune = Assert.Single(TracklistText.Parse(line, 7200).Tunes);
        Assert.Equal(new TextTune(218, false, "Odd Lantern", title, maybe), tune);
        Assert.Equal(withoutLabel, TracklistText.WithoutLabel(tune.Title!));
    }

    [Fact]
    public void AnUnknownTuneWithALabel_IsIdId() =>
        Assert.Equal(new TextTune(218, false, null, null), Assert.Single(TracklistText.Parse("03:38 ID - ID [Tidewater]", 7200).Tunes));

    [Theory]
    [InlineData("00:00 01 Odd Lantern - A\n03:00 02 Mira Holt - B\nno time\n09:00 04 ID - ID", "Odd Lantern; Mira Holt; ")]
    [InlineData("01 Odd Lantern - A 00:00\n02 Mira Holt - B 03:00", "Odd Lantern; Mira Holt")]
    [InlineData("00:00 4 Harbours - A\n03:00 90 Lanterns - B", "4 Harbours; 90 Lanterns")] // artists
    [InlineData("00:00 1 Harbour - A\n03:00 Mira Holt - B", "1 Harbour; Mira Holt")]
    public void NumbersAtTheStart_AreLeftOut_WhenTheyCountTheLines(string text, string artists) =>
        Assert.Equal(artists, string.Join("; ", TracklistText.Parse(text, 7200).Tunes.Select(t => t.Artist)));

    [Fact]
    public void LinesWithoutATimeInsideTheMix_AreCounted_AndWPlaysOverTheLastOne()
    {
        var read = TracklistText.Parse("My tracklist\r\n\r\n00:00 Odd Lantern - Slow Harbour\r\nw/ Mira Holt - Two Rivers\r\n99:00 Tallow - Late\r\n", 3600);
        Assert.Equal([new TextTune(0, false, "Odd Lantern", "Slow Harbour"), new TextTune(0, true, "Mira Holt", "Two Rivers")], read.Tunes);
        Assert.Equal(2, read.WithoutTime);
    }

    [Fact]
    public void ExportThenImport_GivesTheSameList()
    {
        TextTune[] tunes =
        [
            new(0, false, "Odd Lantern", "Slow Harbour"), new(0, true, "Kite Theory", "Paper Engine (Acapella)"), new(655, false, null, null),
            new(858, false, "", "Untitled Dub"), new(3855, false, "Mira Holt, Tallow", "Two Rivers", true),
        ];
        var text = TracklistText.Format(tunes);
        Assert.Equal("00:00 Odd Lantern - Slow Harbour\nw/ Kite Theory - Paper Engine (Acapella)\n10:55 ID - ID\n14:18 Untitled Dub\n1:04:15 Mira Holt, Tallow - Two Rivers (?)", text);
        Assert.Equal(tunes, TracklistText.Parse(text, 7200).Tunes);
    }
}
