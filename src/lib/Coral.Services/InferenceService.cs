using System.Security.Cryptography;
using Coral.Configuration;
using Coral.Configuration.Models;
using Coral.Inference;

namespace Coral.Services;

public class InferenceException : Exception
{
    public string FilePath { get; }

    public InferenceException(string message, string filePath, Exception? innerException = null)
        : base(message, innerException)
    {
        FilePath = filePath;
    }
}

/// <summary>Downloads the embedding model when it's missing or damaged.</summary>
public interface IEmbeddingModelDownloader
{
    Task EnsureModelExists(CancellationToken cancellationToken = default);
}

/// <summary>Analyses one track: its embedding, key and mood.</summary>
public interface ITrackAnalyser
{
    Task<TrackAnalysis> RunAnalysis(string filePath, double durationSeconds, CancellationToken cancellationToken = default);
}

/// <summary>
/// Track embeddings for recommendations: Coral.Inference's pipeline (ffmpeg decode, Essentia-identical
/// preprocessing, Discogs-EffNet on ONNX Runtime), with the model downloaded on first use.
/// </summary>
public sealed class InferenceService : IEmbeddingModelDownloader, ITrackAnalyser, IDisposable
{
    /// <summary>Coral's build of the model (src/tools/embedding-model), on Coral's CDN (a Cloudflare R2 bucket).</summary>
    private const string ModelUrl =
        "https://cdn.nectarine.sh/models/" + EmbeddingModel.FileName;

    private const string ModelSha256 = "87026dec9a824a241b4eb5b7ca24e101b39759cf50aa59b6b8b071446ccfd54d";

    /// <summary>A model file Coral fetches by name and checks by SHA-256.</summary>
    private sealed record ModelFile(string FileName, string Url, string Sha256);

    /// <summary>
    /// Essentia's MusiCNN and mood heads (essentia.upf.edu/models, CC BY-NC-SA 4.0, as the embedding model). Optional:
    /// without them, tracks get an embedding and a key, and no mood.
    /// </summary>
    private static readonly ModelFile[] MoodModels =
    [
        new(MoodModel.BackboneFileName,
            "https://essentia.upf.edu/models/feature-extractors/musicnn/" + MoodModel.BackboneFileName,
            "49668ffec47e52e94b96f45930bb46a28a1368d4bdfb5c05378fa834aca616e1"),
        new(MoodModel.AggressiveFileName,
            "https://essentia.upf.edu/models/classification-heads/mood_aggressive/" + MoodModel.AggressiveFileName,
            "28121d76b36549584f99d3ab2f2ea11561dd5a2617ae15c2d83b9a4cd96ae9a8"),
        new(MoodModel.RelaxedFileName,
            "https://essentia.upf.edu/models/classification-heads/mood_relaxed/" + MoodModel.RelaxedFileName,
            "0f80db5cbbb4913687875a03174d734f49acdcce02b7247aaeade8463d18e04a"),
        new(MoodModel.HappyFileName,
            "https://essentia.upf.edu/models/classification-heads/mood_happy/" + MoodModel.HappyFileName,
            "250db7b11d058af80c13cec62f3b2e3712cd241d9a07c5a2f42239fe4362d9ac"),
    ];

    /// <summary>
    /// Essentia's DEAM head (valence and arousal, the same licence as the mood heads), on the mood models' MusiCNN.
    /// Optional on its own: without it, tracks get a mood and no valence or energy.
    /// </summary>
    private static readonly ModelFile ValenceEnergyModel =
        new(MoodModel.DeamFileName,
            "https://essentia.upf.edu/models/classification-heads/deam/" + MoodModel.DeamFileName,
            "2cb8f33f188d73fcb651f7c065b049959166c7852f454a59c13e66fe2c092bde");

    private readonly HttpClient _httpClient;
    private readonly string _modelPath;
    private readonly Lazy<EmbeddingPipeline> _pipeline;
    private OnnxSessions? _sessions;

    public InferenceService(HttpClient httpClient)
    {
        _httpClient = httpClient;
        _modelPath = Path.Combine(ApplicationConfiguration.Models, EmbeddingModel.FileName);
        _pipeline = new Lazy<EmbeddingPipeline>(CreatePipeline);
    }

    /// <summary>
    /// Downloads the embedding model if it is missing or does not match its checksum, then the mood models and the
    /// valence and energy model. A mood or valence and energy model that can't be fetched is logged and skipped:
    /// analysis then runs without it.
    /// </summary>
    public async Task EnsureModelExists(CancellationToken cancellationToken = default)
    {
        await EnsureFileAsync(new ModelFile(EmbeddingModel.FileName, ModelUrl, ModelSha256), cancellationToken);
        foreach (var model in MoodModels)
        {
            try
            {
                await EnsureFileAsync(model, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // A damaged file must not load: without it, analysis runs without mood.
                File.Delete(Path.Combine(ApplicationConfiguration.Models, model.FileName));
                Console.WriteLine($"Couldn't download the mood model {model.FileName}. Tracks get no mood. Error {ex.Message}");
            }
        }

        try
        {
            await EnsureFileAsync(ValenceEnergyModel, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            File.Delete(Path.Combine(ApplicationConfiguration.Models, ValenceEnergyModel.FileName));
            Console.WriteLine($"Couldn't download the valence and energy model {ValenceEnergyModel.FileName}. " +
                              $"Tracks get no valence or energy. Error {ex.Message}");
        }
    }

    private async Task EnsureFileAsync(ModelFile model, CancellationToken cancellationToken)
    {
        var path = Path.Combine(ApplicationConfiguration.Models, model.FileName);
        if (File.Exists(path) && await Sha256Async(path, cancellationToken) == model.Sha256)
            return;

        Console.WriteLine($"Downloading {model.Url} to {path}...");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var partial = path + ".partial";
        await using (var target = File.Create(partial))
        await using (var source = await _httpClient.GetStreamAsync(model.Url, cancellationToken))
            await source.CopyToAsync(target, cancellationToken);

        var hash = await Sha256Async(partial, cancellationToken);
        if (hash != model.Sha256)
        {
            File.Delete(partial);
            throw new InvalidOperationException(
                $"The downloaded model {model.FileName} has SHA-256 {hash}, expected {model.Sha256}.");
        }

        File.Move(partial, path, overwrite: true);
        Console.WriteLine($"{model.FileName} downloaded.");
    }

    /// <summary>Returns the track's 1280-float embedding.</summary>
    /// <exception cref="InferenceException">The file could not be decoded, or is too short.</exception>
    public async Task<float[]> RunInference(string filePath, CancellationToken cancellationToken = default)
    {
        try
        {
            return await _pipeline.Value.EmbedAsync(filePath, cancellationToken);
        }
        catch (EmbeddingException ex)
        {
            throw new InferenceException(ex.Message, filePath, ex);
        }
    }

    /// <summary>Returns the track's embedding, key and mood (no mood without the mood models).</summary>
    /// <param name="durationSeconds">The track's length, to spread the mood patches over it.</param>
    /// <exception cref="InferenceException">The file could not be decoded, or is too short.</exception>
    public async Task<TrackAnalysis> RunAnalysis(string filePath, double durationSeconds,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await _pipeline.Value.AnalyseAsync(filePath, durationSeconds, cancellationToken);
        }
        catch (EmbeddingException ex)
        {
            throw new InferenceException(ex.Message, filePath, ex);
        }
    }

    public void Dispose()
    {
        if (_pipeline.IsValueCreated) _pipeline.Value.Dispose();
        _sessions?.Dispose();
    }

    private EmbeddingPipeline CreatePipeline()
    {
        var settings = ApplicationConfiguration.Inference;
        var valenceEnergy = File.Exists(Path.Combine(ApplicationConfiguration.Models, ValenceEnergyModel.FileName));
        var moodPresent = MoodModelsPresent();
        string[] models = moodPresent
            ? [_modelPath, Path.Combine(ApplicationConfiguration.Models, MoodModel.BackboneFileName)]
            : [_modelPath];
        var choice = ChooseSessions(settings.Device, settings.CpuMemoryArena, new OrtProviderSource(),
            sessions => ProviderCheck.Run(sessions, models));
        Console.WriteLine(choice.Log);
        _sessions = choice.Sessions;

        var backend = new OnnxEmbeddingBackend(_modelPath, choice.Sessions);
        var mood = moodPresent ? new OnnxMoodBackend(ApplicationConfiguration.Models, choice.Sessions, valenceEnergy) : null;
        if (mood == null) Console.WriteLine("The mood models are missing. Tracks get no mood.");
        else if (!valenceEnergy) Console.WriteLine("The valence and energy model is missing. Tracks get no valence or energy.");
        return new EmbeddingPipeline(backend, mood);
    }

    /// <summary>The sessions the models run on, and the one line to log about it.</summary>
    public sealed record SessionChoice(OnnxSessions Sessions, string Log);

    /// <summary>
    /// Where the models run for <paramref name="device"/>: the CPU, or the first GPU provider that passes
    /// <paramref name="check"/>. A GPU that can't be used falls back to the CPU, never stops analysis.
    /// </summary>
    public static SessionChoice ChooseSessions(InferenceDevice device, bool memoryArena, IProviderSource source,
        Func<OnnxSessions, string?> check)
    {
        if (device == InferenceDevice.Cpu)
            return new SessionChoice(OnnxSessions.Cpu(memoryArena), "Analysis runs on the CPU (Inference:Device is Cpu).");

        var sessions = OnnxSessions.Choose(memoryArena, source, check);
        if (sessions.FallbackReason == null)
            return new SessionChoice(sessions, $"Analysis runs on the GPU with ONNX Runtime's {sessions.Provider.DisplayName} provider.");

        var log = $"Analysis runs on the CPU: no GPU could be used ({sessions.FallbackReason}).";
        return new SessionChoice(sessions, device == InferenceDevice.Gpu ? "Warning: Inference:Device is Gpu. " + log : log);
    }

    /// <summary>Whether every mood model is on disk. EnsureModelExists deletes one that fails its hash.</summary>
    private static bool MoodModelsPresent() =>
        MoodModels.All(m => File.Exists(Path.Combine(ApplicationConfiguration.Models, m.FileName)));

    private static async Task<string> Sha256Async(string path, CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellationToken));
    }
}
