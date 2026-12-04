using Coral.Api.Workers;
using Coral.Configuration;
using Coral.Configuration.Models;

namespace Coral.Api;

/// <summary>Sets how many tracks are analysed at once: saved to the configuration file and applied right away.</summary>
public static class InferenceConcurrency
{
    /// <summary>Null when applied; otherwise why the value was refused.</summary>
    public static string? Apply(EmbeddingWorker worker, int maxConcurrentInstances)
    {
        var maxCores = Environment.ProcessorCount;
        if (maxConcurrentInstances < 1 || maxConcurrentInstances > maxCores)
        {
            return $"MaxConcurrentInstances must be between 1 and {maxCores}";
        }

        var config = new ServerConfiguration();
        ApplicationConfiguration.GetConfiguration().Bind(config);
        config.Inference.MaxConcurrentInstances = maxConcurrentInstances;
        ApplicationConfiguration.WriteConfiguration(config);

        // Update the worker before returning, so a library registered straight after uses the new value
        worker.UpdateConcurrency(maxConcurrentInstances);
        return null;
    }
}
