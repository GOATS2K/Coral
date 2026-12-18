using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Coral.Inference.GpuRuntime;

/// <summary>
/// The GPU files Coral downloads, pinned in gpu-runtime.json (written by src/tools/gpu-runtime/pin.py): ONNX Runtime's
/// GPU build from nuget.org, and CUDA and cuDNN from NVIDIA's redist site, per platform.
/// </summary>
public sealed record GpuRuntimePins(
    string OnnxRuntime,
    string Cuda,
    string Cudnn,
    int MinDriverCudaVersion,
    string MinDriver,
    int MinComputeCapability,
    IReadOnlyDictionary<string, GpuPlatformPins> Platforms)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly Lazy<GpuRuntimePins> Embedded = new(() =>
    {
        using var stream = typeof(GpuRuntimePins).Assembly.GetManifestResourceStream("Coral.Inference.gpu-runtime.json")
                           ?? throw new InvalidOperationException("gpu-runtime.json is not embedded.");
        return Parse(stream);
    });

    /// <summary>The pinned file built into Coral.</summary>
    public static GpuRuntimePins Load() => Embedded.Value;

    public static GpuRuntimePins Parse(Stream json) =>
        JsonSerializer.Deserialize<GpuRuntimePins>(json, Json) ?? throw new InvalidDataException("gpu-runtime.json is empty.");

    /// <summary>This computer's platform name in the file, or null where Coral offers no GPU files.</summary>
    public static string? CurrentPlatform() => PlatformFor(
        OperatingSystem.IsLinux(), OperatingSystem.IsWindows(), RuntimeInformation.ProcessArchitecture);

    public static string? PlatformFor(bool linux, bool windows, Architecture architecture) =>
        architecture != Architecture.X64 ? null
        : linux ? "linux-x64"
        : windows ? "win-x64"
        : null;

    /// <summary>The files for <paramref name="platform"/>, or null when there are none.</summary>
    public GpuPlatformPins? For(string? platform) =>
        platform != null && Platforms.TryGetValue(platform, out var pins) ? pins : null;
}

/// <param name="DownloadBytes">All archives together.</param>
/// <param name="InstalledBytes">The files kept, together.</param>
/// <param name="SpaceBytes">The most disk a download uses at once: the files kept plus the largest archive.</param>
/// <param name="OnnxRuntimeLibrary">The GPU build's ONNX Runtime library, which Coral loads.</param>
/// <param name="Load">The CUDA and cuDNN libraries, each after the ones it needs. Coral loads them first.</param>
public sealed record GpuPlatformPins(
    long DownloadBytes,
    long InstalledBytes,
    long SpaceBytes,
    string OnnxRuntimeLibrary,
    IReadOnlyList<string> Load,
    IReadOnlyList<GpuArchive> Archives);

/// <param name="Title">What the user sees ("cuBLAS").</param>
/// <param name="Does">One short sentence on what it does.</param>
/// <param name="Owner">Who owns it ("NVIDIA", "Microsoft").</param>
/// <param name="Source">The host it comes from.</param>
/// <param name="Format">"zip" (also .nupkg) or "tar.xz".</param>
public sealed record GpuArchive(
    string Name,
    string Title,
    string Does,
    string Owner,
    string Source,
    string Url,
    long Size,
    string Sha256,
    string Format,
    IReadOnlyList<GpuFile> Files)
{
    /// <summary>nuget.org archives only: the package hash as nuget.org publishes it (SHA512, base64), for check_pins.py.</summary>
    public string? Sha512 { get; init; }
}

/// <param name="Path">The entry's path in the archive.</param>
/// <param name="Name">The file's name once installed (on Linux the library's SONAME).</param>
public sealed record GpuFile(string Path, string Name, long Size, string Sha256);
