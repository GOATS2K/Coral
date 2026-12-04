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
        _encoderFactory = Substitute.ForPartsOf<EncoderFactory>();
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
    [InlineData(Platform.Linux, OutputFormat.AAC, "FfmpegForLinux")]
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
