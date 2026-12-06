using Coral.Services;
using SkiaSharp;
using Xunit;

namespace Coral.Services.Tests;

public class ArtworkImageTests
{
    private static void SkipUnlessSkiaLoads() =>
        Skip.If(ArtworkImage.Unavailable != null, $"SkiaSharp can't load here: {ArtworkImage.Unavailable}");

    private static string WriteImage(int width, int height, Action<SKCanvas> draw, SKEncodedImageFormat format)
    {
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap))
            draw(canvas);
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.{format.ToString().ToLowerInvariant()}");
        using var data = bitmap.Encode(format, 100);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    [SkippableFact]
    public void ProminentColors_ThreeBands_BrightestFirst_AsUppercaseHex()
    {
        SkipUnlessSkiaLoads();
        var path = WriteImage(300, 300, c =>
        {
            c.DrawRect(0, 0, 300, 100, new SKPaint { Color = new SKColor(0x10, 0x20, 0x30) });
            c.DrawRect(0, 100, 300, 100, new SKPaint { Color = new SKColor(0xFF, 0xEE, 0x00) });
            c.DrawRect(0, 200, 300, 100, new SKPaint { Color = new SKColor(0xC0, 0x10, 0x10) });
        }, SKEncodedImageFormat.Png);

        var colors = ArtworkImage.ProminentColors(path);

        Assert.Equal(["#FFEE00", "#C01010", "#102030"], colors);
    }

    [SkippableFact]
    public void ProminentColors_OneColour_GivesOne()
    {
        SkipUnlessSkiaLoads();
        var path = WriteImage(64, 32, c => c.Clear(SKColors.Teal), SKEncodedImageFormat.Png);

        Assert.Equal(["#008080"], ArtworkImage.ProminentColors(path));
    }

    [SkippableFact]
    public void SaveResizedJpeg_WritesExactSize_AndDimensionsReadTheOriginal()
    {
        SkipUnlessSkiaLoads();
        var path = WriteImage(640, 480, c => c.Clear(SKColors.Red), SKEncodedImageFormat.Jpeg);
        var target = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.jpg");

        ArtworkImage.SaveResizedJpeg(path, target, 100, 100);

        Assert.Equal((640, 480), ArtworkImage.Dimensions(path));
        Assert.Equal((100, 100), ArtworkImage.Dimensions(target));
        using var resized = SKBitmap.Decode(target);
        var centre = resized.GetPixel(50, 50);
        Assert.True(centre.Red > 240 && centre.Green < 20 && centre.Blue < 20, centre.ToString());
    }

    [SkippableFact]
    public void SaveAsJpeg_ConvertsAnEmbeddedPng()
    {
        SkipUnlessSkiaLoads();
        var png = File.ReadAllBytes(WriteImage(20, 20, c => c.Clear(SKColors.Blue), SKEncodedImageFormat.Png));
        var target = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.jpg");

        ArtworkImage.SaveAsJpeg(png, target);

        using var codec = SKCodec.Create(target);
        Assert.Equal(SKEncodedImageFormat.Jpeg, codec.EncodedFormat);
    }

    [SkippableFact]
    public void TransparentPng_IsLaidOnWhite_NotBlack()
    {
        SkipUnlessSkiaLoads();
        // Overseer QA: red at 30% alpha gave a near-black thumbnail
        var path = WriteImage(40, 40, c => c.Clear(new SKColor(255, 0, 0, 77)), SKEncodedImageFormat.Png);
        var target = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.jpg");

        ArtworkImage.SaveResizedJpeg(path, target, 20, 20);

        using var thumbnail = SKBitmap.Decode(target);
        var centre = thumbnail.GetPixel(10, 10);
        Assert.True(centre.Red > 240 && centre.Green is > 160 and < 200, centre.ToString());   // light red, 30% red on white
        Assert.Single(ArtworkImage.ProminentColors(path), c => c is "#FFB2B2" or "#FFB3B3");
    }

    [SkippableFact]
    public void NotAnImage_Throws()
    {
        SkipUnlessSkiaLoads();
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.jpg");
        File.WriteAllText(path, "not an image");

        Assert.Throws<InvalidDataException>(() => ArtworkImage.Dimensions(path));
        Assert.Throws<InvalidDataException>(() => ArtworkImage.ProminentColors(path));
    }

    [SkippableFact]
    public void JunkPictureBytes_ThrowInvalidData_NotArgumentNull()
    {
        SkipUnlessSkiaLoads();
        var junk = new byte[3000];
        new Random(7).NextBytes(junk);

        Assert.Throws<InvalidDataException>(() =>
            ArtworkImage.SaveAsJpeg(junk, Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.jpg")));
    }

    [Fact]
    public void NativeLibrary_LoadsOrGivesTheFriendlyReason()
    {
        // Allocates nothing: safe where the library is missing
        if (ArtworkImage.Unavailable is { } reason)
            Assert.StartsWith("Cover art is off:", reason);
    }

    [Fact]
    public void UnavailableReason_NamesFontconfig()
    {
        Assert.Equal("Cover art is off: libfontconfig1 is missing (install it with your package manager)",
            ArtworkImage.UnavailableReason(
                "Unable to load shared library 'libSkiaSharp' or one of its dependencies. libfontconfig.so.1: cannot open shared object file"));
    }
}
