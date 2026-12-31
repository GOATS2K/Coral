using System.Diagnostics;
using Coral.Desktop.Api;

namespace Coral.Desktop.Services.Cd;

public enum CdStep { Preparing, Burning, Checking }

/// <param name="Done">0...1 of the step.</param>
internal record CdProgress(CdStep Step, double Done);

/// <param name="Name">What the CD player shows for the track.</param>
internal record CdTrack(Guid Id, CdName Name);

/// <param name="Speed">In sectors a second.</param>
/// <param name="Titles">The CD has its names, for players that show them.</param>
/// <param name="Pause">Seconds of silence between the tracks. 0: only what the music itself has.</param>
/// <param name="Check">Compares the CD with the music afterwards.</param>
internal record CdJob(ICoralApi Api, CdDrive Drive, int Speed, CdName Name, IReadOnlyList<CdTrack> Tracks, bool Titles = true, int Pause = 0, bool Check = true, bool Eject = true);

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
            await Task.Run(() => CdImage.Write(tracks, job.Titles ? [job.Name, .. job.Tracks.Select(t => t.Name)] : [], image, stop), stop);
            stop.ThrowIfCancellationRequested();

            Log($"{job.Drive.Name}, {(double)job.Speed / CdAudio.SectorsPerSecond:0}x, {tracks.Count} tracks, {TimeSpan.FromSeconds(sectors / CdAudio.SectorsPerSecond):h\\:mm\\:ss}, titles {job.Titles}, pause {job.Pause} s. The burn begins");
            progress(new CdProgress(CdStep.Burning, 0));
            var began = Stopwatch.GetTimestamp();
            await Task.Run(() => burner.Burn(job.Drive, image, sectors, job.Speed, done => progress(new CdProgress(CdStep.Burning, done))), CancellationToken.None);
            Log($"burned in {Stopwatch.GetElapsedTime(began):m\\:ss}");
            if (job.Check)
            {
                progress(new CdProgress(CdStep.Checking, 0));
                began = Stopwatch.GetTimestamp();
                await Task.Run(() => burner.Check(job.Drive, tracks, done => progress(new CdProgress(CdStep.Checking, done))), CancellationToken.None);
                Log($"checked in {Stopwatch.GetElapsedTime(began):m\\:ss}, all the same");
            }
            // A drive that can't open its tray still burned a good CD
            if (job.Eject) await Task.Run(() => Guard.Attempt(() => burner.Eject(job.Drive), "eject the CD"), CancellationToken.None);
        }
        finally
        {
            Guard.Attempt(() => Directory.Delete(folder, recursive: true), $"delete {folder}");
        }
    }

    private static void Log(string line) => Console.Error.WriteLine($"[Coral] burn a CD: {line}");
}
