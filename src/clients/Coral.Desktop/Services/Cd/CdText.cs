using System.Globalization;
using System.Text;

namespace Coral.Desktop.Services.Cd;

/// <param name="Title">The disc's or a track's.</param>
internal record CdName(string Title, string Artist);

/// <summary>
/// CD-Text: the titles and artists a CD player shows. They are packs of 18 bytes that repeat in the disc's lead-in, in
/// the six subcode bits (R to W) next to the table of contents.
/// </summary>
internal static class CdText
{
    private const byte Titles = 0x80, Performers = 0x81, SizeInfo = 0x8F;
    private const int Letters = 12;
    /// <summary>A pack's number is one byte.</summary>
    private const int MaxPacks = 256;

    /// <param name="names">The disc, then each track.</param>
    public static byte[] Packs(IReadOnlyList<CdName> names)
    {
        // A very long list of long names: all of them get shorter until they fit
        for (var longest = 160; ; longest -= 8)
            if (Make(names.Select(n => new CdName(Short(n.Title, longest), Short(n.Artist, longest))).ToList()) is { Count: <= MaxPacks } packs)
                return packs.SelectMany(p => p).ToArray();
    }

    private static string Short(string text, int longest) => text.Length <= longest ? text : text[..longest];

    private static List<byte[]> Make(IReadOnlyList<CdName> names)
    {
        var packs = new List<byte[]>();
        Add(Titles, names.Select(n => n.Title));
        Add(Performers, names.Select(n => n.Artist));

        // Three last packs say what is there: Latin-1, the first and last track, how many packs of each kind, English
        var info = new byte[Letters * 3];
        (info[1], info[2]) = (1, (byte)(names.Count - 1));
        foreach (var kind in packs.CountBy(p => p[0])) info[4 + kind.Key - Titles] = (byte)kind.Value;
        info[4 + SizeInfo - Titles] = 3;
        info[20] = (byte)(packs.Count + 2);
        info[28] = 9;
        for (var i = 0; i < 3; i++) packs.Add(Pack(SizeInfo, i, packs.Count, 0, info.AsSpan(i * Letters, Letters)));
        return packs;

        void Add(byte kind, IEnumerable<string> texts)
        {
            var letters = texts.SelectMany((text, track) => Encoding.Latin1.GetBytes(Readable(text) + "\0").Select((letter, place) => (letter, track, place))).ToList();
            foreach (var part in letters.Chunk(Letters))
                packs.Add(Pack(kind, part[0].track, packs.Count, Math.Min(part[0].place, 15), part.Select(p => p.letter).ToArray()));
        }
    }

    private static byte[] Pack(byte kind, int track, int number, int place, ReadOnlySpan<byte> letters)
    {
        var pack = new byte[18];
        (pack[0], pack[1], pack[2], pack[3]) = (kind, (byte)track, (byte)number, (byte)place);
        letters.CopyTo(pack.AsSpan(4));
        var check = Check(pack.AsSpan(0, 16));
        (pack[16], pack[17]) = ((byte)(check >> 8), (byte)check);
        return pack;
    }

    /// <summary>CRC-16 with the bits turned over, as the CD's subcode has it.</summary>
    private static ushort Check(ReadOnlySpan<byte> bytes)
    {
        var crc = 0;
        foreach (var b in bytes)
        {
            crc ^= b << 8;
            for (var i = 0; i < 8; i++) crc = (crc & 0x8000) != 0 ? crc << 1 ^ 0x1021 : crc << 1;
        }
        return (ushort)~crc;
    }

    /// <summary>CD players know Latin-1. Other letters lose their accent, or become a question mark.</summary>
    internal static string Readable(string text)
    {
        var plain = text.Replace('’', '\'').Replace('‘', '\'').Replace('“', '"').Replace('”', '"').Replace('–', '-').Replace('—', '-').Replace("…", "...");
        return string.Concat(plain.Normalize(NormalizationForm.FormC).Select(c => c < 256 ? c.ToString()
            : string.Concat(c.ToString().Normalize(NormalizationForm.FormD).Where(x => CharUnicodeInfo.GetUnicodeCategory(x) != UnicodeCategory.NonSpacingMark).Select(x => x < 256 ? x : '?'))));
    }

    /// <summary>The packs as the lead-in holds them: six bits in each byte, 96 bytes for a sector. The sectors repeat.</summary>
    public static byte[] Symbols(byte[] packs)
    {
        // Four times over fills whole sectors
        var all = Enumerable.Repeat(packs, 4).SelectMany(p => p).ToArray();
        var symbols = new byte[all.Length / 3 * 4];
        for (var (i, o) = (0, 0); i < all.Length; i += 3)
        {
            var bits = all[i] << 16 | all[i + 1] << 8 | all[i + 2];
            for (var shift = 18; shift >= 0; shift -= 6) symbols[o++] = (byte)(bits >> shift & 63);
        }
        return symbols;
    }
}
