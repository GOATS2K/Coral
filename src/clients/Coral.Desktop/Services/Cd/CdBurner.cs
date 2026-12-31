using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Coral.Desktop.Services.Cd;

/// <summary>What is in the burner now.</summary>
public enum CdDisc { NoBurner, None, NotBlank, Blank }

/// <summary>The CD burner. Everything here takes its time: call it away from the window's thread.</summary>
internal interface ICdBurner
{
    CdDisc Look();
    /// <param name="sectors">How long the music is.</param>
    /// <param name="progress">0...1.</param>
    void Burn(string image, int sectors, Action<double> progress);
    /// <summary>Throws when the CD doesn't have this music.</summary>
    void Check(IReadOnlyList<string> tracks, Action<double> progress);
    void Eject();
}

/// <summary>The first burner Windows knows.</summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsCdBurner : ICdBurner
{
    private static Imapi.IDiscRecorder2? Recorder()
    {
        var master = Imapi.Create<Imapi.IDiscMaster2>("IMAPI2.MsftDiscMaster2");
        if (master.Count == 0) return null;
        var recorder = Imapi.Create<Imapi.IDiscRecorder2>("IMAPI2.MsftDiscRecorder2");
        recorder.InitializeDiscRecorder(master[0]);
        return recorder;
    }

    private static Imapi.IDiscRecorder2 Needed() => Recorder() ?? throw new IOException("There is no CD burner.");
    private static string Drive(Imapi.IDiscRecorder2 recorder) => ((string)recorder.VolumePathNames[0]).TrimEnd('\\');

    public CdDisc Look()
    {
        if (Recorder() is not { } recorder) return CdDisc.NoBurner;
        try
        {
            if (Blank(recorder)) return CdDisc.Blank;
        }
        catch (COMException)
        {
            // Not a failure: Windows answers so for every disc it can't burn, and for none
        }
        return new DriveInfo(Drive(recorder)).IsReady ? CdDisc.NotBlank : CdDisc.None;
    }

    private static bool Blank(Imapi.IDiscRecorder2 recorder)
    {
        var disc = Imapi.Create<Imapi.IDiscFormat2RawCD>("IMAPI2.MsftDiscFormat2RawCD");
        if (!disc.IsCurrentMediaSupported(recorder)) return false;
        disc.Recorder = recorder;
        return disc.MediaHeuristicallyBlank;
    }

    public void Burn(string image, int sectors, Action<double> progress)
    {
        var recorder = Needed();
        if (!Blank(recorder)) throw new IOException("The CD isn’t blank.");
        var disc = Imapi.Create<Imapi.IDiscFormat2RawCD>("IMAPI2.MsftDiscFormat2RawCD");
        disc.Recorder = recorder;
        disc.ClientName = "Coral";
        // The slowest speed: audio CDs burned slowly play in more players
        disc.SetWriteSpeed(disc.SupportedWriteSpeeds.Select(Convert.ToInt32).Min(), false);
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

    /// <summary>Compares a second of sound at the start, in the middle and at the end of every track.</summary>
    public void Check(IReadOnlyList<string> tracks, Action<double> progress)
    {
        using var cd = Open(Drive(Needed()));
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
    private static CdReader Open(string drive)
    {
        for (var tries = 0; ; tries++)
        {
            CdReader? cd = null;
            try
            {
                cd = new CdReader(drive);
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

    public void Eject() => Needed().EjectMedia();
}
