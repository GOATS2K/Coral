using ATL.AudioData;
using Coral.Services.Indexer;
using Coral.TestProviders;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>
/// The label, catalog number, UPC and date Coral reads from each format (ReleaseTags), by every name. Tag names are
/// written with ATL. Dates are written with ffmpeg, as ATL writes a date as a full timestamp.
/// </summary>
public class ReleaseTagsTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("coral-release-tags-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static readonly string Source = Directory
        .GetFiles(TestDataRepository.NeptuneDiscovery.LibraryPath, "*.flac").Order().First();

    /// <summary>The formats, and the ffmpeg options that make one second of each (ID3v2.4 for MP3 unless asked).</summary>
    public static TheoryData<string> Formats => ["flac", "mp3", "mp3v23", "m4a", "ogg", "wav", "aiff"];

    private static string[] EncoderOptions(string format) => format switch
    {
        "flac" => ["-c:a", "flac"],
        "mp3" => ["-c:a", "libmp3lame", "-id3v2_version", "4"],
        "mp3v23" => ["-c:a", "libmp3lame", "-id3v2_version", "3"],
        "m4a" => ["-c:a", "aac"],
        "ogg" => Tagging.TagFixtures.Vorbis,
        "wav" => ["-c:a", "pcm_s16le"],
        "aiff" => ["-c:a", "pcm_s16be", "-write_id3v2", "1"],
        _ => throw new ArgumentOutOfRangeException(nameof(format)),
    };

    private static string Extension(string format) => format == "mp3v23" ? "mp3" : format;

    /// <summary>One second of audio in the format, with the date written as given (none: no date).</summary>
    private async Task<string> Make(string format, string? date = null)
    {
        var path = Path.Combine(_folder, $"{Guid.NewGuid():N}.{Extension(format)}");
        string[] metadata = date == null ? [] : ["-metadata", $"date={date}"];
        await CliWrap.Cli.Wrap("ffmpeg")
            .WithArguments(["-hide_banner", "-loglevel", "error", "-i", Source, "-map", "0:a:0", "-map_metadata", "-1",
                "-t", "1", .. EncoderOptions(format), .. metadata, "-y", path])
            .ExecuteAsync();
        return path;
    }

    /// <summary>The file with these tags written by ATL. WAV gets an ID3v2 chunk, as taggers write labels there.</summary>
    private async Task<ReleaseTags> Tagged(string format, Action<ATL.Track> tag)
    {
        var path = await Make(format);
        var track = new ATL.Track(path);
        tag(track);
        if (format == "wav")
            await track.SaveAsync(MetaDataIOFactory.TagType.ID3V2);
        else
            await track.SaveAsync();
        return ReleaseTags.Read(AtlFile.Read(path));
    }

    private async Task<string?> DateOf(string format, string date) =>
        ReleaseTags.Read(AtlFile.Read(await Make(format, date))).Date;

    [Fact]
    public void ThisAtlStillHasWhatDateTextReads()
    {
        // ATL keeps a date's text in private members. After an ATL upgrade that moved them, this fails: dates would
        // come out as their year alone.
        Assert.True(AtlFile.DateTextReadable);
    }

    [SkippableTheory]
    [MemberData(nameof(Formats))]
    public async Task Label_FromLabel_Organization_OrPublisher_LabelFirst(string format)
    {
        Ffmpeg.SkipUnlessInstalled();

        Assert.Equal("Moon Records", (await Tagged(format, t => t.AdditionalFields["LABEL"] = "Moon Records")).Label);
        Assert.Equal("Moon Records", (await Tagged(format, t => t.AdditionalFields["ORGANIZATION"] = "Moon Records")).Label);
        Assert.Equal("Moon Records", (await Tagged(format, t => t.Publisher = "Moon Records")).Label);
        Assert.Equal("Moon Records", (await Tagged(format, t =>
        {
            t.Publisher = "Orbit Publishing";
            t.AdditionalFields["LABEL"] = "Moon Records";
        })).Label);
    }

    [SkippableFact]
    public async Task Label_TwoLabels_TheFirst()
    {
        Ffmpeg.SkipUnlessInstalled();

        // "One;Two" in one LABEL field, as ffmpeg writes it
        var path = Path.Combine(_folder, $"{Guid.NewGuid():N}.flac");
        await CliWrap.Cli.Wrap("ffmpeg")
            .WithArguments(["-hide_banner", "-loglevel", "error", "-i", Source, "-map", "0:a:0", "-map_metadata", "-1",
                "-t", "1", "-c:a", "flac", "-metadata", "LABEL=One;Two", "-y", path])
            .ExecuteAsync();
        Assert.Equal("One", ReleaseTags.Read(AtlFile.Read(path)).Label);
        // Two LABEL fields
        Assert.Equal("One", (await Tagged("flac", t => t.AdditionalFields["LABEL"] = "One\u02F5Two")).Label);
        Assert.Equal("One", (await Tagged("flac", t => t.Publisher = "One; Two")).Label);
    }

    [SkippableTheory]
    [MemberData(nameof(Formats))]
    public async Task CatalogNumber_AndUpc_ByEveryName(string format)
    {
        Ffmpeg.SkipUnlessInstalled();

        Assert.Equal("MOON-001", (await Tagged(format, t => t.CatalogNumber = "MOON-001")).CatalogNumber);
        Assert.Equal("MOON-001", (await Tagged(format, t => t.AdditionalFields["CATALOG"] = "MOON-001")).CatalogNumber);
        Assert.Equal("0123456789012", (await Tagged(format, t => t.AdditionalFields["UPC"] = "0123456789012")).Upc);
        Assert.Equal("0123456789012", (await Tagged(format, t => t.AdditionalFields["BARCODE"] = "0 12345-67890 12")).Upc);
        Assert.Equal("4006381333931", (await Tagged(format, t => t.AdditionalFields["EAN"] = "4006381333931")).Upc);
        Assert.Null((await Tagged(format, t => t.AdditionalFields["UPC"] = "none")).Upc);
    }

    [SkippableFact]
    public async Task M4a_LowerCaseNames()
    {
        Ffmpeg.SkipUnlessInstalled();

        var tags = await Tagged("m4a", t =>
        {
            t.AdditionalFields["label"] = "Moon Records";
            t.AdditionalFields["catalognumber"] = "MOON-001";
            t.AdditionalFields["upc"] = "0123456789012";
        });

        Assert.Equal(new ReleaseTags("Moon Records", "MOON-001", "0123456789012", null), tags);
    }

    [SkippableTheory]
    [MemberData(nameof(Formats))]
    public async Task Date_AsMuchAsTheTagHas(string format)
    {
        Ffmpeg.SkipUnlessInstalled();

        Assert.Equal("2021", await DateOf(format, "2021"));
        Assert.Equal("2021-05-14", await DateOf(format, "2021-05-14"));
        // A date that can't exist counts as its year
        Assert.Equal("2021", await DateOf(format, "2021-02-30"));
        if (format == "mp3v23")
            return; // ID3v2.3 keeps the year and the day apart (TYER, TDAT): ffmpeg writes no month alone or time
        Assert.Equal("2021-05", await DateOf(format, "2021-05"));
        Assert.Equal("2021-05-14", await DateOf(format, "2021-05-14T10:30:00"));
    }

    [SkippableFact]
    public async Task Date_YyyyMmDd_InAnM4a()
    {
        Ffmpeg.SkipUnlessInstalled();

        Assert.Equal("2021-05-14", await DateOf("m4a", "20210514"));
    }

    [Theory]
    [InlineData("2021", 2021, "2021")]
    [InlineData("2021-05", 2021, "2021-05")]
    [InlineData("2021-05-14", 2021, "2021-05-14")]
    [InlineData("2021/05/14", 2021, "2021-05-14")]
    [InlineData("2021.05.14", 2021, "2021-05-14")]
    [InlineData("20210514", 2021, "2021-05-14")]
    [InlineData("202105", 2021, "2021-05")]
    [InlineData("2021-05-14T10:30:00Z", 2021, "2021-05-14")]
    [InlineData("2021-05-14 10:30", 2021, "2021-05-14")]
    [InlineData("2021-02-30", null, "2021")]
    [InlineData("2021-13", 2021, "2021")]
    [InlineData("2021-00-10", 2021, "2021")]
    [InlineData("2020-02-29", 2020, "2020-02-29")]
    [InlineData("2021-02-29", null, "2021")]
    [InlineData("May 2021", 2021, "2021")]
    [InlineData("2021-05-14", 2019, "2019")]
    [InlineData(null, 2021, "2021")]
    [InlineData(null, null, null)]
    [InlineData("", 0, null)]
    [InlineData("hello", null, null)]
    public void ParseDate(string? text, int? atlYear, string? expected)
    {
        Assert.Equal(expected, ReleaseTags.ParseDate(text, atlYear));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(9999, 9999)]
    [InlineData(10000, null)]
    [InlineData(6357024, null)]
    [InlineData(2145709200, null)]
    [InlineData(null, null)]
    public void TrackNumber_AboveFourDigits_IsNone(int? number, int? expected)
    {
        Assert.Equal(expected, ReleaseTags.TrackNumber(number));
    }

    [Theory]
    [InlineData("12345678", "12345678")]
    [InlineData("12345678901234", "12345678901234")]
    [InlineData("1234567", null)]
    [InlineData("123456789012345", null)]
    [InlineData("0 12345-67890 5", "012345678905")]
    [InlineData("A12345678", null)]
    public void Upc_EightToFourteenDigits(string value, string? expected)
    {
        Assert.Equal(expected, ReleaseTags.ParseUpc(value));
    }
}
