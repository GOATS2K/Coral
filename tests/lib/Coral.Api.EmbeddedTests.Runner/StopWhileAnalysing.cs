using System.Diagnostics;
using System.Text;
using Coral.Api.Workers;
using Coral.Configuration;
using Coral.Database;
using Coral.Database.Models;
using Coral.Inference;
using Coral.Services;
using Coral.Services.ChannelWrappers;
using Microsoft.Extensions.DependencyInjection;

namespace Coral.Api.EmbeddedTests;

/// <summary>What a stop in the middle of an analysis did.</summary>
/// <param name="Failed">Tracks recorded as failed: they would never be analysed again.</param>
public record StoppedAnalysis(double Seconds, int Failed, int Stored);

/// <summary>
/// Stops the built-in server while ONNX Runtime is inside a model call, as Quit does during a scan. The model
/// (<see cref="SlowModel"/>) takes much longer for a call than a stop may take.
/// </summary>
public static class StopWhileAnalysing
{
    private const int Tracks = 2;

    private sealed class ModelIsThere : IEmbeddingModelDownloader
    {
        public Task EnsureModelExists(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    public static async Task<StoppedAnalysis> Run(string folder)
    {
        var clock = new Stopwatch();
        await using (var coral = await CoralHost.StartEmbedded(new EmbeddedCoralOptions
                     {
                         DataDirectory = folder,
                         ConfigureServices = s => s.AddSingleton<IEmbeddingModelDownloader, ModelIsThere>(),
                     }))
        {
            Directory.CreateDirectory(ApplicationConfiguration.Models);
            SlowModel.Write(Path.Combine(ApplicationConfiguration.Models, EmbeddingModel.FileName));
            var jobs = coral.App.Services.GetRequiredService<IEmbeddingChannel>().GetWriter();
            var tracks = Enumerable.Range(0, Tracks).Select(i => NewTrack(folder, i)).ToList();
            await using (var scope = coral.App.Services.CreateAsyncScope())
            {
                // Only tracks of the library are analysed
                var context = scope.ServiceProvider.GetRequiredService<CoralDbContext>();
                context.Tracks.AddRange(tracks);
                await context.SaveChangesAsync();
            }
            foreach (var track in tracks) await jobs.WriteAsync(new EmbeddingJob(track, null));
            await UntilTheModelRuns(coral.App.Services.GetRequiredService<EmbeddingWorker>());
            Console.WriteLine("The model is running: stopping");
            clock.Start();
        }

        clock.Stop();
        await using var again = await CoralHost.StartEmbedded(new EmbeddedCoralOptions
        {
            DataDirectory = folder,
            ConfigureServices = NoModelDownload.Use,
        });
        var embeddings = again.App.Services.GetRequiredService<IEmbeddingService>();
        return new StoppedAnalysis(clock.Elapsed.TotalSeconds, (await embeddings.GetAllFailedTrackIdsAsync()).Count,
            (await embeddings.GetAllTrackIdsWithEmbeddingsAsync()).Count);
    }

    /// <summary>
    /// Both tracks are being analysed and this process has worked for 3 s of processor time since: decoding the short
    /// start of a track takes a fraction of that, so the rest is the model.
    /// </summary>
    private static async Task UntilTheModelRuns(EmbeddingWorker worker)
    {
        using var process = Process.GetCurrentProcess();
        var deadline = DateTime.UtcNow.AddMinutes(1);
        TimeSpan? since = null;
        while (since is null || process.TotalProcessorTime - since < TimeSpan.FromSeconds(3))
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("The model never ran");
            await Task.Delay(50);
            process.Refresh();
            if (worker.InFlight == Tracks) since ??= process.TotalProcessorTime;
        }
    }

    private static Track NewTrack(string folder, int number)
    {
        var path = Path.Combine(folder, $"tone{number}.wav");
        WriteTone(path, seconds: 90);
        return new Track
        {
            Id = Guid.NewGuid(), Title = $"Tone {number}", DurationInSeconds = 90,
            Album = new Album { Name = $"Tone {number}" },
            AudioFile = new AudioFile
            {
                FilePath = path, AudioMetadata = new AudioMetadata { Codec = "wav" },
                Library = new MusicLibrary { LibraryPath = $"/nowhere/{number}" },
            },
        };
    }

    /// <summary>A 220 Hz tone, 16 bits, mono, 16 kHz.</summary>
    internal static void WriteTone(string path, int seconds)
    {
        const int rate = EmbeddingModel.SampleRate;
        var samples = rate * seconds;
        using var file = new BinaryWriter(File.Create(path));
        file.Write("RIFF"u8);
        file.Write(36 + samples * 2);
        file.Write("WAVEfmt "u8);
        file.Write(16);
        file.Write((short)1);
        file.Write((short)1);
        file.Write(rate);
        file.Write(rate * 2);
        file.Write((short)2);
        file.Write((short)16);
        file.Write("data"u8);
        file.Write(samples * 2);
        for (var i = 0; i < samples; i++) file.Write((short)(8000 * Math.Sin(i * 2 * Math.PI * 220 / rate)));
    }
}
