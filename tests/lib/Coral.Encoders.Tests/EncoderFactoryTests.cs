using Coral.Dto.EncodingModels;
using Coral.Encoders.AAC;
using NSubstitute;
using NSubstitute.Extensions;
using Xunit;

namespace Coral.Encoders.Tests;

public class EncoderFactoryTests
{
    private readonly IEncoderFactory _encoderFactory;

    public EncoderFactoryTests()
    {
        var factory = Substitute.ForPartsOf<EncoderFactory>();
        factory.Configure().IsAvailable(Arg.Any<IEncoder>()).Returns(true);   // every encoder installed
        _encoderFactory = factory;
    }

    [Fact]
    public void GetEncoder_AACOnWindowsWithoutQaac_FallsBackToFfmpeg()
    {
        var factory = Substitute.ForPartsOf<EncoderFactory>();
        factory.Configure().GetPlatform().Returns(Platform.Windows);
        factory.Configure().IsAvailable(Arg.Any<IEncoder>()).Returns(call => call.Arg<IEncoder>() is not Qaac);

        var encoder = factory.GetEncoder(OutputFormat.AAC);

        Assert.IsType<FfmpegAac>(encoder);
    }

    [Fact]
    public void GetEncoder_NothingInstalled_ReturnsThePreferredOne_ForTheCallerToReport()
    {
        var factory = Substitute.ForPartsOf<EncoderFactory>();
        factory.Configure().GetPlatform().Returns(Platform.Windows);
        factory.Configure().IsAvailable(Arg.Any<IEncoder>()).Returns(false);

        Assert.IsType<Qaac>(factory.GetEncoder(OutputFormat.AAC));
    }

    [Fact]
    public void GetPrograms_NamesEveryProgramForTheFormat_PreferredFirst()
    {
        var factory = Substitute.ForPartsOf<EncoderFactory>();
        factory.Configure().GetPlatform().Returns(Platform.Windows);

        Assert.Equal(["qaac", "ffmpeg"], factory.GetPrograms(OutputFormat.AAC));
        Assert.Equal(["ffmpeg"], factory.GetPrograms(OutputFormat.Remux));
        Assert.Equal("This server can’t prepare this track. Install ffmpeg on the server.",
            new EncoderUnavailableException(OutputFormat.Remux, ["ffmpeg"]).Message);
    }

    [Fact]
    public void CheckEncoderExists_MissingProgram_IsFalse_WithoutThrowing()
    {
        Assert.False(CommonEncoderMethods.CheckEncoderExists("coral-no-such-encoder-" + Guid.NewGuid().ToString("N")));
        Assert.True(CommonEncoderMethods.CheckEncoderExists(OperatingSystem.IsWindows() ? "cmd" : "sh"));
    }

    [Fact]
    public void GetEncoder_AACOnMacOS_ReturnsFFMPEG()
    {
        // arrange
        _encoderFactory.Configure().GetPlatform().Returns(Platform.MacOS);

        // act
        var encoder = _encoderFactory.GetEncoder(OutputFormat.AAC);

        // assert
        Assert.NotNull(encoder);
        var encoderType = encoder.GetType();
        Assert.Equal(nameof(FfmpegForMacOS), encoderType.Name);
    }

    [Fact]
    public void GetEncoder_AACOnWindows_ReturnsQaac()
    {
        // arrange
        _encoderFactory.Configure().GetPlatform().Returns(Platform.Windows);

        // act
        var encoder = _encoderFactory.GetEncoder(OutputFormat.AAC);

        // assert
        Assert.NotNull(encoder);
        var encoderType = encoder.GetType()!;
        Assert.Equal(nameof(Qaac), encoderType.Name);
    }

    [Theory]
    [InlineData(Platform.MacOS, OutputFormat.AAC, "FfmpegForMacOS")]
    [InlineData(Platform.Linux, OutputFormat.AAC, "FfmpegAac")]
    [InlineData(Platform.Windows, OutputFormat.AAC, "Qaac")]
    [InlineData(Platform.MacOS, OutputFormat.ALAC, "AlacFFmpeg")]
    [InlineData(Platform.Linux, OutputFormat.ALAC, "AlacFFmpeg")]
    [InlineData(Platform.Windows, OutputFormat.ALAC, "AlacFFmpeg")]
    [InlineData(Platform.MacOS, OutputFormat.FLAC, "FlacFFmpeg")]
    [InlineData(Platform.Linux, OutputFormat.FLAC, "FlacFFmpeg")]
    [InlineData(Platform.Windows, OutputFormat.FLAC, "FlacFFmpeg")]
    [InlineData(Platform.MacOS, OutputFormat.Remux, "RemuxFFmpeg")]
    [InlineData(Platform.Linux, OutputFormat.Remux, "RemuxFFmpeg")]
    [InlineData(Platform.Windows, OutputFormat.Remux, "RemuxFFmpeg")]
    public void GetEncoder_FormatOnPlatform_ReturnsExpectedEncoder(Platform platform, OutputFormat format, string expected)
    {
        _encoderFactory.Configure().GetPlatform().Returns(platform);

        var encoder = _encoderFactory.GetEncoder(format);

        Assert.NotNull(encoder);
        Assert.Equal(expected, encoder.GetType().Name);
    }
}
