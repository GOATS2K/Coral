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
                Console.Error.WriteLine("[Coral] burn a CD: Windows found the new disc, the check begins again");
                Thread.Sleep(1000);
            }
        }
    }

    /// <summary>Compares the whole CD with the music.</summary>
    private static void Compare(CdDrive drive, IReadOnlyList<string> tracks, Action<double> progress)
    {
        // Drives read a little early or late, always the same: the sound is looked for in some more of the disc
        const int around = 5;
        using var cd = Open(Letter(Recorder(drive.Id)));
        var starts = cd.Starts();
        if (starts.Count != tracks.Count + 1) throw new IOException($"The CD has {starts.Count - 1} tracks.");
        var end = starts[^1];
        // What was read last, up to this sector
        byte[] heard = [];
        var heardTo = starts[0];
        for (var i = 0; i < tracks.Count; i++)
        {
            using var track = File.OpenRead(tracks[i]);
            var sectors = (int)(track.Length / CdAudio.Sector);
            if (starts[i + 1] - starts[i] != sectors) throw new IOException($"Track {i + 1} has another length on the CD.");
            for (var done = 0; done < sectors; done += CdAudio.SectorsPerSecond)
            {
                var want = new byte[Math.Min(CdAudio.SectorsPerSecond, sectors - done) * CdAudio.Sector];
                track.ReadExactly(want);
                var at = starts[i] + done;
                var after = at + want.Length / CdAudio.Sector;
                var (from, to) = (Math.Max(starts[0], at - around), Math.Min(end, after + around));
                heard = [.. heard.AsSpan(heard.Length - (heardTo - from) * CdAudio.Sector), .. cd.Read(heardTo, to - heardTo)];
                heardTo = to;
                // A drive that reads early or late can't give the disc's first or last moment
                var sound = want.AsSpan(at < starts[0] + around ? Math.Min(want.Length, around * CdAudio.Sector) : 0);
                if (after > end - around) sound = sound[..Math.Max(0, sound.Length - around * CdAudio.Sector)];
                if (heard.AsSpan().IndexOf(sound) < 0) throw new IOException($"Track {i + 1} is different on the CD.");
                progress((double)(after - starts[0]) / (end - starts[0]));
            }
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
                // Not a failure: Windows is still looking at the new disc
                cd?.Dispose();
                Thread.Sleep(1000);
            }
        }
    }

    public void Eject(CdDrive drive) => Recorder(drive.Id).EjectMedia();
}
