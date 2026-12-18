using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.ML.OnnxRuntime;

namespace Coral.Inference.GpuRuntime;

public enum OnnxRuntimeBuild
{
    /// <summary>ONNX Runtime hasn't loaded yet (nothing analysed since the start).</summary>
    NotLoaded,
    Cpu,
    Gpu,
}

/// <summary>Which ONNX Runtime the resolver loads: the downloaded GPU build, or the CPU build Coral ships.</summary>
/// <param name="Directory">For the GPU build, the folder with its files.</param>
/// <param name="Log">One line for the log.</param>
public sealed record LoaderChoice(bool Gpu, string? Directory, string Log);

/// <summary>
/// Loads the GPU build of ONNX Runtime from Coral's data folder when its files are installed and match the pinned
/// versions, else the CPU build Coral ships. Set up once at start, before anything uses ONNX Runtime. The choice is
/// made then: files downloaded later are used after the next restart.
/// </summary>
public static class OnnxRuntimeLoader
{
    private static int _installed;
    private static volatile LoaderChoice? _choice;
    private static volatile GpuRuntimePins? _pins;
    private static volatile string? _platform;
    private static int _build;

    /// <summary>The choice made at start, or null before <see cref="Install"/>.</summary>
    public static LoaderChoice? Choice => _choice;

    public static OnnxRuntimeBuild Build => (OnnxRuntimeBuild)Volatile.Read(ref _build);

    private static int _analysisOnGpu = -1;

    /// <summary>Whether analysis runs on a GPU provider (PR #210's check), or null before the models first open.</summary>
    public static bool? AnalysisOnGpu => Volatile.Read(ref _analysisOnGpu) switch { -1 => null, 0 => false, _ => true };

    /// <summary>Called once the provider is chosen, for the status in Settings.</summary>
    public static void ReportProvider(bool gpu) => Volatile.Write(ref _analysisOnGpu, gpu ? 1 : 0);

    /// <summary>
    /// Cleans the GPU folder (a stopped download, a removal waiting for this restart), chooses the build and sets the
    /// resolver. Only the first call counts (tests and the desktop can build the server more than once).
    /// </summary>
    public static void Install(string dataDirectory)
    {
        if (Interlocked.Exchange(ref _installed, 1) == 1) return;
        var folder = new GpuRuntimeFolder(dataDirectory);
        GpuRuntimePins pins;
        try
        {
            folder.CleanUp();
            pins = GpuRuntimePins.Load();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Couldn't check the GPU files. Analysis runs on the CPU. Error {ex.Message}");
            return;
        }

        var platform = GpuRuntimePins.CurrentPlatform();
        _pins = pins;
        _platform = platform;
        _choice = Choose(folder.Check(pins, platform), pins, folder.InstallDirectory(pins));
        if (pins.For(platform) != null) Console.WriteLine(_choice.Log);
        // After the line that names them: files for another ONNX Runtime never load here.
        folder.RemoveOtherVersions(pins);
        NativeLibrary.SetDllImportResolver(typeof(InferenceSession).Assembly, Resolve);
    }

    /// <summary>The build for an install check, and the line to log.</summary>
    public static LoaderChoice Choose(InstallCheck check, GpuRuntimePins pins, string directory) => check.State switch
    {
        InstallState.Installed => new LoaderChoice(true, directory, $"Loading the GPU build of ONNX Runtime {pins.OnnxRuntime}."),
        InstallState.OtherVersion => new LoaderChoice(false, null,
            $"The GPU files are for ONNX Runtime {check.Version}. This Coral uses {pins.OnnxRuntime}. Analysis runs on the CPU."),
        InstallState.Damaged => new LoaderChoice(false, null, "The GPU files are damaged. Analysis runs on the CPU."),
        _ => new LoaderChoice(false, null, "The GPU files are not installed. Analysis runs on the CPU."),
    };

    private static IntPtr Resolve(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (libraryName != "onnxruntime") return IntPtr.Zero;
        var choice = _choice;
        var platformPins = _pins?.For(_platform);
        if (choice is not { Gpu: true, Directory: { } directory } || platformPins == null)
        {
            Volatile.Write(ref _build, (int)OnnxRuntimeBuild.Cpu);
            return IntPtr.Zero;
        }

        try
        {
            // ONNX Runtime's CUDA provider names its CUDA libraries with no search path, and cuDNN loads its parts by
            // name: once loaded here, the system finds them in this process.
            foreach (var name in platformPins.Load)
                NativeLibrary.Load(Path.Combine(directory, name));
            var handle = NativeLibrary.Load(Path.Combine(directory, platformPins.OnnxRuntimeLibrary));
            Volatile.Write(ref _build, (int)OnnxRuntimeBuild.Gpu);
            Console.WriteLine($"Loaded the GPU build of ONNX Runtime {_pins!.OnnxRuntime}.");
            return handle;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Couldn't load the GPU build of ONNX Runtime. Analysis runs on the CPU. Error {ex.Message}");
            Volatile.Write(ref _build, (int)OnnxRuntimeBuild.Cpu);
            return IntPtr.Zero;
        }
    }
}
