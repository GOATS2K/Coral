using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.Versioning;

namespace Coral.Desktop.Services.Cd;

/// <summary>
/// The whole disc as one file: lead-in, tracks with no gap between them, lead-out. Windows makes it, and Coral adds
/// the titles, which Windows can't.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class CdImage
{
    /// <summary>A sector's audio and its 96 bytes of subcode.</summary>
    private const int RawSector = CdAudio.Sector + 96;
    /// <summary>The lead-in is before the music, 5 minutes long.</summary>
    private const int LeadIn = 22_500;
    /// <summary>What the image has before the music (the lead-in and two seconds of silence), and after it (the lead-out).</summary>
    public const int SecondsBefore = LeadIn / CdAudio.SectorsPerSecond + 2, SecondsAfter = 90;

    /// <param name="tracks">The files with each track's sectors.</param>
    /// <param name="names">The disc, then each track. None: a CD without titles.</param>
    public static void Write(IReadOnlyList<string> tracks, IReadOnlyList<CdName> names, string path, CancellationToken stop)
    {
        var creator = Imapi.Create<Imapi.IRawCDImageCreator>("IMAPI2.MsftRawCDImageCreator");
        creator.ResultingImageType = Imapi.RawSubcode;
        creator.DisableGaplessAudio = false;
        var files = new List<FileStream>();
        var written = IntPtr.Zero;
        try
        {
            foreach (var track in tracks)
            {
                files.Add(File.OpenRead(track));
                creator.AddTrack(Imapi.AudioSector, new Imapi.FileAsStream(files[^1]));
            }
            var symbols = names.Count == 0 ? null : CdText.Symbols(CdText.Packs(names));
            var image = creator.CreateResultImage();
            written = Marshal.AllocHGlobal(sizeof(int));
            using var to = File.Create(path);
            var part = new byte[RawSector * 256];
            var next = 0;
            for (var sector = 0; ; sector += 256)
            {
                stop.ThrowIfCancellationRequested();
                image.Read(part, part.Length, written);
                var got = Marshal.ReadInt32(written);
                if (got == 0) break;
                if (got % RawSector != 0) throw new IOException($"Windows gave {got} bytes of the disc image.");
                for (var i = 0; symbols is not null && i < got / RawSector && sector + i < LeadIn; i++) AddText(part.AsSpan(i * RawSector + CdAudio.Sector, 96), symbols, ref next);
                to.Write(part, 0, got);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(written);
            Marshal.FinalReleaseComObject(creator);
            files.ForEach(f => f.Dispose());
        }
    }

    /// <summary>The text goes beside the table of contents: into the sectors whose Q channel (bit 6) has mode 1 and track 0.</summary>
    private static void AddText(Span<byte> subcode, byte[] symbols, ref int next)
    {
        if ((Q(subcode, 0) & 15) != 1 || Q(subcode, 1) != 0) return;
        for (var i = 0; i < 96; i++) subcode[i] = (byte)(subcode[i] & 0xC0 | symbols[next + i]);
        next = (next + 96) % symbols.Length;
    }

    private static int Q(ReadOnlySpan<byte> subcode, int index)
    {
        var value = 0;
        for (var i = 0; i < 8; i++) value = value << 1 | subcode[index * 8 + i] >> 6 & 1;
        return value;
    }
}
