using System.Runtime.InteropServices;
using Microsoft.ML.OnnxRuntime;

namespace Coral.Inference;

/// <summary>
/// Whether this computer can run sound analysis at all: ONNX Runtime's native library has to load. ONNX Runtime's
/// package has none for some platforms (osx-x64), and there every track would fail. Checked once.
/// </summary>
public static class SoundAnalysisSupport
{
    public const string UnavailableText = "Sound analysis is not available on this computer.";

    /// <summary>Null when ONNX Runtime loads; otherwise the line for the log and /api/health.</summary>
    public static string? Unavailable { get; } = Check();

    /// <summary>Why ONNX Runtime did not load, for the log.</summary>
    public static string? Reason { get; private set; }

    private static string? Check()
    {
        try
        {
            // The same lookup as ONNX Runtime's own P/Invokes: the GPU build's resolver, then the app's folder.
            if (NativeLibrary.TryLoad("onnxruntime", typeof(InferenceSession).Assembly, null, out _)) return null;
            Reason = $"no ONNX Runtime library for {RuntimeInformation.RuntimeIdentifier}";
        }
        catch (Exception e)
        {
            Reason = e.Message;
        }
        return UnavailableText;
    }
}
