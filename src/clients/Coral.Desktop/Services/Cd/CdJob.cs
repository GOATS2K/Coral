using Coral.Desktop.Api;

namespace Coral.Desktop.Services.Cd;

public enum CdStep { Preparing, Burning, Checking }

/// <param name="Done">0...1 of the step.</param>
internal record CdProgress(CdStep Step, double Done);

/// <param name="Name">What the CD player shows for the track.</param>
internal record CdTrack(Guid Id, CdName Name);

/// <param name="Pause">Seconds of silence between the tracks. 0: only what the music itself has.</param>
internal record CdJob(ICoralApi Api, CdName Name, IReadOnlyList<CdTrack> Tracks, int Pause);

/// <summary>Burns a CD: fetches the music from the server, makes the disc's image, burns it and compares the CD with the music.</summary>
internal static class CdBurn
{
    /// <summary>24-bit, so what has more than 16 bits gets Coral's own dither.</summary>
    private static readonly ConvertPreset Wav = new("CD", ConvertFormat.Wav, Bits: 24, CopyLossy: false, Tags: false, Cover: false);

    /// <param name="stop">Counts until the burn starts. A CD that stops halfway is lost.</param>
    public static async Task Run(CdJob job, ICdBurner burner, Action<CdProgress> progress, CancellationToken stop)
    {
        var folder = Directory.CreateDirectory(Path.Combine(AppData.Cache, "cd", Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            var tracks = new List<string>();
            var sectors = 0;
            foreach (var (i, track) in job.Tracks.Index())
            {
                progress(new CdProgress(CdStep.Preparing, (double)i / (job.Tracks.Count + 1)));
                var (wav, audio) = (Path.Combine(folder, "track.wav"), Path.Combine(folder, $"{i + 1:00}.cda"));
                await using (var to = File.Create(wav)) await job.Api.ConvertTrack(track.Id, Wav, to, stop);
                await using (var from = File.OpenRead(wav))
                await using (var to = File.Create(audio))
                    sectors += await Task.Run(() => CdAudio.Write(from, to, i < job.Tracks.Count - 1 ? job.Pause : 0), stop);
                tracks.Add(audio);
            }
            progress(new CdProgress(CdStep.Preparing, (double)job.Tracks.Count / (job.Tracks.Count + 1)));
            var image = Path.Combine(folder, "disc.raw");
            if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
            await Task.Run(() => CdImage.Write(tracks, [job.Name, .. job.Tracks.Select(t => t.Name)], image, stop), stop);
            stop.ThrowIfCancellationRequested();

            progress(new CdProgress(CdStep.Burning, 0));
            await Task.Run(() => burner.Burn(image, sectors, done => progress(new CdProgress(CdStep.Burning, done))), CancellationToken.None);
            progress(new CdProgress(CdStep.Checking, 0));
            await Task.Run(() => burner.Check(tracks, done => progress(new CdProgress(CdStep.Checking, done))), CancellationToken.None);
            // A drive that can't open its tray still burned a good CD
            await Task.Run(() => Guard.Attempt(burner.Eject, "eject the CD"), CancellationToken.None);
        }
        finally
        {
            Guard.Attempt(() => Directory.Delete(folder, recursive: true), $"delete {folder}");
        }
    }
}
