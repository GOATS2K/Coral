using Coral.Services.Delivery;
using Xunit;

namespace Coral.Services.Tests;

public class DeliveryResolverTests
{
    private static DeliveryOptions Options(string? delivery = null, string? codecs = null, string? quality = null, bool isDownload = false)
    {
        var parsed = DeliveryResolver.Parse(delivery, codecs, quality, isDownload);
        Assert.Null(parsed.Error);
        return parsed.Options!;
    }

    private static DeliveryPlan Plan(string sourceCodec, DeliveryOptions options)
    {
        var resolution = DeliveryResolver.Resolve(sourceCodec, options);
        Assert.Null(resolution.Error);
        return resolution.Plan!;
    }

    [Fact]
    public void Parse_NoParameters_StreamsDefaultToHlsFmp4Lossless()
    {
        var options = Options();

        Assert.Equal(DeliveryMode.HlsFmp4, options.Delivery);
        Assert.Equal(QualityMode.Lossless, options.Quality);
        Assert.Null(options.Codecs);
    }

    [Fact]
    public void Parse_NoParameters_DownloadsDefaultToOriginal()
    {
        Assert.Equal(DeliveryMode.Original, Options(isDownload: true).Delivery);
    }

    [Theory]
    [InlineData("hls:mp4", null, null)]
    [InlineData(null, "flac,wma", null)]
    [InlineData(null, null, "aac:999")]
    [InlineData(null, null, "mp3:320")]
    [InlineData(null, null, "aac:")]
    public void Parse_InvalidValues_ReturnsError(string? delivery, string? codecs, string? quality)
    {
        var parsed = DeliveryResolver.Parse(delivery, codecs, quality, isDownload: false);

        Assert.Null(parsed.Options);
        Assert.NotNull(parsed.Error);
    }

    [Fact]
    public void Parse_CodecsAndQuality_AreNormalised()
    {
        var options = Options(codecs: " FLAC, aac ", quality: "AAC:256");

        Assert.Equal(new HashSet<string> { "flac", "aac" }, options.Codecs);
        Assert.Equal(QualityMode.Aac, options.Quality);
        Assert.Equal(256, options.AacBitrate);
    }

    [Theory]
    [InlineData("pcm_s16le", "pcm")]
    [InlineData("pcm_s24be", "pcm")]
    [InlineData("FLAC", "flac")]
    [InlineData("mp3", "mp3")]
    [InlineData("dsd_lsbf_planar", "dsd")]
    [InlineData("dst", "dsd")]
    [InlineData("wmav2", "wma")]
    [InlineData("wmalossless", "wmalossless")]
    public void NormalizeCodec_MapsFfprobeNames(string ffprobe, string expected)
    {
        Assert.Equal(expected, DeliveryResolver.NormalizeCodec(ffprobe));
    }

    [Fact]
    public void Resolve_FlacLossless_CopiesFlac()
    {
        var plan = Plan("flac", Options());

        Assert.Equal("flac", plan.Codec);
        Assert.False(plan.Transcoded);
    }

    [Fact]
    public void Resolve_PcmLossless_BecomesFlac()
    {
        var plan = Plan("pcm", Options());

        Assert.Equal("flac", plan.Codec);
        Assert.True(plan.Transcoded);
    }

    [Theory]
    [InlineData("wavpack")]
    [InlineData("ape")]
    [InlineData("dsd")]
    [InlineData("wmalossless")]
    public void Resolve_LosslessNoBrowserPlays_BecomesFlacOrAac_AndIsTheStoredFileAtOriginalQuality(string codec)
    {
        Assert.Equal("flac", Plan(codec, Options(codecs: "aac,flac,mp3")).Codec);
        Assert.Equal("aac", Plan(codec, Options(codecs: "aac,flac,mp3", quality: "aac:192")).Codec);

        var stored = Plan(codec, Options(delivery: "original", quality: "original"));
        Assert.Equal(codec, stored.Codec);
        Assert.False(stored.Transcoded);
    }

    [Fact]
    public void Resolve_Wma_IsNeverReencoded()
    {
        Assert.False(Plan("wma", Options(delivery: "original", quality: "original")).Transcoded);
        Assert.Contains("wma", DeliveryResolver.Resolve("wma", Options(codecs: "aac,flac,mp3")).Error);
    }

    [Fact]
    public void Resolve_PcmOriginalQualityAsFile_IsTheStoredFile()
    {
        var plan = Plan("pcm", Options(delivery: "original", quality: "original"));

        Assert.Equal("pcm", plan.Codec);
        Assert.False(plan.Transcoded);
    }

    [Fact]
    public void Resolve_PcmOriginalQualityOverHls_Fails()
    {
        var resolution = DeliveryResolver.Resolve("pcm", Options(quality: "original"));

        Assert.Null(resolution.Plan);
        Assert.Contains("pcm", resolution.Error);
    }

    [Fact]
    public void Resolve_FlacForClientWithoutFlac_FallsBackToAlac()
    {
        var plan = Plan("flac", Options(codecs: "alac,aac"));

        Assert.Equal("alac", plan.Codec);
        Assert.True(plan.Transcoded);
    }

    [Fact]
    public void Resolve_LosslessForClientWithoutLosslessCodecs_FailsAndSuggestsAac()
    {
        var resolution = DeliveryResolver.Resolve("flac", Options(codecs: "aac,mp3"));

        Assert.Null(resolution.Plan);
        Assert.Contains("AAC quality", resolution.Error);
    }

    [Fact]
    public void Resolve_LosslessAsAac_EncodesAacAtBitrate()
    {
        var plan = Plan("flac", Options(quality: "aac:256"));

        Assert.Equal("aac", plan.Codec);
        Assert.Equal(256, plan.Bitrate);
        Assert.True(plan.Transcoded);
    }

    [Theory]
    [InlineData("mp3")]
    [InlineData("aac")]
    [InlineData("opus")]
    public void Resolve_LossyAsAac_IsNeverReencoded(string sourceCodec)
    {
        var plan = Plan(sourceCodec, Options(quality: "aac:128"));

        Assert.Equal(sourceCodec, plan.Codec);
        Assert.Null(plan.Bitrate);
        Assert.False(plan.Transcoded);
    }

    [Fact]
    public void Resolve_LossyTheClientCantDecode_Fails()
    {
        var resolution = DeliveryResolver.Resolve("mp3", Options(codecs: "flac,aac"));

        Assert.Null(resolution.Plan);
        Assert.Contains("mp3", resolution.Error);
    }

    [Fact]
    public void Resolve_Mp3OverHlsTs_Copies()
    {
        var plan = Plan("mp3", Options(delivery: "hls:ts"));

        Assert.Equal(DeliveryMode.HlsTs, plan.Delivery);
        Assert.Equal("mp3", plan.Codec);
        Assert.False(plan.Transcoded);
    }

    [Fact]
    public void Resolve_FlacOverHlsTs_FailsBecauseTsCantCarryLossless()
    {
        var resolution = DeliveryResolver.Resolve("flac", Options(delivery: "hls:ts"));

        Assert.Null(resolution.Plan);
    }

    [Fact]
    public void Resolve_FlacAsAacOverHlsTs_EncodesAac()
    {
        var plan = Plan("flac", Options(delivery: "hls:ts", quality: "aac:192"));

        Assert.Equal("aac", plan.Codec);
        Assert.Equal(192, plan.Bitrate);
    }

    [Fact]
    public void Resolve_VorbisOverHlsFmp4_Fails()
    {
        Assert.Null(DeliveryResolver.Resolve("vorbis", Options()).Plan);
    }

    [Fact]
    public void Resolve_VorbisAsFile_IsTheStoredFile()
    {
        var plan = Plan("vorbis", Options(delivery: "original"));

        Assert.Equal("vorbis", plan.Codec);
        Assert.False(plan.Transcoded);
    }
}
