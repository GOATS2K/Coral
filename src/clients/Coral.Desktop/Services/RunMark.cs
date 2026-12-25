using System.Text.Json;
using Coral.Desktop.Api;

namespace Coral.Desktop.Services;

/// <summary>One run of Coral, as running.json keeps it.</summary>
/// <param name="Crashed">An error .NET saw ended it.</param>
internal sealed record Run(int ProcessId, DateTimeOffset Started, bool Crashed = false);

/// <summary>
/// running.json in the app's data folder, from the start to a normal close. A file that is still there at the next start
/// says that Coral didn't close by itself. That alone is no crash: a kill or a power cut leaves it too.
/// Only the one running Coral uses it (<see cref="SingleInstance"/>).
/// </summary>
internal sealed class RunMark(string? directory = null)
{
    private readonly string _path = Path.Combine(directory ?? AppData.Root, "running.json");
    private readonly Run _run = new(Environment.ProcessId, DateTimeOffset.Now);
    private volatile bool _ended;

    /// <summary>Marks this run.</summary>
    /// <returns>The run before, when it didn't close normally.</returns>
    public Run? Begin()
    {
        Run? before = null;
        try
        {
            if (File.Exists(_path)) before = JsonSerializer.Deserialize<Run>(File.ReadAllText(_path), CoralApi.Json);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            Guard.Log("couldn't read how the last run ended", e);
        }
        Write(_run);
        return before;
    }

    /// <summary>An error is about to end this run. Not after <see cref="End"/>: then the user has closed Coral already.</summary>
    public void Crashed()
    {
        if (!_ended) Write(_run with { Crashed = true });
    }

    /// <summary>A normal close, or an end the user was told about.</summary>
    public void End()
    {
        _ended = true;
        try
        {
            File.Delete(_path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Guard.Log("couldn't remove the mark of this run", e);
        }
    }

    private void Write(Run run)
    {
        try
        {
            File.WriteAllText(_path, JsonSerializer.Serialize(run, CoralApi.Json));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Guard.Log("couldn't mark this run", e);
        }
    }
}
