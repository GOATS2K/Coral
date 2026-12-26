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
            Assert.StartsWith("Cover art is off.", reason);
    }

    [Fact]
    public void UnavailableReason_NamesFontconfig()
    {
        Assert.Equal("Cover art is off. Install libfontconfig1 with your package manager.",
            ArtworkImage.UnavailableReason(
                "Unable to load shared library 'libSkiaSharp' or one of its dependencies. libfontconfig.so.1: cannot open shared object file"));
    }

    // ---- Pictures read only in part (a drive that gives files in portions)

    /// <summary>A cover with something in every part: a gradient with shapes, optionally inside a black border.</summary>
    private static byte[] Cover(int border = 0, bool blackBelowMiddle = false)
    {
        using var bitmap = new SKBitmap(600, 600);
        using (var canvas = new SKCanvas(bitmap))
        {
            using var gradient = new SKPaint
            {
                Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(600, 600),
                    [SKColors.OrangeRed, SKColors.Gold, SKColors.SkyBlue], SKShaderTileMode.Clamp),
            };
            canvas.DrawRect(0, 0, 600, 600, gradient);
            for (var i = 0; i < 6; i++)
                canvas.DrawCircle(60 + i * 95, 80 + i * 90, 40, new SKPaint { Color = SKColors.White });
            if (blackBelowMiddle)
                canvas.DrawRect(0, 300, 600, 300, new SKPaint { Color = SKColors.Black });
            if (border > 0)
            {
                var black = new SKPaint { Color = SKColors.Black };
                canvas.DrawRect(0, 0, 600, border, black);
                canvas.DrawRect(0, 600 - border, 600, border, black);
                canvas.DrawRect(0, 0, border, 600, black);
                canvas.DrawRect(600 - border, 0, border, 600, black);
            }
        }
        using var data = bitmap.Encode(SKEncodedImageFormat.Jpeg, 95);
        return data.ToArray();
    }

    /// <summary>
    /// What Coral saved before from a picture ATL read only in part: Skia's decode of the first bytes (black where the
    /// rest should be), written as a JPEG at quality 75.
    /// </summary>
    private static string SavedAsBefore(byte[] picture, double part)
    {
        var start = picture[..(int)(picture.Length * part)];
        using var data = SKData.CreateCopy(start);
        using var codec = SKCodec.Create(data);
        using var bitmap = SKBitmap.Decode(codec);
        return SavedJpeg(bitmap);
    }

    private static string SavedJpeg(SKBitmap bitmap)
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.jpg");
        using var encoded = bitmap.Encode(SKEncodedImageFormat.Jpeg, 75);
        File.WriteAllBytes(path, encoded.ToArray());
        return path;
    }

    private static string SavedWhole(byte[] picture)
    {
        using var bitmap = SKBitmap.Decode(picture);
        return SavedJpeg(bitmap);
    }

    [SkippableFact]
    public void SaveAsJpeg_PartOfThePicture_IsRefused()
    {
        SkipUnlessSkiaLoads();
        var picture = Cover();
        var target = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.jpg");

        var ex = Assert.Throws<InvalidDataException>(() => ArtworkImage.SaveAsJpeg(picture[..(picture.Length / 2)], target));

        Assert.Equal("Part of the embedded picture is missing", ex.Message);
        Assert.False(File.Exists(target));
        ArtworkImage.SaveAsJpeg(picture, target);
        Assert.True(File.Exists(target));
    }

    // 96x96, 3 channels, 10 passes: the 4th starts at byte 473, the last at 922
    private static readonly byte[] Progressive = Convert.FromBase64String(
        "/9j/2wBDAA0JCgsKCA0LCgsODg0PEyAVExISEyccHhcgLikxMC4pLSwzOko+MzZGNywtQFdBRkxOUlNSMj5aYVpQYEpRUk//2wBDAQ4ODhMREyYVFSZPNS01" +
        "T09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT0//wgARCABgAGADASIAAhEBAxEB/8QAGAABAQEBAQAAAAAAAAAAAAAA" +
        "AgEDBAX/xAAYAQEBAQEBAAAAAAAAAAAAAAADAgEFBP/aAAwDAQACEAMQAAAB83VD1TNaZWa04k1plZrTiHamV4taV4k1plTtTiHamVO1OKdqZTh2pXiHamVO" +
        "1OKdqZQ6oYs1QlOLVBeLNUJSaoYs1QlJqhizVCV4tUF4k1QlJqhizWmVmtMpNacXi1pXiTWmVmtOJNaZU7Uyh2pxf//EABQQAQAAAAAAAAAAAAAAAAAAAHD/" +
        "2gAIAQEAAQUCEP/EABYRAQEBAAAAAAAAAAAAAAAAAAEAEf/aAAgBAwEBPwEdh2HYdh2HYdh2HYdh2HYdh2HYdh2HYdh2HYdh2HYdh2HYdh2HYdh2HYdh2Hb/" +
        "xAAWEQADAAAAAAAAAAAAAAAAAAAAERP/2gAIAQIBAT8BchyHIchyHIchyHIchyHIchyHIchyHIchyHIchyHIchyHIchyHIchyHIchyHI/8QAFBABAAAAAAAA" +
        "AAAAAAAAAAAAcP/aAAgBAQAGPwIQ/8QAFRABAQAAAAAAAAAAAAAAAAAAABH/2gAIAQEAAT8hiIiIiIiIiIiIiIiIiIiIiIiIiIiIiIiIiIiIiIiIiIiIiIiI" +
        "iIiIiIiIiIiIiIiIiIiIiIiIiIiIiIiIiIiIiIiIiIiIiIiI/9oADAMBAAIAAwAAABBV50omskqmuimmuCPTXTfRdRRRdRx8hwokiuj/xAAUEQEAAAAAAAAA" +
        "AAAAAAAAAABQ/9oACAEDAQE/EBJJJJJJJJJJJJJJJJJJP//EABkRAAEFAAAAAAAAAAAAAAAAAAABETFxgf/aAAgBAgEBPxBbXyBbXyBbXyBbXyBbXyBbXyBb" +
        "XyBbXyBbXyBbXyBbXyBbXyBbXyBbXyBbXyBbXyBbXyBbXyBbXyBbXyBbXyBbXyBbXyBbXyBbXyBbXyBbXyBbXyBbXyBbXyBbXyBbXyBbXyBbXyBbXyBbXyD/" +
        "xAAVEAEBAAAAAAAAAAAAAAAAAAAAAf/aAAgBAQABPxCEIQhCEIQhCEIQhCEIQhCEIQhCEIQhCEIQhCEIQhCEIQhCEIQhCEIQhCEIQhCEIQhCEIQhCEIQhCEI" +
        "QhCEIQhCEIQhCEIQhCEIQhCEIQhCEIQhCEIQhCEIQhD/2Q==");

    [SkippableTheory]
    [InlineData(1000, true)]
    [InlineData(600, true)]
    [InlineData(460, false)]
    [InlineData(300, false)]
    public void ProgressiveJpegCutShort_IsReadOnceTheWholePictureCameThrough(int length, bool read)
    {
        SkipUnlessSkiaLoads();
        var cut = Progressive[..length];

        Assert.Equal(read, ArtworkImage.DecodesCompletely(cut));
        Assert.Equal(read, ArtworkImage.WithEnd(cut).Length == length + 2);
        Assert.Same(Progressive, ArtworkImage.WithEnd(Progressive));
    }

    [SkippableFact]
    public void ProminentColors_ImageFileCutShort_IsRefused()
    {
        SkipUnlessSkiaLoads();
        var picture = Cover();
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.jpg");
        File.WriteAllBytes(path, picture[..(picture.Length / 2)]);

        Assert.Throws<InvalidDataException>(() => ArtworkImage.ProminentColors(path));
    }

    [SkippableTheory]
    [InlineData(0.5)]
    [InlineData(0.15)]
    [InlineData(0.85)]
    public void LooksCut_SavedFromPartOfThePicture_True(double part)
    {
        SkipUnlessSkiaLoads();
        var picture = Cover();
        Assert.True(ArtworkImage.LooksCut(SavedAsBefore(picture, part), picture));
    }

    [SkippableFact]
    public void LooksCut_AllBlack_True()
    {
        SkipUnlessSkiaLoads();
        using var black = new SKBitmap(600, 600);
        black.Erase(SKColors.Black);
        Assert.True(ArtworkImage.LooksCut(SavedJpeg(black), Cover()));
    }

    [SkippableFact]
    public void LooksCut_WholePictureSavedAgain_False()
    {
        SkipUnlessSkiaLoads();
        var picture = Cover();
        Assert.False(ArtworkImage.LooksCut(SavedWhole(picture), picture));
    }

    [SkippableFact]
    public void LooksCut_AnotherPicture_False()
    {
        SkipUnlessSkiaLoads();
        // Another cover of the same size, black below its top (a folder image, say): its top isn't this picture's
        using var other = new SKBitmap(600, 600);
        other.Erase(SKColors.Black);
        using (var canvas = new SKCanvas(other))
            canvas.DrawRect(0, 0, 600, 200, new SKPaint { Color = SKColors.Teal });
        Assert.False(ArtworkImage.LooksCut(SavedJpeg(other), Cover()));
    }

    [SkippableFact]
    public void LooksCut_OtherSize_False()
    {
        SkipUnlessSkiaLoads();
        using var small = new SKBitmap(300, 300);
        small.Erase(SKColors.Black);
        Assert.False(ArtworkImage.LooksCut(SavedJpeg(small), Cover()));
    }

    [SkippableFact]
    public void LooksCut_BlackBorder_CutIsFound_WholeIsKept()
    {
        SkipUnlessSkiaLoads();
        var picture = Cover(border: 40);
        Assert.True(ArtworkImage.LooksCut(SavedAsBefore(picture, 0.5), picture));
        Assert.False(ArtworkImage.LooksCut(SavedWhole(picture), picture));
    }

    [SkippableFact]
    public void LooksCut_CoverReallyBlackBelow_Kept()
    {
        SkipUnlessSkiaLoads();
        var picture = Cover(blackBelowMiddle: true);
        Assert.False(ArtworkImage.LooksCut(SavedWhole(picture), picture));
    }

    [SkippableTheory]
    [InlineData(SKEncodedImageFormat.Jpeg)]
    [InlineData(SKEncodedImageFormat.Png)]
    public void AllBlack_OnlyWhenNoPixelShows(SKEncodedImageFormat format)
    {
        SkipUnlessSkiaLoads();
        Assert.True(ArtworkImage.AllBlack(WriteImage(200, 200, c => c.Clear(SKColors.Black), format)));
        // Dark artwork: a small dark grey mark on black
        Assert.False(ArtworkImage.AllBlack(WriteImage(200, 200, c =>
        {
            c.Clear(SKColors.Black);
            c.DrawRect(150, 150, 8, 8, new SKPaint { Color = new SKColor(40, 40, 40) });
        }, format)));
    }

    [SkippableFact]
    public void AllBlack_NotAnImage_False()
    {
        SkipUnlessSkiaLoads();
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.jpg");
        File.WriteAllText(path, "not an image");
        Assert.False(ArtworkImage.AllBlack(path));
    }

    [SkippableFact]
    public void BlackAtBottom_CutOrBorder_True_WholeVisible_False()
    {
        SkipUnlessSkiaLoads();
        var picture = Cover();
        Assert.True(ArtworkImage.BlackAtBottom(SavedAsBefore(picture, 0.5)));
        Assert.False(ArtworkImage.BlackAtBottom(SavedWhole(picture)));
        // A black border makes the check read the music file; LooksCut then keeps the cover
        Assert.True(ArtworkImage.BlackAtBottom(SavedWhole(Cover(border: 40))));
    }
}
