using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Coral.Configuration;

namespace Coral.Api.EmbeddedTests;

/// <summary>A .NET program of the test output run as a child process, with its output kept for messages.</summary>
public class ChildProcess : IAsyncDisposable
{
    private readonly ConcurrentQueue<string> _output = new();

    /// <param name="environment">Variables for the child. A null value removes one the child would inherit.</param>
    protected ChildProcess(string dll, IEnumerable<string> args, Dictionary<string, string?> environment)
    {
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            WorkingDirectory = AppContext.BaseDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, dll));
        foreach (var arg in args)
            start.ArgumentList.Add(arg);
        foreach (var (name, value) in environment)
        {
            if (value == null)
                start.Environment.Remove(name);
            else
                start.Environment[name] = value;
        }

        Process = new Process { StartInfo = start };
        Process.OutputDataReceived += (_, e) => { if (e.Data != null) _output.Enqueue(e.Data); };
        Process.ErrorDataReceived += (_, e) => { if (e.Data != null) _output.Enqueue(e.Data); };
        Process.Start();
        Process.BeginOutputReadLine();
        Process.BeginErrorReadLine();
    }

    public Process Process { get; }

    public string Output => string.Join("\n", _output);

    public IReadOnlyList<string> Lines => _output.ToList();

    /// <summary>Waits until the process ends on its own, and gives its exit code.</summary>
    public async Task<int> Exited(TimeSpan timeout)
    {
        using var cancel = new CancellationTokenSource(timeout);
        try
        {
            await Process.WaitForExitAsync(cancel.Token);
        }
        catch (OperationCanceledException)
        {
            throw new TimeoutException($"{Process.StartInfo.ArgumentList[0]} didn't exit in {timeout}:\n{Output}");
        }
        // The last output lines arrive after the exit
        Process.WaitForExit();
        return Process.ExitCode;
    }

    /// <summary>A crash: SIGKILL on Linux and macOS, TerminateProcess on Windows. Nothing is cleaned up.</summary>
    public async Task Kill()
    {
        Process.Kill(entireProcessTree: true);
        await Process.WaitForExitAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (!Process.HasExited)
            await Kill();
        Process.Dispose();
    }
}

/// <summary>
/// The real standalone server (Coral.Api.dll) on a data folder, on a free port of 127.0.0.1. Outgoing requests go to
/// a proxy that isn't there, so it downloads no embedding model.
/// </summary>
public sealed class StandaloneServer : ChildProcess
{
    private StandaloneServer(string folder, Dictionary<string, string?>? environment = null)
        : base("Coral.Api.dll", [], Variables(folder, environment))
    {
        Folder = folder;
    }

    private static Dictionary<string, string?> Variables(string folder, Dictionary<string, string?>? extra)
    {
        var environment = new Dictionary<string, string?>
        {
            ["CORAL_Paths__Data"] = folder,
            ["ASPNETCORE_URLS"] = "http://127.0.0.1:0",
            ["ASPNETCORE_ENVIRONMENT"] = "Production",
            ["HTTP_PROXY"] = "http://127.0.0.1:9",
            ["HTTPS_PROXY"] = "http://127.0.0.1:9",
        };
        foreach (var (name, value) in extra ?? [])
            environment[name] = value;
        return environment;
    }

    public string Folder { get; }

    /// <summary>What it wrote to coral.server.json, once it serves.</summary>
    public DataFolderHolder Holder { get; private set; } = null!;

    public Uri Address => new(Holder.Addresses[0]);

    /// <summary>Starts it without waiting: for a server that is expected to stop at once.</summary>
    public static StandaloneServer Launch(string folder, Dictionary<string, string?>? environment = null) =>
        new(folder, environment);

    /// <summary>Starts it and waits until it serves: its coral.server.json names this process.</summary>
    /// <param name="environment">Variables that replace the defaults above. A null value removes one.</param>
    public static async Task<StandaloneServer> Start(string folder, Dictionary<string, string?>? environment = null)
    {
        var server = new StandaloneServer(folder, environment);
        var deadline = DateTime.UtcNow.AddMinutes(1);
        while (DataFolderLock.ReadHolder(folder) is not { } holder || holder.Pid != server.Process.Id)
        {
            if (server.Process.HasExited)
                throw new InvalidOperationException($"The standalone server stopped:\n{server.Output}");
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException($"The standalone server didn't start in a minute:\n{server.Output}");
            await Task.Delay(100);
        }

        server.Holder = DataFolderLock.ReadHolder(folder)!;
        return server;
    }

    public CoralApi Api() => new(new HttpClient { BaseAddress = Address });

    /// <summary>A clean stop (SIGTERM). Windows has no SIGTERM to send, so there it is a kill.</summary>
    public async Task Stop()
    {
        if (OperatingSystem.IsWindows())
        {
            await Kill();
            return;
        }

        using var kill = System.Diagnostics.Process.Start("kill", ["-TERM", Process.Id.ToString()]);
        await kill.WaitForExitAsync();
        await Exited(TimeSpan.FromSeconds(30));
    }
}

/// <summary>The built-in server in another process (Coral.Api.EmbeddedTests.Runner): for a second data folder.</summary>
public sealed class Runner : ChildProcess
{
    /// <summary>The runner's result line starts with this (its Program.cs).</summary>
    private const string ResultPrefix = "result: ";

    private Runner(string folder, params string[] more) : base("Coral.Api.EmbeddedTests.Runner.dll", [folder, .. more], new Dictionary<string, string?>
    {
        ["CORAL_Paths__Data"] = folder,
        ["CORAL_Inference__Device"] = "Cpu",
    })
    {
    }

    /// <summary>Opens the folder, signs in as the owner and gives the library it sees.</summary>
    public static Task<LibrarySnapshot> Snapshot(string folder) => Result<LibrarySnapshot>(new Runner(folder));

    /// <summary>Stops a server on the folder while the analysis model runs, and gives what that did.</summary>
    public static Task<StoppedAnalysis> StopWhileAnalysing(string folder) => Result<StoppedAnalysis>(new Runner(folder, "analyse"));

    /// <summary>Stops servers on the folder at three points of a scan, then scans twice to the end.</summary>
    public static Task<List<ScannedLibrary>> StopWhileScanning(string folder) => Result<List<ScannedLibrary>>(new Runner(folder, "scan"));

    /// <summary>Stops a server on the folder while its scan waits for a file that never answers.</summary>
    public static Task<List<ScannedLibrary>> StopAtADeadFile(string folder) => Result<List<ScannedLibrary>>(new Runner(folder, "scan-dead-file"));

    private static async Task<T> Result<T>(Runner started)
    {
        await using var runner = started;
        var exitCode = await runner.Exited(TimeSpan.FromMinutes(2));
        if (exitCode != 0)
            throw new InvalidOperationException($"The runner exited with {exitCode}:\n{runner.Output}");
        var result = runner.Lines.LastOrDefault(l => l.StartsWith(ResultPrefix))
                     ?? throw new InvalidOperationException($"The runner gave no result:\n{runner.Output}");
        return JsonSerializer.Deserialize<T>(result[ResultPrefix.Length..], CoralApi.Json)!;
    }
}
