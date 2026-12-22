using Coral.Configuration;
using Coral.Configuration.Models;
using Coral.Inference.GpuRuntime;
using Coral.Services;

namespace Coral.Api;

/// <summary>The GPU files (docs/plans/358-…): the loader at start, the service, and its loop.</summary>
public static class GpuRuntimeSetup
{
    public const string HttpClientName = "gpu-runtime";

    /// <summary>Before anything uses ONNX Runtime: cleans the GPU folder and chooses the GPU or CPU build.</summary>
    public static void AddGpuRuntime(this IServiceCollection services)
    {
        OnnxRuntimeLoader.Install(ApplicationConfiguration.AppData);
        services.AddHttpClient(HttpClientName, http => http.DefaultRequestHeaders.UserAgent.ParseAdd("Coral"));
        services.AddSingleton<IGpuOfferSettings, ConfigGpuOfferSettings>();
        services.AddSingleton(sp => new GpuRuntimeService(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient(HttpClientName),
            GpuRuntimePins.Load(),
            GpuRuntimePins.CurrentPlatform(),
            new GpuRuntimeFolder(ApplicationConfiguration.AppData),
            new CudaDriver(),
            sp.GetRequiredService<IGpuOfferSettings>(),
            sp.GetRequiredService<IServiceScopeFactory>(),
            sp.GetRequiredService<ILogger<GpuRuntimeService>>(),
            builtInGpu: AppleGpu.Name()));
        services.AddHostedService<GpuRuntimeWorker>();
    }
}

/// <summary>Runs <see cref="GpuRuntimeService.RunAsync"/>: it owns the GPU files' state.</summary>
public sealed class GpuRuntimeWorker(GpuRuntimeService service) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => service.RunAsync(stoppingToken);
}

public sealed class ConfigGpuOfferSettings : IGpuOfferSettings
{
    public bool Declined => ApplicationConfiguration.Inference.GpuOfferDeclined;

    public void Decline()
    {
        var config = new ServerConfiguration();
        ApplicationConfiguration.GetConfiguration().Bind(config);
        config.Inference.GpuOfferDeclined = true;
        ApplicationConfiguration.WriteConfiguration(config);
    }
}

