using System.Text.Json;

namespace Coral.Inference.GpuRuntime;

public enum InstallState
{
    NotInstalled,

    /// <summary>Files for another ONNX Runtime, CUDA or cuDNN than this Coral pins (an older Coral downloaded them).</summary>
    OtherVersion,

    /// <summary>A file is missing or has the wrong size.</summary>
    Damaged,

    Installed,
}

/// <param name="Version">For OtherVersion: the ONNX Runtime the files are for.</param>
public sealed record InstallCheck(InstallState State, string? Version = null);

/// <summary>What a finished download writes last, so a start can tell a complete install from a partial one.</summary>
public sealed record InstallStamp(string Platform, string OnnxRuntime, string Cuda, string Cudnn, IReadOnlyList<InstalledFile> Files);

public sealed record InstalledFile(string Name, long Size);

/// <summary>
/// Where the GPU files live: &lt;data&gt;/gpu-runtime. A download fills a staging folder, which becomes the install
/// folder (named for the ONNX Runtime version) in one rename, so there is never a half install.
/// </summary>
public sealed class GpuRuntimeFolder(string dataDirectory)
{
    private const string StagingPrefix = ".staging-";
    private const string StampName = "installed.json";
    private const string RemoveMarkerName = "remove";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public string Root { get; } = Path.Combine(dataDirectory, "gpu-runtime");

    public string InstallDirectory(GpuRuntimePins pins) => Path.Combine(Root, pins.OnnxRuntime);

    private string RemoveMarker => Path.Combine(Root, RemoveMarkerName);

    public bool RemovePending => File.Exists(RemoveMarker);

    /// <summary>A new, empty staging folder.</summary>
    public string NewStaging()
    {
        var path = Path.Combine(Root, StagingPrefix + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>
    /// At start, before ONNX Runtime loads: deletes staging folders a stopped download left, and the files Remove
    /// asked to delete (a loaded DLL can't be deleted on Windows, so Remove waits for a restart).
    /// </summary>
    public void CleanUp()
    {
        if (!Directory.Exists(Root)) return;
        foreach (var staging in Directory.GetDirectories(Root, StagingPrefix + "*"))
            TryDelete(staging);
        if (!RemovePending) return;
        foreach (var install in Directory.GetDirectories(Root).Where(d => !Path.GetFileName(d).StartsWith('.')))
            TryDelete(install);
        File.Delete(RemoveMarker);
        Console.WriteLine("Removed the GPU files.");
    }

    /// <summary>
    /// Deletes installs for another ONNX Runtime than <paramref name="pins"/> (an older or newer Coral downloaded them).
    /// They never load, and each is about 2 GB. Called at start, before ONNX Runtime loads, and before a download.
    /// </summary>
    public void RemoveOtherVersions(GpuRuntimePins pins)
    {
        if (!Directory.Exists(Root)) return;
        foreach (var install in Directory.GetDirectories(Root))
        {
            var name = Path.GetFileName(install);
            if (name.StartsWith('.') || name == pins.OnnxRuntime) continue;
            if (TryDelete(install)) Console.WriteLine($"Removed the GPU files for ONNX Runtime {name}.");
        }
    }

    public void MarkForRemoval()
    {
        Directory.CreateDirectory(Root);
        File.WriteAllText(RemoveMarker, "");
    }

    /// <summary>Deletes every install now. False when a file is in use (Windows).</summary>
    public bool RemoveNow()
    {
        if (!Directory.Exists(Root)) return true;
        var ok = true;
        foreach (var install in Directory.GetDirectories(Root).Where(d => !Path.GetFileName(d).StartsWith('.')))
            ok &= TryDelete(install);
        return ok;
    }

    public InstallCheck Check(GpuRuntimePins pins, string? platform)
    {
        var platformPins = pins.For(platform);
        if (platformPins == null || !Directory.Exists(Root)) return new InstallCheck(InstallState.NotInstalled);

        var directory = InstallDirectory(pins);
        var stamp = ReadStamp(directory);
        if (stamp == null)
        {
            // Another version's folder, from an older or newer Coral.
            var other = Directory.GetDirectories(Root)
                .Select(d => (Dir: d, Stamp: ReadStamp(d)))
                .FirstOrDefault(x => x.Stamp != null && x.Stamp.Platform == platform);
            return other.Stamp != null
                ? new InstallCheck(InstallState.OtherVersion, other.Stamp.OnnxRuntime)
                : new InstallCheck(Directory.Exists(directory) ? InstallState.Damaged : InstallState.NotInstalled);
        }

        if (stamp.Platform != platform || stamp.OnnxRuntime != pins.OnnxRuntime || stamp.Cuda != pins.Cuda ||
            stamp.Cudnn != pins.Cudnn)
            return new InstallCheck(InstallState.OtherVersion, stamp.OnnxRuntime);

        foreach (var file in platformPins.Archives.SelectMany(a => a.Files))
        {
            var info = new FileInfo(Path.Combine(directory, file.Name));
            if (!info.Exists || info.Length != file.Size) return new InstallCheck(InstallState.Damaged);
        }

        return new InstallCheck(InstallState.Installed);
    }

    public static void WriteStamp(string directory, GpuRuntimePins pins, string platform)
    {
        var files = pins.For(platform)!.Archives.SelectMany(a => a.Files).Select(f => new InstalledFile(f.Name, f.Size)).ToList();
        var stamp = new InstallStamp(platform, pins.OnnxRuntime, pins.Cuda, pins.Cudnn, files);
        File.WriteAllText(Path.Combine(directory, StampName), JsonSerializer.Serialize(stamp, Json));
    }

    private static InstallStamp? ReadStamp(string directory)
    {
        var path = Path.Combine(directory, StampName);
        if (!File.Exists(path)) return null;
        try
        {
            return JsonSerializer.Deserialize<InstallStamp>(File.ReadAllText(path), Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool TryDelete(string directory)
    {
        try
        {
            Directory.Delete(directory, recursive: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"Couldn't delete {directory}. Error {ex.Message}");
            return false;
        }
    }
}
