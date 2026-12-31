using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Coral.Desktop.Services.Cd;

/// <summary>What is in a burner now.</summary>
public enum CdDisc { None, NotBlank, Blank }

/// <param name="Id">Windows' own name for it.</param>
/// <param name="Speeds">What it can do with the disc that is in it, slowest first, in sectors a second. Empty without a blank one.</param>
/// <param name="Sectors">How long the blank disc in it is: 74 minutes, 80, or what it says. Null without one.</param>
public sealed record CdDrive(string Id, string Name, CdDisc Disc, IReadOnlyList<int> Speeds, int? Sectors = null);

/// <summary>The CD burners. Everything here takes its time: call it away from the window's thread.</summary>
internal interface ICdBurner
{
    IReadOnlyList<CdDrive> Look();
    /// <param name="sectors">How long the music is.</param>
    /// <param name="speed">One of the drive's.</param>
    /// <param name="progress">0...1.</param>
    void Burn(CdDrive drive, string image, int sectors, int speed, Action<double> progress);
    /// <summary>Throws when the CD doesn't have this music.</summary>
    void Check(CdDrive drive, IReadOnlyList<string> tracks, Action<double> progress);
    void Eject(CdDrive drive);
}

[SupportedOSPlatform("windows")]
internal sealed class WindowsCdBurner : ICdBurner
{
    private static Imapi.IDiscRecorder2 Recorder(string id)
    {
        var recorder = Imapi.Create<Imapi.IDiscRecorder2>("IMAPI2.MsftDiscRecorder2");
        recorder.InitializeDiscRecorder(id);
        return recorder;
    }

    private static string Letter(Imapi.IDiscRecorder2 recorder) => ((string)recorder.VolumePathNames[0]).TrimEnd('\\');

    public IReadOnlyList<CdDrive> Look()
    {
        var master = Imapi.Create<Imapi.IDiscMaster2>("IMAPI2.MsftDiscMaster2");
        return Enumerable.Range(0, master.Count).Select(i => Look(master[i])).ToList();
    }

    private static CdDrive Look(string id)
    {
        var recorder = Recorder(id);
        var name = $"{recorder.VendorId.Trim()} {recorder.ProductId.Trim()} ({Letter(recorder)})";
        try
        {
            if (Blank(recorder)) return new CdDrive(id, name, CdDisc.Blank, Speeds(Format(recorder)), Sectors(recorder));
        }
        catch (COMException)
        {
            // Not a failure: Windows answers so for every disc it can't burn, and for none
        }
        return new CdDrive(id, name, new DriveInfo(Letter(recorder)).IsReady ? CdDisc.NotBlank : CdDisc.None, []);
    }

    private static Imapi.IDiscFormat2RawCD Format(Imapi.IDiscRecorder2 recorder)
    {
        var disc = Imapi.Create<Imapi.IDiscFormat2RawCD>("IMAPI2.MsftDiscFormat2RawCD");
        disc.Recorder = recorder;
        return disc;
    }

    private static IReadOnlyList<int> Speeds(Imapi.IDiscFormat2RawCD disc) => disc.SupportedWriteSpeeds.Select(Convert.ToInt32).Distinct().Order().ToList();

    private static int Sectors(Imapi.IDiscRecorder2 recorder)
    {
        var disc = Imapi.Create<Imapi.IDiscFormat2Data>("IMAPI2.MsftDiscFormat2Data");
        disc.Recorder = recorder;
        return disc.TotalSectorsOnMedia;
    }

    private static bool Blank(Imapi.IDiscRecorder2 recorder)
    {
        var disc = Imapi.Create<Imapi.IDiscFormat2RawCD>("IMAPI2.MsftDiscFormat2RawCD");
        return disc.IsCurrentMediaSupported(recorder) && Format(recorder).MediaHeuristicallyBlank;
    }

    public void Burn(CdDrive drive, string image, int sectors, int speed, Action<double> progress)
    {
        var recorder = Recorder(drive.Id);
        if (!Blank(recorder)) throw new IOException("The CD isn’t blank.");
        var disc = Format(recorder);
        disc.ClientName = "Coral";
        disc.SetWriteSpeed(speed, false);
        disc.PrepareMedia();
        try
        {
            // Only after PrepareMedia does Windows take it
            disc.RequestedSectorType = Imapi.RawSubcode;
            if (disc.RequestedSectorType != Imapi.RawSubcode) throw new IOException("This burner can’t write titles.");
            if (disc.LastPossibleStartOfLeadout < sectors) throw new IOException("The music is too long for this CD.");
            using var file = File.OpenRead(image);
            disc.WriteMedia(new Imapi.FileAsStream(file, read => progress((double)read / file.Length)));
        }
        finally
        {
            disc.ReleaseMedia();
        }
    }

    public void Check(CdDrive drive, IReadOnlyList<string> tracks, Action<double> progress)
    {
        for (var tries = 0; ; tries++)
        {
            try
            {
                Compare(drive, tracks, progress);
                return;
            }
            catch (IOException e) when (e.HResult == CdReader.MediaChanged && tries < 30)
            {
                // Windows mounts the new CD some seconds after the burn, and then wants the drive opened again
                Thread.Sleep(1000);
            }
        }
    }

    /// <summary>Compares a second of sound at the start, in the middle and at the end of every track.</summary>
    private static void Compare(CdDrive drive, IReadOnlyList<string> tracks, Action<double> progress)
    {
        using var cd = Open(Letter(Recorder(drive.Id)));
        var starts = cd.Starts();
        if (starts.Count != tracks.Count + 1) throw new IOException($"The CD has {starts.Count - 1} tracks.");
        for (var i = 0; i < tracks.Count; i++)
        {
            using var track = File.OpenRead(tracks[i]);
            var sectors = (int)(track.Length / CdAudio.Sector);
            if (starts[i + 1] - starts[i] != sectors) throw new IOException($"Track {i + 1} has another length on the CD.");
            var second = Math.Min(CdAudio.SectorsPerSecond, sectors);
            foreach (var at in new[] { 0, (sectors - second) / 2, sectors - second })
            {
                var want = new byte[second * CdAudio.Sector];
                track.Position = (long)at * CdAudio.Sector;
                track.ReadExactly(want);
                // Drives read a little early or late, always the same: the sound is looked for in some more of the disc
                var from = Math.Max(0, starts[i] + at - 5);
                var to = Math.Min(starts[^1], starts[i] + at + second + 5);
                var got = cd.Read(from, to - from);
                var inner = want.AsSpan(CdAudio.Sector * 5, want.Length - CdAudio.Sector * 10);
                if (got.AsSpan().IndexOf(inner) < 0) throw new IOException($"Track {i + 1} sounds different on the CD.");
            }
            progress((i + 1.0) / tracks.Count);
        }
    }

    /// <summary>Right after a burn Windows needs some seconds to see the disc's tracks.</summary>
    private static CdReader Open(string letter)
    {
        for (var tries = 0; ; tries++)
        {
            CdReader? cd = null;
            try
            {
                cd = new CdReader(letter);
                cd.Starts();
                return cd;
            }
            catch (IOException) when (tries < 30)
            {
                cd?.Dispose();
                Thread.Sleep(1000);
            }
        }
    }

    public void Eject(CdDrive drive) => Recorder(drive.Id).EjectMedia();
}
