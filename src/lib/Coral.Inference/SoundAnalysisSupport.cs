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
        if (CpuLibraryExists(AppContext.BaseDirectory, RuntimeInformation.RuntimeIdentifier)) return null;
        Reason = $"no ONNX Runtime library for {RuntimeInformation.RuntimeIdentifier}";
        return UnavailableText;
    }

    /// <summary>
    /// ONNX Runtime's CPU library where .NET loads it from: next to the app (a publish for a RID), or in
    /// runtimes/&lt;rid&gt;/native (a build without a RID, such as dotnet run and the tests).
    /// </summary>
    public static bool CpuLibraryExists(string appFolder, string rid)
    {
        var name = OperatingSystem.IsWindows() ? "onnxruntime.dll"
            : OperatingSystem.IsMacOS() ? "libonnxruntime.dylib"
            : "libonnxruntime.so";
        return File.Exists(Path.Combine(appFolder, name))
            || File.Exists(Path.Combine(appFolder, "runtimes", rid, "native", name));
    }
}
