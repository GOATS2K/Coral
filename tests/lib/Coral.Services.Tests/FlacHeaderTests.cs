using Xunit;

namespace Coral.Services.Tests;

/// <summary>The audio MD5 in a FLAC file's header, for Track details.</summary>
public sealed class FlacHeaderTests : IDisposable
{
    private const string Md5 = "6EB5A6A61A7B57189FDC0D287554E09F";
    private readonly string _path = Path.GetTempFileName();

    public void Dispose() => File.Delete(_path);

    private string? Read(params byte[][] parts)
    {
        File.WriteAllBytes(_path, parts.SelectMany(p => p).ToArray());
        return FlacHeader.ReadAudioMd5(_path);
    }

    /// <summary>"fLaC", a STREAMINFO block (the file's last block when <paramref name="last"/>), then audio.</summary>
    private static byte[] Flac(string md5 = Md5, bool last = false) =>
        [.. "fLaC"u8, (byte)(last ? 0x80 : 0), 0, 0, 34, .. new byte[] { 16, 0, 16, 0, 0, 0, 14, 0, 0x33, 0x4B, 0x0A, 0xC4, 0x42, 0xF0, 0, 0x5A, 0x3C, 0x10 },
            .. Convert.FromHexString(md5), .. new byte[100]];

    /// <summary>An ID3v2 tag with this many bytes after its header.</summary>
    private static byte[] Id3(int size) =>
        [.. "ID3"u8, 4, 0, 0, (byte)(size >> 21 & 0x7F), (byte)(size >> 14 & 0x7F), (byte)(size >> 7 & 0x7F), (byte)(size & 0x7F), .. new byte[size]];

    [Fact]
    public void ReadsTheMd5() => Assert.Equal(Md5, Read(Flac()));

    [Fact]
    public void ReadsTheMd5_WhenStreamInfoIsTheOnlyBlock() => Assert.Equal(Md5, Read(Flac(last: true)));

    [Theory]
    [InlineData(5)]
    [InlineData(300)]
    [InlineData(70_000)]
    public void ReadsTheMd5_AfterAnId3Tag(int size) => Assert.Equal(Md5, Read(Id3(size), Flac()));

    [Fact]
    public void AllZero_IsNull() => Assert.Null(Read(Flac(new string('0', 32))));

    [Fact]
    public void CutShort_IsNull()
    {
        Assert.Null(Read(Flac()[..41]));
        Assert.Null(Read(Id3(300), Flac()[..41]));
        Assert.Null(Read(Id3(300)[..60]));
        Assert.Null(Read([]));
    }

    [Fact]
    public void Missing_IsNull()
    {
        Assert.Null(FlacHeader.ReadAudioMd5(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString(), "gone.flac")));
        Assert.Null(FlacHeader.ReadAudioMd5(Path.GetTempPath()));
    }

    [Fact]
    public void Mp3AndAac_AreNull()
    {
        Assert.Null(Read([0xFF, 0xFB, 0x90, 0x64, .. new byte[100]]));
        Assert.Null(Read(Id3(300), [0xFF, 0xFB, 0x90, 0x64, .. new byte[100]]));
        Assert.Null(Read([0, 0, 0, 32, .. "ftypM4A "u8, .. new byte[100]]));
    }

    [Fact]
    public void ReadsTheMd5_WhileAnotherProgramWritesTheFile()
    {
        File.WriteAllBytes(_path, Flac());
        using var writer = new FileStream(_path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
        Assert.Equal(Md5, FlacHeader.ReadAudioMd5(_path));
    }
}
