using System.Runtime.InteropServices;

namespace Coral.Inference;

/// <summary>
/// Whether this computer can run sound analysis at all: the app must have ONNX Runtime's native library. ONNX Runtime's
/// package has none for some platforms (osx-x64), and there every track would fail. Checked once, by looking for the
/// file: loading it here would bypass <see cref="GpuRuntime.OnnxRuntimeLoader"/> (NativeLibrary.TryLoad does not call a
/// DllImport resolver), and with the GPU build installed the process would hold two ONNX Runtime libraries.
/// </summary>
public static class SoundAnalysisSupport
{
    public const string UnavailableText = "Sound analysis is not available on this computer.";

    /// <summary>Null when the app has ONNX Runtime's library; otherwise the line for the log and /api/health.</summary>
    public static string? Unavailable { get; } = Check();

    /// <summary>Why sound analysis is not available, for the log.</summary>
    public static string? Reason { get; private set; }

    private static string? Check()
    {
        if (CpuLibraryExists(SearchFolders())) return null;
        Reason = $"no ONNX Runtime library for {RuntimeInformation.RuntimeIdentifier}";
        return UnavailableText;
    }

    /// <summary>
    /// The folders .NET loads native libraries from: the app's folder, and the ones the host found in deps.json
    /// (runtimes/&lt;rid&gt;/native for a build without a RID, such as dotnet run and the tests). The host resolves the
    /// RID itself, so a distro's .NET (RID ubuntu.24.04-x64) still finds runtimes/linux-x64.
    /// </summary>
    public static IEnumerable<string> SearchFolders() =>
        ((AppContext.GetData("NATIVE_DLL_SEARCH_DIRECTORIES") as string) ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Prepend(AppContext.BaseDirectory);

    /// <summary>Whether ONNX Runtime's CPU library is in one of <paramref name="folders"/>.</summary>
    public static bool CpuLibraryExists(IEnumerable<string> folders)
    {
        var name = OperatingSystem.IsWindows() ? "onnxruntime.dll"
            : OperatingSystem.IsMacOS() ? "libonnxruntime.dylib"
            : "libonnxruntime.so";
        return folders.Any(folder => File.Exists(Path.Combine(folder, name)));
    }
}
