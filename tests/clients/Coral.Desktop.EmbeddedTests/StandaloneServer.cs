using System.Collections.Concurrent;
using System.Diagnostics;
using Coral.Configuration;

namespace Coral.Desktop.EmbeddedTests;

/// <summary>
/// The real standalone server (Coral.Api.dll from this output folder) on a data folder, on a free port of 127.0.0.1
/// (never 5031). Outgoing requests go to a proxy that isn't there, so it downloads no embedding model.
/// </summary>
public sealed class StandaloneServer : IAsyncDisposable
{
    private readonly ConcurrentQueue<string> _output = new();

    private StandaloneServer(string folder)
    {
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            WorkingDirectory = AppContext.BaseDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "Coral.Api.dll"));
        start.Environment["CORAL_Paths__Data"] = folder;
        start.Environment["ASPNETCORE_URLS"] = "http://127.0.0.1:0";
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        start.Environment["HTTP_PROXY"] = "http://127.0.0.1:9";
        start.Environment["HTTPS_PROXY"] = "http://127.0.0.1:9";
        Process = new Process { StartInfo = start };
        Process.OutputDataReceived += (_, e) => { if (e.Data != null) _output.Enqueue(e.Data); };
        Process.ErrorDataReceived += (_, e) => { if (e.Data != null) _output.Enqueue(e.Data); };
        Process.Start();
        Process.BeginOutputReadLine();
        Process.BeginErrorReadLine();
    }

    public Process Process { get; }

    public string Output => string.Join("\n", _output);

    public DataFolderHolder Holder { get; private set; } = null!;

    public Uri Address => new(Holder.Addresses[0]);

    /// <summary>Starts it and waits until it serves: its coral.server.json names this process.</summary>
    public static async Task<StandaloneServer> Start(string folder)
    {
        var server = new StandaloneServer(folder);
        var deadline = DateTime.UtcNow.AddMinutes(1);
        while (DataFolderLock.ReadHolder(folder) is not { } holder || holder.Pid != server.Process.Id)
        {
            if (server.Process.HasExited) throw new InvalidOperationException($"The standalone server stopped:\n{server.Output}");
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"The standalone server didn't start in a minute:\n{server.Output}");
            await Task.Delay(100);
        }
        server.Holder = DataFolderLock.ReadHolder(folder)!;
        return server;
    }

    /// <summary>A crash: nothing is cleaned up, and the OS frees the data folder's lock.</summary>
    public async Task Kill()
    {
        Process.Kill(entireProcessTree: true);
        await Process.WaitForExitAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (!Process.HasExited) await Kill();
        Process.Dispose();
    }
}
