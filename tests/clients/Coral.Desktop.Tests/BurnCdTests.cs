using System.Text;
using Coral.Desktop.Services.Cd;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Tests;

public class BurnCdTests
{
    private sealed class OneBlankDisc(int minutes) : ICdBurner
    {
        public IReadOnlyList<CdDrive> Look() => [new CdDrive("a", "Burner (E:)", CdDisc.Blank, [750], minutes * 60 * CdAudio.SectorsPerSecond)];
        public void Burn(CdDrive drive, string image, int sectors, int speed, Action<double> progress) => throw new NotSupportedException();
        public void Check(CdDrive drive, IReadOnlyList<string> tracks, Action<double> progress) => throw new NotSupportedException();
        public void Eject(CdDrive drive) => throw new NotSupportedException();
    }

    [Fact]
    public void APlaylistThatIsTooLongGetsWhatFits()
    {
        var burner = new OneBlankDisc(80);
        var tracks = Enumerable.Range(1, 10).Select(i => Make.Track($"Track {i}", seconds: 10 * 60)).ToList();
        var cd = new BurnCd(Make.Api(), burner, "Long", null, tracks, _ => null) { Drives = burner.Look() };

        Assert.Equal(7, cd.Rows.Count(r => r.Goes)); // an 80 minute CD holds 79:57
        Assert.True(cd.BurnCommand.CanExecute(null));

        foreach (var row in cd.Rows) row.Goes = true;
        Assert.Equal("20:00 too long", cd.Room);
        Assert.False(cd.BurnCommand.CanExecute(null));
    }

    [Theory]
    [InlineData(0)] // 16-bit music in a 24-bit file
    [InlineData(77)]
    public void TheMusicKeepsItsLevels(int lowest)
    {
        var samples = Enumerable.Range(0, 88_200).Select(i => (short)(20_000 * Math.Sin(i / 50.0))).ToArray();
        var wav = Wav(samples, lowest);
        var cd = new MemoryStream();

        var sectors = CdAudio.Write(wav, cd, 0);

        Assert.Equal(sectors * CdAudio.Sector, cd.Length);
        var got = cd.ToArray();
        var furthest = samples.Select((s, i) => Math.Abs(BitConverter.ToInt16(got, i * 2) - s)).Max();
        Assert.InRange(furthest, 0, lowest == 0 ? 0 : 2); // with dither at most a step or two away
    }

    [Fact]
    public void TheTitlesAreOnTheCd()
    {
        CdName[] names = [new("CD 001", "Various Artists"), new("Weekend Love (dBridge Edit)", "Dwele"), new("Blåbærsyltetøy…", "Sigur Rós")];

        var packs = CdText.Packs(names).Chunk(18).ToList();

        Assert.Equal(["CD 001", "Weekend Love (dBridge Edit)", "Blåbærsyltetøy..."], Texts(0x80));
        Assert.Equal(["Various Artists", "Dwele", "Sigur Rós"], Texts(0x81));

        string[] Texts(byte kind) => Encoding.Latin1.GetString(packs.Where(p => p[0] == kind).SelectMany(p => p[4..16]).ToArray()).TrimEnd('\0').Split('\0');
    }

    private static MemoryStream Wav(short[] samples, int lowest)
    {
        var wav = new MemoryStream();
        using var to = new BinaryWriter(wav, Encoding.ASCII, leaveOpen: true);
        to.Write("RIFF"u8); to.Write(36 + samples.Length * 3); to.Write("WAVEfmt "u8);
        to.Write(16); to.Write((short)1); to.Write((short)2); to.Write(44100); to.Write(44100 * 6); to.Write((short)6); to.Write((short)24);
        to.Write("data"u8); to.Write(samples.Length * 3);
        foreach (var sample in samples) { to.Write((byte)lowest); to.Write(sample); }
        return wav;
    }
}
