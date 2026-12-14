using System.Security.Cryptography;
using Coral.Configuration;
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

/// <summary>
/// Track embeddings for recommendations: Coral.Inference's pipeline (ffmpeg decode, Essentia-identical
/// preprocessing, Discogs-EffNet on ONNX Runtime), with the model downloaded on first use.
/// </summary>
public sealed class InferenceService : IEmbeddingModelDownloader, IDisposable
{
    /// <summary>Coral's build of the model (src/tools/embedding-model), on Coral's CDN (a Cloudflare R2 bucket).</summary>
    private const string ModelUrl =
        "https://cdn.nectarine.sh/models/" + EmbeddingModel.FileName;

    private const string ModelSha256 = "87026dec9a824a241b4eb5b7ca24e101b39759cf50aa59b6b8b071446ccfd54d";

    private readonly HttpClient _httpClient;
    private readonly string _modelPath;
    private readonly Lazy<EmbeddingPipeline> _pipeline;

    public InferenceService(HttpClient httpClient)
    {
        _httpClient = httpClient;
        _modelPath = Path.Combine(ApplicationConfiguration.Models, EmbeddingModel.FileName);
        _pipeline = new Lazy<EmbeddingPipeline>(CreatePipeline);
    }

    /// <summary>Downloads the model if it is missing or does not match its checksum.</summary>
    public async Task EnsureModelExists(CancellationToken cancellationToken = default)
    {
        if (File.Exists(_modelPath) && await Sha256Async(_modelPath, cancellationToken) == ModelSha256)
            return;

        Console.WriteLine($"Downloading the embedding model from {ModelUrl} to {_modelPath}...");
        Directory.CreateDirectory(Path.GetDirectoryName(_modelPath)!);
        var partial = _modelPath + ".partial";
        await using (var target = File.Create(partial))
        await using (var source = await _httpClient.GetStreamAsync(ModelUrl, cancellationToken))
            await source.CopyToAsync(target, cancellationToken);

        var hash = await Sha256Async(partial, cancellationToken);
        if (hash != ModelSha256)
        {
            File.Delete(partial);
            throw new InvalidOperationException(
                $"The downloaded embedding model has SHA-256 {hash}, expected {ModelSha256}.");
        }

        File.Move(partial, _modelPath, overwrite: true);
        Console.WriteLine("Embedding model downloaded.");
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

    public void Dispose()
    {
        if (_pipeline.IsValueCreated) _pipeline.Value.Dispose();
    }

    private EmbeddingPipeline CreatePipeline()
    {
        var backend = new OnnxCpuBackend(_modelPath, ApplicationConfiguration.Inference.CpuMemoryArena);
        Console.WriteLine($"Embeddings run on {backend.Name} with ONNX Runtime.");
        return new EmbeddingPipeline(backend);
    }

    private static async Task<string> Sha256Async(string path, CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellationToken));
    }
}
